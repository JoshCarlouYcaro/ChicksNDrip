using ChicksNDrip.Helpers;
using ChicksNDrip.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

// Shared stock pools: one supply (for example 100 pcs of chicken) used by several products.
public partial class AdminController
{
    [HttpPost]
    public IActionResult SavePool(int id, string name, string unit, int quantity, int lowStockThreshold, bool isTest = false)
    {
        name = (name ?? "").Trim();
        unit = (unit ?? "").Trim();
        if (unit.Length == 0) unit = "pcs";
        if (name.Length < 2 || name.Length > 80)
            return PoolError("The name must be 2 to 80 characters.");
        if (unit.Length > 20)
            return PoolError("The unit must be 20 characters or fewer, for example pcs.");
        if (quantity < 0 || quantity > 1000000 || lowStockThreshold < 0 || lowStockThreshold > 1000000)
            return PoolError("Quantities cannot be negative.");

        var lowered = name.ToLower();
        if (_db.StockPools.Any(x => x.Name.ToLower() == lowered && x.StockPoolID != id))
            return PoolError("A shared stock named \"" + name + "\" already exists.");

        var now = AppClock.Now;
        using var tx = _db.Database.BeginTransaction();
        if (id == 0)
        {
            var pool = new StockPool { Name = name, Unit = unit, Quantity = quantity, LowStockThreshold = lowStockThreshold, IsTest = isTest };
            _db.StockPools.Add(pool);
            _db.SaveChanges();
            if (quantity > 0)
            {
                _db.StockPoolLogs.Add(new StockPoolLog
                {
                    StockPoolID = pool.StockPoolID,
                    ActionType = Const.StockIn,
                    QuantityChanged = quantity,
                    DateLogged = now
                });
            }
        }
        else
        {
            var pool = _db.StockPools.Find(id);
            if (pool == null) return NotFound();
            int change = quantity - pool.Quantity;
            pool.Name = name;
            pool.Unit = unit;
            pool.LowStockThreshold = lowStockThreshold;
            pool.IsTest = isTest;
            pool.Quantity = quantity;
            if (change != 0)
            {
                // Counting the stock again (for example after checking the freezer) is saved as an adjustment.
                _db.StockPoolLogs.Add(new StockPoolLog
                {
                    StockPoolID = pool.StockPoolID,
                    ActionType = Const.Adjust,
                    QuantityChanged = change,
                    DateLogged = now
                });
            }
        }
        _db.SaveChanges();
        tx.Commit();

        TempData["Success"] = "Shared stock \"" + name + "\" saved.";
        return RedirectToAction("Inventory");
    }

    [HttpPost]
    public IActionResult RestockPool(int poolId, int quantity)
    {
        if (quantity < 1 || quantity > 1000000) return PoolError("Enter a quantity of at least 1.");

        var pool = _db.StockPools.AsNoTracking().FirstOrDefault(x => x.StockPoolID == poolId);
        if (pool == null) return NotFound();

        using var tx = _db.Database.BeginTransaction();
        _db.StockPools.Where(x => x.StockPoolID == poolId)
            .ExecuteUpdate(s => s.SetProperty(x => x.Quantity, x => x.Quantity + quantity));
        _db.StockPoolLogs.Add(new StockPoolLog
        {
            StockPoolID = poolId,
            ActionType = Const.StockIn,
            QuantityChanged = quantity,
            DateLogged = AppClock.Now
        });
        _db.SaveChanges();
        tx.Commit();

        TempData["Success"] = "Added " + quantity + " " + pool.Unit + " to " + pool.Name + ".";
        return RedirectToAction("Inventory");
    }

    private IActionResult PoolError(string message)
    {
        TempData["Error"] = message;
        return RedirectToAction("Inventory");
    }
}
