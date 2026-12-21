using System.Security.Claims;
using ChicksNDrip.Data;
using ChicksNDrip.Helpers;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

[Authorize(Roles = "Cashier,Admin")]
public class PosController : Controller
{
    private const decimal MaxDeliveryFee = 100000m;

    private readonly AppDbContext _db;
    private readonly PushService _push;
    private readonly SettingsService _settings;

    public PosController(AppDbContext db, PushService push, SettingsService settings)
    {
        _db = db;
        _push = push;
        _settings = settings;
    }

    public IActionResult Index()
    {
        return View();
    }

    // Polled by the POS screen so Admin changes (menu, prices, stock) appear without a reload.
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

        return Json(new { categories, products });
    }

    // The anti-forgery token arrives in the X-CSRF-Token header (global AutoValidateAntiforgeryToken filter).
    [HttpPost]
    public IActionResult Checkout([FromBody] CheckoutRequest req)
    {
        if (req == null || req.Items == null || req.Items.Count == 0) return Fail("The order is empty.");

        var lines = req.Items
            .Where(i => i.Quantity > 0)
            .GroupBy(i => new { i.ProductId, i.VariantOptionId })
            .Select(g => new CartItemDto { ProductId = g.Key.ProductId, VariantOptionId = g.Key.VariantOptionId, Quantity = g.Sum(x => x.Quantity) })
            .ToList();
        if (lines.Count == 0) return Fail("The order is empty.");

        var orderType = req.OrderType == "Take-Out" ? "Take-Out" : "Dine-In";
        var discountType = req.DiscountType == "PWD" || req.DiscountType == "Senior" ? req.DiscountType : "None";

        var paymentMethod = Const.PaymentMethods.FirstOrDefault(m => m == req.PaymentMethod);
        if (paymentMethod == null) return Fail("Choose a payment method.");

        string bankName = null;
        if (paymentMethod == Const.PayBank)
        {
            bankName = (req.BankName ?? "").Trim();
            if (bankName.Length == 0) return Fail("Enter the bank name for the online bank payment.");
            if (bankName.Length > 60) bankName = bankName.Substring(0, 60);
        }

        decimal deliveryFee = Math.Round(req.DeliveryFee, 2, MidpointRounding.AwayFromZero);
        if (deliveryFee < 0 || deliveryFee > MaxDeliveryFee) return Fail("Enter a valid delivery fee.");

        if (!int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var cashierId))
            return Fail("Your session has expired. Sign in again.");
        var cashier = _db.Users.AsNoTracking().FirstOrDefault(u => u.UserID == cashierId);
        if (cashier == null) return Fail("Your session has expired. Sign in again.");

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
            OrderType = orderType,
            DiscountType = discountType,
            PaymentMethod = paymentMethod,
            BankName = bankName,
            DeliveryFee = deliveryFee,
            CashierID = cashier.UserID,
            Status = Const.Completed,
            Items = new List<OrderItem>()
        };

        decimal subtotal = 0m, cost = 0m;
        var receiptItems = new List<object>();
        var pendingLogs = new List<InventoryLog>();
        var pendingPoolLogs = new List<StockPoolLog>();
        var poolNeeds = new Dictionary<int, int>();

        foreach (var line in lines)
        {
            if (!products.TryGetValue(line.ProductId, out var p))
                return Fail("An item in the cart is no longer on the menu. The menu has been refreshed.");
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
            receiptItems.Add(new { name = variant != null ? p.Label + " - " + variant.Label : p.Label, qty, price = unitPrice, total = lineTotal });
        }

        var shortPool = StockHelper.TryDeductPools(_db, poolNeeds);
        if (shortPool != null) return Fail("Not enough " + shortPool + " left for this order.");

        // The discount applies to the food only; the delivery fee is added afterwards.
        decimal discount = discountType == "None"
            ? 0m
            : Math.Round(subtotal * Const.DiscountRate, 2, MidpointRounding.AwayFromZero);
        decimal total = subtotal - discount + deliveryFee;

        decimal tendered;
        if (paymentMethod == Const.PayCash)
        {
            if (req.CashTendered < total) return Fail("Cash received is less than the total.");
            tendered = req.CashTendered;
        }
        else
        {
            tendered = total; // GCash and online banks are paid in the exact amount
        }

        order.DiscountAmount = discount;
        order.TotalAmount = total;
        order.TotalCost = cost;
        order.CashTendered = tendered;
        order.ChangeAmount = tendered - total;

        _db.Orders.Add(order);
        _db.SaveChanges();

        order.OrderNumber = "CND-" + order.OrderID.ToString("000000");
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

        return Json(new
        {
            success = true,
            receipt = new
            {
                orderNumber = order.OrderNumber,
                date = order.OrderDate.ToString("MMM dd, yyyy hh:mm tt"),
                cashier = cashier.Username,
                orderType,
                items = receiptItems,
                subtotal,
                discountType,
                discount,
                deliveryFee,
                total,
                paymentMethod,
                bankName,
                cash = order.CashTendered,
                change = order.ChangeAmount,
                isTest = order.IsTest
            }
        });
    }

    // ------------------------------------------------------------------ Availability (sold out)
    // Cashiers can mark an item Not available (and back) without removing it from the menu.
    [HttpPost]
    public IActionResult ToggleAvailability([FromBody] ProductToggleRequest req)
    {
        if (req == null) return Fail("Invalid request.");
        var product = _db.Products.FirstOrDefault(p => p.ProductID == req.ProductId);
        if (product == null) return Fail("That product no longer exists.");
        product.IsAvailable = !product.IsAvailable;
        _db.SaveChanges();
        return Json(new { success = true, available = product.IsAvailable });
    }

    // ------------------------------------------------------------------ Online orders
    // view = counts (lightweight poll) | active (waiting, preparing, on the way) | done (finished today)
    [HttpGet]
    public IActionResult OnlineOrders(string view = "counts")
    {
        Response.Headers["Cache-Control"] = "no-store";

        var active = _db.Orders.AsNoTracking()
            .Where(o => o.Source == Const.SourceOnline && o.Status == Const.Pending)
            .Select(o => o.FulfillmentStatus)
            .ToList();
        var counts = new
        {
            waiting = active.Count(x => x == Const.StepWaiting),
            preparing = active.Count(x => x == Const.StepPreparing),
            onTheWay = active.Count(x => x == Const.StepOnTheWay)
        };
        var latestId = _db.Orders.Where(o => o.Source == Const.SourceOnline).Max(o => (int?)o.OrderID) ?? 0;

        if (view != "active" && view != "done") return Json(new { counts, latestId });

        var now = AppClock.Now;
        var query = _db.Orders.AsNoTracking()
            .Include(o => o.Items).ThenInclude(i => i.Product)
            .Where(o => o.Source == Const.SourceOnline);
        List<Order> orders;
        if (view == "active")
        {
            orders = query.Where(o => o.Status == Const.Pending).OrderBy(o => o.OrderDate).Take(100).ToList();
        }
        else
        {
            var today = AppClock.Today;
            orders = query.Where(o => o.Status != Const.Pending && o.OrderDate >= today)
                .OrderByDescending(o => o.OrderDate).Take(60).ToList();
        }

        var list = orders.Select(o => new
        {
            id = o.OrderID,
            number = o.OrderNumber,
            time = o.OrderDate.ToString("h:mm tt"),
            minutes = (int)Math.Max(0, (now - o.OrderDate).TotalMinutes),
            status = o.FulfillmentStatus,
            orderStatus = o.Status,
            name = o.CustomerName,
            phone = o.CustomerPhone,
            address = o.DeliveryAddress,
            notes = o.CustomerNotes,
            payment = o.PaymentMethod,
            reference = o.PaymentReference,
            cash = o.CashTendered,
            change = o.ChangeAmount,
            fee = o.DeliveryFee,
            total = o.TotalAmount,
            isTest = o.IsTest,
            items = o.Items.Select(i => new
            {
                name = i.DisplayName,
                qty = i.Quantity,
                price = i.UnitPrice,
                total = i.Subtotal
            }).ToList()
        }).ToList();

        return Json(new { counts, latestId, orders = list });
    }

    // Moves an online order between steps. Delivered records the sale; Cancelled returns the stock.
    [HttpPost]
    public IActionResult SetOnlineStatus([FromBody] SetStatusRequest req)
    {
        if (req == null) return Fail("Invalid request.");
        var allowed = new[] { Const.StepWaiting, Const.StepPreparing, Const.StepOnTheWay, Const.StepDelivered, Const.StepCancelled };
        if (!allowed.Contains(req.Status)) return Fail("Unknown status.");

        using var tx = _db.Database.BeginTransaction();
        var order = _db.Orders.Include(o => o.Items)
            .FirstOrDefault(o => o.OrderID == req.OrderId && o.Source == Const.SourceOnline);
        if (order == null) return Fail("Order not found.");
        if (order.Status != Const.Pending)
            return Fail("This order is already " + (order.FulfillmentStatus ?? order.Status).ToLower() + " and cannot be changed.");

        var now = AppClock.Now;
        if (req.Status == Const.StepCancelled)
        {
            foreach (var item in order.Items)
            {
                StockHelper.ReturnStock(_db, item);
                StockHelper.LogReturn(_db, item, order.OrderID, now);
            }
            order.Status = Const.Cancelled;
            order.FulfillmentStatus = Const.StepCancelled;
        }
        else if (req.Status == Const.StepDelivered)
        {
            order.Status = Const.Completed;
            order.FulfillmentStatus = Const.StepDelivered;
        }
        else
        {
            order.FulfillmentStatus = req.Status;
        }

        if (int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var staffId)) order.CashierID = staffId;
        order.StatusUpdatedAt = now;
        _db.SaveChanges();
        tx.Commit();
        return Json(new { success = true, status = order.FulfillmentStatus });
    }

    // ------------------------------------------------------------------ Phone / tablet alerts (Web Push)
    [HttpGet]
    public IActionResult PushKey()
    {
        return Json(new { key = _push.PublicKey(_settings) });
    }

    [HttpPost]
    public IActionResult Subscribe([FromBody] PushSubscribeRequest req)
    {
        if (req == null || string.IsNullOrWhiteSpace(req.Endpoint) || req.Keys == null
            || string.IsNullOrWhiteSpace(req.Keys.P256dh) || string.IsNullOrWhiteSpace(req.Keys.Auth)
            || req.Endpoint.Length > 1000 || !req.Endpoint.StartsWith("https://"))
            return Fail("Invalid subscription.");

        int? userId = int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
        var existing = _db.DeviceSubscriptions.FirstOrDefault(d => d.Endpoint == req.Endpoint);
        if (existing == null)
        {
            _db.DeviceSubscriptions.Add(new DeviceSubscription
            {
                Endpoint = req.Endpoint,
                P256dh = req.Keys.P256dh,
                Auth = req.Keys.Auth,
                UserID = userId,
                CreatedAt = AppClock.Now
            });
        }
        else
        {
            existing.P256dh = req.Keys.P256dh;
            existing.Auth = req.Keys.Auth;
            existing.UserID = userId;
        }
        _db.SaveChanges();
        return Json(new { success = true });
    }

    [HttpPost]
    public IActionResult Unsubscribe([FromBody] PushSubscribeRequest req)
    {
        if (req != null && !string.IsNullOrWhiteSpace(req.Endpoint))
        {
            _db.DeviceSubscriptions.Where(d => d.Endpoint == req.Endpoint).ExecuteDelete();
        }
        return Json(new { success = true });
    }

    private IActionResult Fail(string message)
    {
        return Json(new { success = false, message });
    }
}
