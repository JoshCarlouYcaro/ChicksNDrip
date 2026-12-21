using ChicksNDrip.Data;
using ChicksNDrip.Models;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Services;

/// <summary>
/// Puts stock back when an order is voided, cancelled or removed. Every order line remembers where its stock
/// came from (a shared pool or the product itself), so the right place is restored even if the product was edited later.
/// </summary>
public static class StockHelper
{
    // Takes the pieces out of every pool the order uses. Each deduction only succeeds while enough remains, so two
    // cashiers (or a cashier and a customer) can never sell the same last pieces. Returns the name of a pool that ran
    // short, or null when everything was taken. Run it inside the order's transaction.
    public static string TryDeductPools(AppDbContext db, Dictionary<int, int> needs)
    {
        foreach (var pair in needs.OrderBy(n => n.Key))
        {
            int poolId = pair.Key;
            int pieces = pair.Value;
            int rows = db.StockPools
                .Where(x => x.StockPoolID == poolId && x.Quantity >= pieces)
                .ExecuteUpdate(s => s.SetProperty(x => x.Quantity, x => x.Quantity - pieces));
            if (rows == 0)
                return db.StockPools.AsNoTracking().Where(x => x.StockPoolID == poolId).Select(x => x.Name).FirstOrDefault() ?? "shared stock";
        }
        return null;
    }

    public static void ReturnStock(AppDbContext db, OrderItem item)
    {
        if (item.StockPoolID.HasValue && item.PoolPieces > 0)
        {
            int poolId = item.StockPoolID.Value;
            int pieces = item.PoolPieces;
            db.StockPools.Where(x => x.StockPoolID == poolId)
                .ExecuteUpdate(s => s.SetProperty(x => x.Quantity, x => x.Quantity + pieces));
        }
        else
        {
            int productId = item.ProductID;
            int qty = item.PoolPieces > 0 ? item.PoolPieces : item.Quantity;
            db.Products.Where(x => x.ProductID == productId)
                .ExecuteUpdate(s => s.SetProperty(x => x.StockQuantity, x => x.StockQuantity + qty));
        }
    }

    public static async Task ReturnStockAsync(AppDbContext db, OrderItem item)
    {
        if (item.StockPoolID.HasValue && item.PoolPieces > 0)
        {
            int poolId = item.StockPoolID.Value;
            int pieces = item.PoolPieces;
            await db.StockPools.Where(x => x.StockPoolID == poolId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Quantity, x => x.Quantity + pieces));
        }
        else
        {
            int productId = item.ProductID;
            int qty = item.PoolPieces > 0 ? item.PoolPieces : item.Quantity;
            await db.Products.Where(x => x.ProductID == productId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.StockQuantity, x => x.StockQuantity + qty));
        }
    }

    // Adds the matching "returned" movement to the context. The caller saves.
    public static void LogReturn(AppDbContext db, OrderItem item, int orderId, DateTime when)
    {
        if (item.StockPoolID.HasValue && item.PoolPieces > 0)
        {
            db.StockPoolLogs.Add(new StockPoolLog
            {
                StockPoolID = item.StockPoolID.Value,
                ProductID = item.ProductID,
                OrderID = orderId,
                ActionType = Const.VoidReturn,
                QuantityChanged = item.PoolPieces,
                DateLogged = when
            });
        }
        else
        {
            db.InventoryLogs.Add(new InventoryLog
            {
                ProductID = item.ProductID,
                ActionType = Const.VoidReturn,
                QuantityChanged = item.PoolPieces > 0 ? item.PoolPieces : item.Quantity,
                UnitCost = item.UnitCost,
                DateLogged = when,
                OrderID = orderId
            });
        }
    }
}
