using ChicksNDrip.Data;
using ChicksNDrip.Helpers;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

[Authorize(Roles = Const.Admin)]
public partial class AdminController : Controller
{
    private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp" };
    private const long MaxImageBytes = 5 * 1024 * 1024;

    private readonly AppDbContext _db;
    private readonly IImageStore _images;
    private readonly SettingsService _settings;
    private readonly PushService _push;
    private readonly ILogger<AdminController> _logger;

    public AdminController(AppDbContext db, IImageStore images, SettingsService settings, PushService push, ILogger<AdminController> logger)
    {
        _db = db;
        _images = images;
        _settings = settings;
        _push = push;
        _logger = logger;
    }

    public IActionResult Index()
    {
        return RedirectToAction("Dashboard");
    }

    // ------------------------------------------------------------------ Dashboard
    // Today at a glance plus all-time totals. Yesterday, week, month and custom ranges live on the Reports page.
    public IActionResult Dashboard()
    {
        var today = AppClock.Today;
        var tomorrow = today.AddDays(1);

        var vm = new DashboardVM
        {
            Today = Summarize(today, tomorrow, out _),
            Overall = Summarize(AllTimeStart, tomorrow, out _),
            OnlineToday = OnlineStatsFor(today, tomorrow),
            Recent = ToRows(_db.Orders.AsNoTracking().OrderByDescending(o => o.OrderDate).Take(8)).ToList(),
            TestCategories = _db.Categories.Count(c => c.IsTest),
            TestProducts = _db.Products.Count(p => p.IsTest),
            TestOrders = _db.Orders.Count(o => o.IsTest)
        };
        return View(vm);
    }

    // Product sales exclude delivery fees. Payment columns show what was actually collected (fees included).
    private PeriodSummary Summarize(DateTime start, DateTime end, out List<BankRow> banks)
    {
        var orders = _db.Orders.AsNoTracking()
            .Where(o => o.Status == Const.Completed && o.OrderDate >= start && o.OrderDate < end)
            .Select(o => new { o.TotalAmount, o.TotalCost, o.DeliveryFee, o.PaymentMethod, o.BankName, o.Source })
            .ToList();
        var expenses = _db.Expenses.AsNoTracking()
            .Where(x => x.ExpenseDate >= start && x.ExpenseDate < end)
            .Select(x => x.Amount)
            .ToList();

        var cash = orders.Where(o => o.PaymentMethod == Const.PayCash).ToList();
        var gcash = orders.Where(o => o.PaymentMethod == Const.PayGCash).ToList();
        var bank = orders.Where(o => o.PaymentMethod == Const.PayBank).ToList();

        banks = bank
            .GroupBy(o => string.IsNullOrWhiteSpace(o.BankName) ? "UNSPECIFIED" : o.BankName.Trim().ToUpperInvariant())
            .Select(g => new BankRow { Name = g.Key, Count = g.Count(), Amount = g.Sum(o => o.TotalAmount) })
            .OrderByDescending(b => b.Amount)
            .ToList();

        return new PeriodSummary
        {
            Orders = orders.Count,
            Sales = orders.Sum(o => o.TotalAmount - o.DeliveryFee),
            Cogs = orders.Sum(o => o.TotalCost),
            Delivery = orders.Sum(o => o.DeliveryFee),
            Expenses = expenses.Sum(),
            Cash = cash.Sum(o => o.TotalAmount), CashCount = cash.Count,
            GCash = gcash.Sum(o => o.TotalAmount), GCashCount = gcash.Count,
            Bank = bank.Sum(o => o.TotalAmount), BankCount = bank.Count,
            OnlineOrders = orders.Count(o => o.Source == Const.SourceOnline),
            OnlineSales = orders.Where(o => o.Source == Const.SourceOnline).Sum(o => o.TotalAmount - o.DeliveryFee)
        };
    }

    // Online order counts by step for one day, plus everything still in progress regardless of the day.
    private OnlineStats OnlineStatsFor(DateTime start, DateTime end)
    {
        var rows = _db.Orders.AsNoTracking()
            .Where(o => o.Source == Const.SourceOnline && o.OrderDate >= start && o.OrderDate < end)
            .Select(o => new { o.FulfillmentStatus, o.Status })
            .ToList();

        return new OnlineStats
        {
            Waiting = rows.Count(r => r.Status == Const.Pending && r.FulfillmentStatus == Const.StepWaiting),
            Preparing = rows.Count(r => r.Status == Const.Pending && r.FulfillmentStatus == Const.StepPreparing),
            OnTheWay = rows.Count(r => r.Status == Const.Pending && r.FulfillmentStatus == Const.StepOnTheWay),
            Delivered = rows.Count(r => r.Status == Const.Completed),
            Cancelled = rows.Count(r => r.Status == Const.Cancelled),
            ActiveNow = _db.Orders.Count(o => o.Source == Const.SourceOnline && o.Status == Const.Pending)
        };
    }

    [HttpPost]
    public IActionResult VoidOrder(int id, string returnUrl)
    {
        using var tx = _db.Database.BeginTransaction();
        var order = _db.Orders.Include(o => o.Items).FirstOrDefault(o => o.OrderID == id);
        if (order == null || order.Status != Const.Completed)
        {
            TempData["Error"] = "That order cannot be voided.";
        }
        else
        {
            var now = AppClock.Now;
            order.Status = Const.Voided;
            foreach (var item in order.Items)
            {
                StockHelper.ReturnStock(_db, item);
                StockHelper.LogReturn(_db, item, order.OrderID, now);
            }
            _db.SaveChanges();
            tx.Commit();
            TempData["Success"] = "Order " + order.OrderNumber + " was voided and its items returned to stock.";
        }

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return RedirectToAction("Dashboard");
    }

    // ------------------------------------------------------------------ Categories
    public IActionResult Categories()
    {
        return View(_db.Categories.AsNoTracking().Include(c => c.Products)
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList());
    }

    [HttpPost]
    public IActionResult SaveCategory([Bind("CategoryID,CategoryName,DisplayOrder,IsActive,IsTest")] Category model)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage).Where(m => !string.IsNullOrEmpty(m)));
            return RedirectToAction("Categories");
        }

        var name = model.CategoryName.Trim();
        var lowered = name.ToLower();
        if (_db.Categories.Any(c => c.CategoryName.ToLower() == lowered && c.CategoryID != model.CategoryID))
        {
            TempData["Error"] = "A category named \"" + name + "\" already exists.";
            return RedirectToAction("Categories");
        }

        if (model.CategoryID == 0)
        {
            _db.Categories.Add(new Category { CategoryName = name, DisplayOrder = model.DisplayOrder, IsActive = model.IsActive, IsTest = model.IsTest });
        }
        else
        {
            var c = _db.Categories.Find(model.CategoryID);
            if (c == null) return NotFound();
            c.CategoryName = name;
            c.DisplayOrder = model.DisplayOrder;
            c.IsActive = model.IsActive;
            c.IsTest = model.IsTest;
        }
        _db.SaveChanges();
        TempData["Success"] = "Category \"" + name + "\" saved.";
        return RedirectToAction("Categories");
    }


    // ------------------------------------------------------------------ Products
    public IActionResult Products(string q, int? categoryId)
    {
        var query = _db.Products.AsNoTracking().Include(p => p.Category).Include(p => p.StockPool).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(term) || (p.Flavor != null && p.Flavor.ToLower().Contains(term)));
        }
        if (categoryId.HasValue) query = query.Where(p => p.CategoryID == categoryId.Value);

        ViewBag.Q = q;
        ViewBag.CategoryId = categoryId;
        ViewBag.Categories = _db.Categories.AsNoTracking().OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList();
        return View(query.OrderBy(p => p.Category.DisplayOrder).ThenBy(p => p.Name).ThenBy(p => p.Flavor).ToList());
    }

    [HttpGet]
    public IActionResult ProductForm(int? id)
    {
        var vm = new ProductFormVM { IsActive = true, IsAvailable = true, LowStockThreshold = 5 };
        if (id.HasValue)
        {
            var p = _db.Products.AsNoTracking().FirstOrDefault(x => x.ProductID == id.Value);
            if (p == null) return NotFound();
            vm.ProductID = p.ProductID;
            vm.CategoryID = p.CategoryID;
            vm.Name = p.Name;
            vm.Flavor = p.Flavor;
            vm.SellingPrice = p.SellingPrice;
            vm.CostPrice = p.CostPrice;
            vm.StockQuantity = p.StockQuantity;
            vm.LowStockThreshold = p.LowStockThreshold;
            vm.IsActive = p.IsActive;
            vm.IsTest = p.IsTest;
            vm.IsAvailable = p.IsAvailable;
            vm.StockPoolID = p.StockPoolID;
            vm.PoolUnits = p.PoolUnits;
            vm.SubCategoryID = p.SubCategoryID;
            vm.OptionGroupID = p.OptionGroupID;
            vm.OverrideOptions = p.OverrideOptions;
            vm.ExistingImagePath = p.ImagePath;
        }
        vm.Categories = LoadCategories();
        vm.Pools = LoadPools();
        vm.SubCategories = LoadSubCategories();
        vm.OptionGroups = LoadOptionGroups();
        return View(vm);
    }

    [HttpPost]
    public IActionResult ProductForm(ProductFormVM vm)
    {
        // The image is strictly optional: it is only processed when a file was actually chosen.
        bool hasFile = vm.ImageFile != null && vm.ImageFile.Length > 0;
        string ext = null;
        if (hasFile)
        {
            ext = Path.GetExtension(vm.ImageFile.FileName ?? "").ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext) || !(vm.ImageFile.ContentType ?? "").StartsWith("image/"))
                ModelState.AddModelError("ImageFile", "Use a .jpg, .jpeg, .png or .webp image.");
            else if (vm.ImageFile.Length > MaxImageBytes)
                ModelState.AddModelError("ImageFile", "The image must be 5 MB or smaller.");
            else if (!ImageSignature.LooksLikeImage(vm.ImageFile, ext))
                ModelState.AddModelError("ImageFile", "That file is not a valid image.");
        }

        bool isNew = vm.ProductID == 0;
        Product p = null;
        if (!isNew)
        {
            p = _db.Products.Find(vm.ProductID);
            if (p == null) return NotFound();
        }

        if (vm.CategoryID.HasValue && !_db.Categories.Any(c => c.CategoryID == vm.CategoryID.Value))
            ModelState.AddModelError("CategoryID", "That category no longer exists.");
        if (vm.StockPoolID.HasValue && !_db.StockPools.Any(x => x.StockPoolID == vm.StockPoolID.Value))
            ModelState.AddModelError("StockPoolID", "That shared stock no longer exists.");
        if (vm.SubCategoryID.HasValue && !_db.SubCategories.Any(x => x.SubCategoryID == vm.SubCategoryID.Value))
            ModelState.AddModelError("SubCategoryID", "That sub-category no longer exists.");
        if (vm.OptionGroupID.HasValue && !_db.OptionGroups.Any(x => x.OptionGroupID == vm.OptionGroupID.Value))
            ModelState.AddModelError("OptionGroupID", "That size list no longer exists.");

        if (!ModelState.IsValid)
        {
            vm.Categories = LoadCategories();
            vm.Pools = LoadPools();
            vm.SubCategories = LoadSubCategories();
            vm.OptionGroups = LoadOptionGroups();
            if (p != null)
            {
                vm.ExistingImagePath = p.ImagePath;
                vm.StockQuantity = p.StockQuantity;
            }
            return View(vm);
        }

        string oldImage = null;
        if (isNew)
        {
            p = new Product { StockQuantity = vm.StockPoolID.HasValue ? 0 : vm.StockQuantity };
            _db.Products.Add(p);
        }
        else
        {
            oldImage = p.ImagePath;
        }

        p.CategoryID = vm.CategoryID.Value;
        p.Name = vm.Name.Trim();
        p.Flavor = string.IsNullOrWhiteSpace(vm.Flavor) ? null : vm.Flavor.Trim();
        p.SellingPrice = vm.SellingPrice.Value;
        p.CostPrice = vm.CostPrice.Value;
        p.LowStockThreshold = vm.LowStockThreshold;
        p.IsActive = vm.IsActive;
        p.IsTest = vm.IsTest;
        p.IsAvailable = vm.IsAvailable;
        p.StockPoolID = vm.StockPoolID;
        p.PoolUnits = Math.Max(1, vm.PoolUnits);
        p.SubCategoryID = vm.SubCategoryID;
        p.OptionGroupID = vm.OptionGroupID;
        p.OverrideOptions = vm.OverrideOptions;
        if (vm.StockPoolID.HasValue) p.StockQuantity = 0; // a pooled product has no stock of its own

        if (hasFile)
        {
            try
            {
                p.ImagePath = SaveImage(vm.ImageFile, ext);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Product image upload failed.");
                ModelState.AddModelError("ImageFile", "The image could not be uploaded. " + ex.Message);
                vm.Categories = LoadCategories();
                vm.Pools = LoadPools();
                vm.SubCategories = LoadSubCategories();
                vm.OptionGroups = LoadOptionGroups();
                if (!isNew)
                {
                    vm.ExistingImagePath = oldImage;
                    vm.StockQuantity = p.StockQuantity;
                }
                return View(vm);
            }
        }
        else if (vm.RemoveImage)
        {
            p.ImagePath = null;
        }

        _db.SaveChanges();

        if (isNew && p.StockQuantity > 0)
        {
            _db.InventoryLogs.Add(new InventoryLog
            {
                ProductID = p.ProductID,
                ActionType = Const.StockIn,
                QuantityChanged = p.StockQuantity,
                UnitCost = p.CostPrice,
                DateLogged = AppClock.Now
            });
            _db.SaveChanges();
        }

        if ((hasFile || vm.RemoveImage) && !string.IsNullOrEmpty(oldImage)) DeleteImage(oldImage);

        TempData["Success"] = "Product \"" + p.Label + "\" saved.";
        // A product with its own sizes goes straight to the place where those sizes are typed in.
        if (vm.OverrideOptions) return RedirectToAction("ProductOptions", new { id = p.ProductID });
        return RedirectToAction("Products");
    }


    // ------------------------------------------------------------------ Inventory
    public IActionResult Inventory()
    {
        var pools = _db.StockPools.AsNoTracking().OrderBy(x => x.Name).ToList();
        var pooled = _db.Products.AsNoTracking().Where(p => p.StockPoolID != null)
            .OrderBy(p => p.Name).ThenBy(p => p.Flavor).ToList();

        ViewBag.Pools = pools.Select(x => new PoolRow
        {
            StockPoolID = x.StockPoolID,
            Name = x.Name,
            Unit = x.Unit,
            Quantity = x.Quantity,
            LowStockThreshold = x.LowStockThreshold,
            IsTest = x.IsTest,
            Status = x.StockStatus,
            Products = pooled.Where(p => p.StockPoolID == x.StockPoolID)
                .Select(p => p.Label + (p.PoolUnits > 1 ? " (" + p.PoolUnits + " " + x.Unit + " each)" : ""))
                .ToList()
        }).ToList();

        var poolLogs = _db.StockPoolLogs.AsNoTracking()
            .OrderByDescending(l => l.DateLogged).ThenByDescending(l => l.StockPoolLogID).Take(15).ToList();
        var logProductIds = poolLogs.Where(l => l.ProductID.HasValue).Select(l => l.ProductID.Value).Distinct().ToList();
        var labels = _db.Products.AsNoTracking().Where(p => logProductIds.Contains(p.ProductID)).ToList()
            .ToDictionary(p => p.ProductID, p => p.Label);
        ViewBag.PoolLogs = poolLogs.Select(l =>
        {
            var pool = pools.FirstOrDefault(x => x.StockPoolID == l.StockPoolID);
            return new PoolLogRow
            {
                DateLogged = l.DateLogged,
                PoolName = pool != null ? pool.Name : "(removed pool)",
                Unit = pool != null ? pool.Unit : "",
                ProductLabel = l.ProductID.HasValue && labels.ContainsKey(l.ProductID.Value) ? labels[l.ProductID.Value] : null,
                ActionType = l.ActionType,
                QuantityChanged = l.QuantityChanged
            };
        }).ToList();

        ViewBag.Logs = _db.InventoryLogs.AsNoTracking().Include(l => l.Product)
            .OrderByDescending(l => l.DateLogged).Take(15).ToList();
        return View(_db.Products.AsNoTracking().Include(p => p.Category).Include(p => p.StockPool)
            .OrderBy(p => p.Name).ThenBy(p => p.Flavor).ToList());
    }

    [HttpPost]
    public IActionResult Restock(int productId, int quantity, decimal unitCost, bool updateCost = false)
    {
        if (quantity < 1 || unitCost < 0)
        {
            TempData["Error"] = "Enter a quantity of at least 1 and a unit cost of zero or more.";
            return RedirectToAction("Inventory");
        }

        var p = _db.Products.AsNoTracking().FirstOrDefault(x => x.ProductID == productId);
        if (p == null) return NotFound();
        if (p.StockPoolID.HasValue)
        {
            TempData["Error"] = "\"" + p.Label + "\" uses shared stock. Add stock to its shared pool instead.";
            return RedirectToAction("Inventory");
        }

        using var tx = _db.Database.BeginTransaction();
        _db.Products.Where(x => x.ProductID == productId)
            .ExecuteUpdate(s => s.SetProperty(x => x.StockQuantity, x => x.StockQuantity + quantity));
        if (updateCost)
        {
            _db.Products.Where(x => x.ProductID == productId)
                .ExecuteUpdate(s => s.SetProperty(x => x.CostPrice, x => unitCost));
        }
        _db.InventoryLogs.Add(new InventoryLog
        {
            ProductID = productId,
            ActionType = Const.StockIn,
            QuantityChanged = quantity,
            UnitCost = unitCost,
            DateLogged = AppClock.Now
        });
        _db.SaveChanges();
        tx.Commit();

        TempData["Success"] = "Added " + quantity + " to " + p.Label + ".";
        return RedirectToAction("Inventory");
    }

    // ------------------------------------------------------------------ Expenses
    public IActionResult Expenses(DateTime? fromDate, DateTime? toDate)
    {
        var today = AppClock.Today;
        var f = (fromDate ?? new DateTime(today.Year, today.Month, 1)).Date;
        var t = (toDate ?? today).Date;
        if (t < f) t = f;
        var end = t.AddDays(1);

        var list = _db.Expenses.AsNoTracking()
            .Where(e => e.ExpenseDate >= f && e.ExpenseDate < end)
            .OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.ExpenseID)
            .ToList();
        ViewBag.From = f;
        ViewBag.To = t;
        ViewBag.Total = list.Sum(e => e.Amount);
        return View(list);
    }

    [HttpPost]
    public IActionResult AddExpense(DateTime expenseDate, string category, string description, decimal amount, bool isTest = false)
    {
        if (amount <= 0 || string.IsNullOrWhiteSpace(category) || !Const.ExpenseCategories.Contains(category))
        {
            TempData["Error"] = "Choose an expense category and enter an amount greater than zero.";
            return RedirectToAction("Expenses");
        }
        _db.Expenses.Add(new Expense
        {
            ExpenseDate = DateTime.SpecifyKind(expenseDate.Date, DateTimeKind.Unspecified),
            Category = category,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Amount = amount,
            IsTest = isTest
        });
        _db.SaveChanges();
        TempData["Success"] = "Expense logged.";
        return RedirectToAction("Expenses");
    }


    // ------------------------------------------------------------------ Test data
    public IActionResult TestData()
    {
        return View(new TestDataVM
        {
            Categories = _db.Categories.Count(c => c.IsTest),
            Products = _db.Products.Count(p => p.IsTest),
            Orders = _db.Orders.Count(o => o.IsTest),
            Expenses = _db.Expenses.Count(e => e.IsTest),
            AllCategories = _db.Categories.Count(),
            AllProducts = _db.Products.Count(),
            AllOrders = _db.Orders.Count(),
            AllExpenses = _db.Expenses.Count()
        });
    }

    [HttpPost]
    public IActionResult LoadSampleData()
    {
        if (_db.Categories.Any(c => c.IsTest))
        {
            TempData["Error"] = "Sample test data is already loaded. Clear it first to load it again.";
            return RedirectToAction("TestData");
        }

        var name = "Test - Chicken";
        if (_db.Categories.Any(c => c.CategoryName.ToLower() == name.ToLower())) name = "Test - Chicken (sample)";

        var category = new Category { CategoryName = name, DisplayOrder = 1, IsActive = true, IsTest = true };
        var samples = new[]
        {
            new { Name = "Test Chicken Meal", Flavor = "Honey Butter", Price = 149m, Cost = 70m, Stock = 50 },
            new { Name = "Test Chicken Meal", Flavor = "Soy Garlic", Price = 149m, Cost = 70m, Stock = 50 },
            new { Name = "Test Boneless Meal", Flavor = "Spicy Buffalo", Price = 159m, Cost = 75m, Stock = 40 },
            new { Name = "Test Unli-Rice", Flavor = (string)null, Price = 39m, Cost = 12m, Stock = 100 }
        };

        using var tx = _db.Database.BeginTransaction();
        _db.Categories.Add(category);

        var poolName = "Test Chicken (pcs)";
        if (_db.StockPools.Any(x => x.Name.ToLower() == poolName.ToLower())) poolName = "Test Chicken (pcs, sample)";
        var pool = new StockPool { Name = poolName, Unit = "pcs", Quantity = 150, LowStockThreshold = 10, IsTest = true };
        _db.StockPools.Add(pool);

        var created = new List<Product>();
        foreach (var x in samples)
        {
            // The chicken meals share one chicken supply; the rice has its own stock.
            bool sharesChicken = x.Name != "Test Unli-Rice";
            var product = new Product
            {
                Category = category,
                Name = x.Name,
                Flavor = x.Flavor,
                SellingPrice = x.Price,
                CostPrice = x.Cost,
                StockQuantity = sharesChicken ? 0 : x.Stock,
                StockPool = sharesChicken ? pool : null,
                PoolUnits = 1,
                LowStockThreshold = 5,
                IsActive = true,
                IsTest = true
            };
            created.Add(product);
            _db.Products.Add(product);
        }
        _db.SaveChanges();

        var now = AppClock.Now;
        foreach (var product in created)
        {
            if (product.StockQuantity <= 0) continue;
            _db.InventoryLogs.Add(new InventoryLog
            {
                ProductID = product.ProductID,
                ActionType = Const.StockIn,
                QuantityChanged = product.StockQuantity,
                UnitCost = product.CostPrice,
                DateLogged = now
            });
        }
        _db.StockPoolLogs.Add(new StockPoolLog
        {
            StockPoolID = pool.StockPoolID,
            ActionType = Const.StockIn,
            QuantityChanged = pool.Quantity,
            DateLogged = now
        });
        _db.SaveChanges();
        tx.Commit();

        TempData["Success"] = "Sample test data loaded: 1 category and " + created.Count + " products and a shared chicken stock of " + pool.Quantity + " pcs. Open the POS to try them.";
        return RedirectToAction("TestData");
    }

    // Removes everything marked as test, plus any order that contains a test product. Real data is left alone.
    [HttpPost]
    public IActionResult ClearTestData()
    {
        using var tx = _db.Database.BeginTransaction();

        var testProductIds = _db.Products.Where(p => p.IsTest).Select(p => p.ProductID).ToList();
        var testOrderIds = _db.Orders
            .Where(o => o.IsTest || o.Items.Any(i => testProductIds.Contains(i.ProductID)))
            .Select(o => o.OrderID)
            .ToList();

        // Test orders that still hold stock: put back the stock of real products and real shared pools.
        // (Test products and test pools are deleted below, so they need no restocking.)
        var testPoolIds = _db.StockPools.Where(x => x.IsTest).Select(x => x.StockPoolID).ToList();
        var heldLines = _db.OrderItems.AsNoTracking()
            .Where(i => testOrderIds.Contains(i.OrderID) && (i.Order.Status == Const.Completed || i.Order.Status == Const.Pending))
            .Select(i => new { i.ProductID, i.Quantity, i.StockPoolID, i.PoolPieces })
            .ToList();
        foreach (var g in heldLines.Where(l => l.StockPoolID.HasValue && !testPoolIds.Contains(l.StockPoolID.Value)).GroupBy(l => l.StockPoolID.Value))
        {
            int poolId = g.Key;
            int pieces = g.Sum(l => l.PoolPieces);
            _db.StockPools.Where(x => x.StockPoolID == poolId)
                .ExecuteUpdate(s => s.SetProperty(x => x.Quantity, x => x.Quantity + pieces));
        }
        foreach (var g in heldLines.Where(l => !l.StockPoolID.HasValue && !testProductIds.Contains(l.ProductID)).GroupBy(l => l.ProductID))
        {
            int productId = g.Key;
            int qty = g.Sum(l => l.PoolPieces > 0 ? l.PoolPieces : l.Quantity);
            _db.Products.Where(x => x.ProductID == productId)
                .ExecuteUpdate(s => s.SetProperty(x => x.StockQuantity, x => x.StockQuantity + qty));
        }

        var images = _db.Products.Where(p => p.IsTest && p.ImagePath != null).Select(p => p.ImagePath).ToList();

        _db.AuditLogs.Add(NewAudit("Multiple", "TEST", "CLEAR_TEST", new
        {
            summary = "Cleared test data",
            categories = _db.Categories.Count(c => c.IsTest),
            products = testProductIds.Count,
            orders = testOrderIds.Count,
            expenses = _db.Expenses.Count(e => e.IsTest),
            pools = testPoolIds.Count
        }, null));
        _db.SaveChanges();

        _db.InventoryLogs.Where(l => (l.OrderID != null && testOrderIds.Contains(l.OrderID.Value)) || testProductIds.Contains(l.ProductID)).ExecuteDelete();
        _db.StockPoolLogs.Where(l => (l.OrderID != null && testOrderIds.Contains(l.OrderID.Value)) || testPoolIds.Contains(l.StockPoolID)).ExecuteDelete();
        _db.OrderItems.Where(i => testOrderIds.Contains(i.OrderID)).ExecuteDelete();
        int orders = _db.Orders.Where(o => testOrderIds.Contains(o.OrderID)).ExecuteDelete();
        int products = _db.Products.Where(p => p.IsTest).ExecuteDelete();
        // A real product that was linked to a test pool goes back to its own stock.
        _db.Products.Where(p => p.StockPoolID != null && testPoolIds.Contains(p.StockPoolID.Value))
            .ExecuteUpdate(s => s.SetProperty(p => p.StockPoolID, p => (int?)null));
        int pools = _db.StockPools.Where(x => x.IsTest).ExecuteDelete();
        int categories = _db.Categories.Where(c => c.IsTest && !c.Products.Any()).ExecuteDelete();
        int expenses = _db.Expenses.Where(e => e.IsTest).ExecuteDelete();
        tx.Commit();

        foreach (var image in images) DeleteImage(image);

        TempData["Success"] = "Test data cleared: " + categories + " categories, " + products + " products, " + orders + " orders, " + expenses + " expenses, " + pools + " shared stock pools.";
        return RedirectToAction("TestData");
    }

    // Empties the menu, orders, stock history and expenses. Login accounts are kept.
    [HttpPost]
    public IActionResult WipeAllData(string confirm)
    {
        if (confirm != "RESET")
        {
            TempData["Error"] = "Type RESET exactly to wipe all data. Nothing was deleted.";
            return RedirectToAction("TestData");
        }

        using var tx = _db.Database.BeginTransaction();
        var images = _db.Products.Where(p => p.ImagePath != null).Select(p => p.ImagePath).ToList();

        _db.AuditLogs.Add(NewAudit("Multiple", "ALL", "WIPE_ALL", new
        {
            summary = "Wiped all menu, order and expense data",
            categories = _db.Categories.Count(),
            products = _db.Products.Count(),
            orders = _db.Orders.Count(),
            expenses = _db.Expenses.Count(),
            inventoryLogs = _db.InventoryLogs.Count()
        }, null));
        _db.SaveChanges();
        _db.InventoryLogs.ExecuteDelete();
        _db.StockPoolLogs.ExecuteDelete();
        _db.OrderItems.ExecuteDelete();
        _db.Orders.ExecuteDelete();
        _db.Expenses.ExecuteDelete();
        _db.Products.ExecuteDelete();
        _db.StockPools.ExecuteDelete();
        _db.Categories.ExecuteDelete();
        tx.Commit();

        foreach (var image in images) DeleteImage(image);

        TempData["Success"] = "All menu, order, inventory and expense data was wiped. The system is blank again.";
        return RedirectToAction("TestData");
    }

    // ------------------------------------------------------------------ Availability
    [HttpPost]
    public IActionResult ToggleAvailability(int id, string returnUrl)
    {
        var p = _db.Products.Find(id);
        if (p == null) return NotFound();
        p.IsAvailable = !p.IsAvailable;
        _db.SaveChanges();
        TempData["Success"] = "\"" + p.Label + "\" is now " + (p.IsAvailable ? "available." : "marked Not available.");
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return RedirectToAction("Products");
    }

    // ------------------------------------------------------------------ Settings
    [HttpGet]
    public IActionResult Settings()
    {
        return View(BuildSettings());
    }

    [HttpPost]
    public IActionResult Settings(SettingsVM vm)
    {
        if (vm.DeliveryFee < 0 || vm.DeliveryFee > 10000)
        {
            TempData["Error"] = "The delivery fee must be between 0 and 10,000.";
            return RedirectToAction("Settings");
        }
        _settings.Set(Const.KeyOnlineEnabled, vm.OnlineEnabled ? "true" : "false");
        _settings.Set(Const.KeyDeliveryFee, Math.Round(vm.DeliveryFee, 2).ToString(System.Globalization.CultureInfo.InvariantCulture));
        _settings.Set(Const.KeyGCashNumber, (vm.GCashNumber ?? "").Trim());
        _settings.Set(Const.KeyGCashName, (vm.GCashName ?? "").Trim());
        TempData["Success"] = "Settings saved.";
        return RedirectToAction("Settings");
    }

    [HttpPost]
    public async Task<IActionResult> TestPush()
    {
        var (sent, failed) = await _push.SendAsync("Test alert", "If you can read this, order alerts work on this device.", "/Pos?tab=online");
        if (sent == 0 && failed == 0)
            TempData["Error"] = "No device has turned on alerts yet. Open the POS on the phone or tablet and tap the bell icon.";
        else
            TempData["Success"] = "Test alert sent to " + sent + " device(s)" + (failed > 0 ? ", " + failed + " failed." : ".");
        return RedirectToAction("Settings");
    }

    private SettingsVM BuildSettings()
    {
        return new SettingsVM
        {
            OnlineEnabled = _settings.OnlineEnabled,
            DeliveryFee = _settings.DeliveryFee,
            GCashNumber = _settings.GCashNumber,
            GCashName = _settings.GCashName,
            CustomerUrl = Request.Scheme + "://" + Request.Host + "/Order",
            PushDevices = _db.DeviceSubscriptions.Count(),
            StorageMode = _images.Describe()
        };
    }

    // ------------------------------------------------------------------ Helpers
    private List<SelectListItem> LoadSubCategories()
    {
        return _db.SubCategories.AsNoTracking().Include(s => s.Category).Where(s => s.IsActive)
            .OrderBy(s => s.Category.DisplayOrder).ThenBy(s => s.DisplayOrder).ThenBy(s => s.Name).ToList()
            .Select(s => new SelectListItem { Value = s.SubCategoryID.ToString(), Text = s.Category.CategoryName + " / " + s.Name })
            .ToList();
    }

    private List<SelectListItem> LoadOptionGroups()
    {
        return _db.OptionGroups.AsNoTracking().Where(g => g.IsActive).OrderBy(g => g.Name).ToList()
            .Select(g => new SelectListItem { Value = g.OptionGroupID.ToString(), Text = g.Name })
            .ToList();
    }

    private List<SelectListItem> LoadPools()
    {
        return _db.StockPools.AsNoTracking().OrderBy(x => x.Name).ToList()
            .Select(x => new SelectListItem { Value = x.StockPoolID.ToString(), Text = x.Name + " (" + x.Quantity + " " + x.Unit + " left)" })
            .ToList();
    }

    private List<SelectListItem> LoadCategories()
    {
        return _db.Categories.AsNoTracking()
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName)
            .ToList()
            .Select(c => new SelectListItem
            {
                Value = c.CategoryID.ToString(),
                Text = c.CategoryName + (c.IsActive ? "" : " (inactive)")
            })
            .ToList();
    }

    private string SaveImage(IFormFile file, string extension)
    {
        return _images.Save(file, extension);
    }

    private void DeleteImage(string path)
    {
        try
        {
            _images.Delete(path);
        }
        catch (Exception)
        {
            // A leftover file is harmless; never fail a save because of cleanup.
        }
    }
}
