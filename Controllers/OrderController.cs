using System.Text.RegularExpressions;
using ChicksNDrip.Data;
using ChicksNDrip.Helpers;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

/// <summary>Customer side. No login: guests browse the same menu as the POS and place delivery orders.</summary>
[AllowAnonymous]
public class OrderController : Controller
{
    private static readonly Regex PhoneRegex = new(@"^\+?\d{10,13}$");
    private static readonly Regex TokenRegex = new(@"^[0-9a-f]{32}$");
    private const decimal MaxCash = 100000m;

    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly PushService _push;

    public OrderController(AppDbContext db, SettingsService settings, PushService push)
    {
        _db = db;
        _settings = settings;
        _push = push;
    }

    [HttpGet]
    public IActionResult Index()
    {
        return View();
    }

    // Same menu as the cashier screen: if the Admin has added nothing, this is empty too.
    [HttpGet]
    public IActionResult Menu()
    {
        Response.Headers["Cache-Control"] = "no-store";

        var categories = _db.Categories.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName)
            .Select(c => new { id = c.CategoryID, name = c.CategoryName })
            .ToList();

        var items = _db.Products.AsNoTracking()
            .Include(p => p.StockPool).Include(p => p.SubCategory)
            .Include(p => p.VariantOptions).Include(p => p.OptionGroup).ThenInclude(g => g.Items)
            .Where(p => p.IsActive && p.Category.IsActive)
            .OrderBy(p => p.Category.DisplayOrder).ThenBy(p => p.Name).ThenBy(p => p.Flavor)
            .ToList();
        var products = MenuSkus.Build(items);
        foreach (var sku in products) sku.Available = sku.Available && sku.Stock > 0;

        return Json(new
        {
            open = _settings.OnlineEnabled,
            deliveryFee = _settings.DeliveryFee,
            gcashNumber = _settings.GCashNumber,
            gcashName = _settings.GCashName,
            categories,
            products
        });
    }

    [HttpPost]
    [EnableRateLimiting("place-order")]
    public IActionResult Place([FromBody] PlaceOrderRequest req)
    {
        if (req == null) return Fail("Invalid order.");
        if (!_settings.OnlineEnabled) return Fail("Online ordering is closed right now. Please try again later.");

        var name = Clean(req.Name, 60);
        var phone = (req.Phone ?? "").Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "");
        var address = Clean(req.Address, 250);
        var notes = Clean(req.Notes, 300);
        var reference = Clean(req.PaymentReference, 60);

        if (name.Length < 2) return Fail("Enter your name.");
        if (!PhoneRegex.IsMatch(phone)) return Fail("Enter a valid mobile number, for example 09171234567.");
        if (address.Length < 5) return Fail("Enter your delivery address (block and lot).");

        var method = req.PaymentMethod == Const.PayCash ? Const.PayCash
            : req.PaymentMethod == Const.PayGCash ? Const.PayGCash
            : null;
        if (method == null) return Fail("Choose Cash or GCash.");

        if (req.Items == null || req.Items.Count == 0 || req.Items.Count > 40) return Fail("Your order is empty.");
        if (req.Items.Any(i => i.Quantity < 1 || i.Quantity > 50)) return Fail("Check the quantities in your order.");

        var lines = req.Items
            .GroupBy(i => new { i.ProductId, i.VariantOptionId })
            .Select(g => new CartItemDto { ProductId = g.Key.ProductId, VariantOptionId = g.Key.VariantOptionId, Quantity = g.Sum(x => x.Quantity) })
            .ToList();

        // Any early return below leaves the transaction uncommitted, which rolls everything back.
        using var tx = _db.Database.BeginTransaction();

        var ids = lines.Select(l => l.ProductId).ToList();
        var products = _db.Products.AsNoTracking()
            .Include(p => p.VariantOptions).Include(p => p.OptionGroup).ThenInclude(g => g.Items)
            .Where(p => ids.Contains(p.ProductID) && p.IsActive && p.Category.IsActive)
            .ToDictionary(p => p.ProductID);

        var now = AppClock.Now;
        var order = new Order
        {
            OrderNumber = "PENDING",
            OrderDate = now,
            OrderType = Const.TypeDelivery,
            DiscountType = "None",
            PaymentMethod = method,
            PaymentReference = method == Const.PayGCash && reference.Length > 0 ? reference : null,
            DeliveryFee = _settings.DeliveryFee,
            Status = Const.Pending,
            Source = Const.SourceOnline,
            FulfillmentStatus = Const.StepWaiting,
            StatusUpdatedAt = now,
            CustomerName = name,
            CustomerPhone = phone,
            DeliveryAddress = address,
            CustomerNotes = notes.Length > 0 ? notes : null,
            PublicToken = Guid.NewGuid().ToString("N"),
            Items = new List<OrderItem>()
        };

        decimal subtotal = 0m, cost = 0m;
        var pendingLogs = new List<InventoryLog>();
        var pendingPoolLogs = new List<StockPoolLog>();
        var poolNeeds = new Dictionary<int, int>();

        foreach (var line in lines)
        {
            if (!products.TryGetValue(line.ProductId, out var p))
                return Fail("An item in your order is no longer on the menu. Please refresh the page.");
            if (!p.IsAvailable) return Fail(p.Label + " is not available right now.");

            int qty = line.Quantity;
            int productId = line.ProductId;

            // The chosen size (1 pc, 2 pcs, Box...) decides the price and how many pieces leave stock.
            var variantError = VariantResolver.Resolve(p, line.VariantOptionId, out var variant);
            if (variantError != null) return Fail(variantError);
            decimal unitPrice = variant != null ? variant.Price : p.SellingPrice;
            decimal unitCost = VariantResolver.UnitCost(p, variant);
            int pieces = qty * VariantResolver.UnitsPerSale(p, variant);

            if (p.StockPoolID.HasValue)
            {
                // Shared stock: add up what each pool must give. The pools are deducted together after this loop.
                poolNeeds[p.StockPoolID.Value] = poolNeeds.GetValueOrDefault(p.StockPoolID.Value) + pieces;
            }
            else
            {
                // The product's own stock, counted in pieces. Only succeeds while enough remains.
                int rows = _db.Products
                    .Where(x => x.ProductID == productId && x.StockQuantity >= pieces)
                    .ExecuteUpdate(s => s.SetProperty(x => x.StockQuantity, x => x.StockQuantity - pieces));
                if (rows == 0) return Fail("Not enough stock for " + p.Label + ".");
            }

            var lineTotal = unitPrice * qty;
            subtotal += lineTotal;
            cost += unitCost * qty;
            if (p.IsTest) order.IsTest = true;

            order.Items.Add(new OrderItem
            {
                ProductID = p.ProductID,
                Quantity = qty,
                UnitPrice = unitPrice,
                UnitCost = unitCost,
                Subtotal = lineTotal,
                StockPoolID = p.StockPoolID,
                PoolPieces = pieces,
                VariantOptionId = variant?.Id,
                VariantLabel = variant?.Label
            });
            if (p.StockPoolID.HasValue)
            {
                pendingPoolLogs.Add(new StockPoolLog
                {
                    StockPoolID = p.StockPoolID.Value,
                    ProductID = p.ProductID,
                    ActionType = Const.SaleDeduction,
                    QuantityChanged = -pieces,
                    DateLogged = now
                });
            }
            else
            {
                pendingLogs.Add(new InventoryLog
                {
                    ProductID = p.ProductID,
                    ActionType = Const.SaleDeduction,
                    QuantityChanged = -pieces,
                    UnitCost = unitCost,
                    DateLogged = now
                });
            }
        }

        var shortPool = StockHelper.TryDeductPools(_db, poolNeeds);
        if (shortPool != null) return Fail("Not enough " + shortPool + " left for this order. Please lower the quantities.");

        decimal total = subtotal + order.DeliveryFee;
        decimal tendered;
        if (method == Const.PayCash)
        {
            if (req.CashAmount < total || req.CashAmount > MaxCash)
                return Fail("The cash amount must cover your total of \u20B1" + total.ToString("N2") + ".");
            tendered = req.CashAmount;
        }
        else
        {
            tendered = total;
        }

        order.TotalAmount = total;
        order.TotalCost = cost;
        order.CashTendered = tendered;
        order.ChangeAmount = tendered - total;

        _db.Orders.Add(order);
        _db.SaveChanges();

        order.OrderNumber = "ON-" + order.OrderID.ToString("000000");
        foreach (var log in pendingLogs)
        {
            log.OrderID = order.OrderID;
            _db.InventoryLogs.Add(log);
        }
        foreach (var log in pendingPoolLogs)
        {
            log.OrderID = order.OrderID;
            _db.StockPoolLogs.Add(log);
        }
        _db.SaveChanges();
        tx.Commit();

        // Tell the cashier devices (never blocks or fails the order).
        _push.NotifyAll("New online order", order.OrderNumber + " - " + name + " - \u20B1" + total.ToString("N2"), "/Pos?tab=online");

        return Json(new { success = true, orderNumber = order.OrderNumber, token = order.PublicToken, total });
    }

    [HttpGet]
    public IActionResult Track(string id)
    {
        if (string.IsNullOrEmpty(id) || !TokenRegex.IsMatch(id)) return NotFound();
        if (!_db.Orders.Any(o => o.PublicToken == id && o.Source == Const.SourceOnline)) return NotFound();
        ViewBag.Token = id;
        return View();
    }

    [HttpGet]
    public IActionResult Status(string id)
    {
        if (string.IsNullOrEmpty(id) || !TokenRegex.IsMatch(id)) return NotFound();
        Response.Headers["Cache-Control"] = "no-store";

        var o = _db.Orders.AsNoTracking()
            .Include(x => x.Items).ThenInclude(i => i.Product)
            .FirstOrDefault(x => x.PublicToken == id && x.Source == Const.SourceOnline);
        if (o == null) return NotFound();

        return Json(new
        {
            number = o.OrderNumber,
            status = o.FulfillmentStatus,
            placedAt = o.OrderDate.ToString("MMM d, h:mm tt"),
            updatedAt = (o.StatusUpdatedAt ?? o.OrderDate).ToString("h:mm tt"),
            name = o.CustomerName,
            address = o.DeliveryAddress,
            notes = o.CustomerNotes,
            payment = o.PaymentMethod,
            reference = o.PaymentReference,
            cash = o.CashTendered,
            change = o.ChangeAmount,
            fee = o.DeliveryFee,
            total = o.TotalAmount,
            subtotal = o.TotalAmount - o.DeliveryFee,
            items = o.Items.Select(i => new { name = i.DisplayName, qty = i.Quantity, price = i.UnitPrice, total = i.Subtotal }).ToList()
        });
    }

    private static string Clean(string value, int max)
    {
        value = Regex.Replace((value ?? "").Trim(), @"\s+", " ");
        return value.Length > max ? value.Substring(0, max) : value;
    }

    private IActionResult Fail(string message)
    {
        return Json(new { success = false, message });
    }
}
