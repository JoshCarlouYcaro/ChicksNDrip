using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChicksNDrip.Helpers;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

// Safe removal of records (typed REMOVE confirmation + audit log in the same transaction), the audit log viewer,
// and user accounts.
public partial class AdminController
{
    private const string ConfirmWord = "REMOVE";
    private const int AuditPageSize = 50;

    private static readonly JsonSerializerOptions AuditJson = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ------------------------------------------------------------------ Audit helpers
    private string CurrentActor()
    {
        var name = User.Identity?.Name ?? "unknown";
        var id = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return id == null ? name : name + " (ID " + id + ")";
    }

    private int? CurrentUserId()
    {
        return int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
    }

    // Builds the audit row. The caller adds it to the context inside the same transaction as the deletion.
    private AuditLog NewAudit(string table, string recordId, string action, object oldValues, string reason)
    {
        return new AuditLog
        {
            TableName = table,
            RecordID = recordId,
            Action = action,
            OldValues = JsonSerializer.Serialize(oldValues, AuditJson),
            PerformedBy = CurrentActor(),
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason,
            Timestamp = AppClock.Now
        };
    }

    // ------------------------------------------------------------------ Remove (single entry point for every delete)
    [HttpPost]
    public async Task<IActionResult> Remove(string kind, string id, string confirm, string reason, string returnUrl)
    {
        // Checked on the server, case-sensitive. The browser check is only a convenience.
        if (!string.Equals(confirm, ConfirmWord, StringComparison.Ordinal))
        {
            TempData["Error"] = "Nothing was deleted. Type REMOVE in capital letters to confirm.";
            return AfterRemove(kind, returnUrl);
        }

        reason = (reason ?? "").Trim();
        if (reason.Length > 500) reason = reason.Substring(0, 500);

        if (!int.TryParse(id, out var key))
        {
            TempData["Error"] = "Nothing was deleted. That record is not valid.";
            return AfterRemove(kind, returnUrl);
        }

        (bool Ok, string Message) result;
        try
        {
            switch (kind)
            {
                case "Order": result = await RemoveOrderAsync(key, reason); break;
                case "Product": result = await RemoveProductAsync(key, reason); break;
                case "Category": result = await RemoveCategoryAsync(key, reason); break;
                case "Expense": result = await RemoveExpenseAsync(key, reason); break;
                case "User": result = await RemoveUserAsync(key, reason); break;
                case "StockPool": result = await RemoveStockPoolAsync(key, reason); break;
                case "SubCategory": result = await RemoveSubCategoryAsync(key, reason); break;
                case "OptionGroup": result = await RemoveOptionGroupAsync(key, reason); break;
                case "OptionGroupItem": result = await RemoveOptionGroupItemAsync(key, reason); break;
                case "ProductOption": result = await RemoveProductOptionAsync(key, reason); break;
                default: result = (false, "Nothing was deleted. Unknown record type."); break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Removing {Kind} {Id} failed and was rolled back.", kind, id);
            result = (false, "Something went wrong, so nothing was deleted.");
        }

        TempData[result.Ok ? "Success" : "Error"] = result.Message;
        return AfterRemove(kind, returnUrl);
    }

    private IActionResult AfterRemove(string kind, string returnUrl)
    {
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        switch (kind)
        {
            case "Order": return RedirectToAction("Records");
            case "Product": return RedirectToAction("Products");
            case "Category": return RedirectToAction("Categories");
            case "Expense": return RedirectToAction("Expenses");
            case "User": return RedirectToAction("Users");
            case "StockPool": return RedirectToAction("Inventory");
            case "SubCategory": case "OptionGroup": case "OptionGroupItem": return RedirectToAction("Variants");
            default: return RedirectToAction("Dashboard");
        }
    }

    private async Task<(bool Ok, string Message)> RemoveOrderAsync(int id, string reason)
    {
        var order = await _db.Orders.AsNoTracking()
            .Include(o => o.Items).ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(o => o.OrderID == id);
        if (order == null) return (false, "That order no longer exists.");

        // Completed and in-progress orders still hold stock that was taken out of inventory; give it back.
        bool restock = order.Status == Const.Completed || order.Status == Const.Pending;

        var old = new
        {
            summary = "Order " + order.OrderNumber + " - \u20B1" + order.TotalAmount.ToString("N2") + " (" + order.Status + ")",
            order.OrderNumber,
            order.Source,
            order.Status,
            order.FulfillmentStatus,
            orderDate = order.OrderDate.ToString("yyyy-MM-dd HH:mm"),
            order.OrderType,
            order.PaymentMethod,
            order.BankName,
            order.DiscountAmount,
            order.DeliveryFee,
            order.TotalAmount,
            order.TotalCost,
            customer = order.CustomerName,
            phone = order.CustomerPhone,
            address = order.DeliveryAddress,
            order.IsTest,
            stockReturned = restock,
            items = order.Items.Select(i => new
            {
                product = i.DisplayName,
                quantity = i.Quantity,
                poolPieces = i.PoolPieces,
                unitPrice = i.UnitPrice,
                subtotal = i.Subtotal
            }).ToList()
        };

        await using var tx = await _db.Database.BeginTransactionAsync();

        // The audit row is saved first, inside the same transaction as the deletion.
        _db.AuditLogs.Add(NewAudit("Orders", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();

        if (restock)
        {
            foreach (var item in order.Items) await StockHelper.ReturnStockAsync(_db, item);
        }
        await _db.InventoryLogs.Where(l => l.OrderID == id).ExecuteDeleteAsync();
        await _db.StockPoolLogs.Where(l => l.OrderID == id).ExecuteDeleteAsync();
        await _db.OrderItems.Where(i => i.OrderID == id).ExecuteDeleteAsync();
        await _db.Orders.Where(o => o.OrderID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();

        return (true, "Order " + order.OrderNumber + " was removed" + (restock ? " and its items were returned to stock." : "."));
    }

    private async Task<(bool Ok, string Message)> RemoveProductAsync(int id, string reason)
    {
        var product = await _db.Products.AsNoTracking().Include(p => p.Category).FirstOrDefaultAsync(p => p.ProductID == id);
        if (product == null) return (false, "That product no longer exists.");

        bool hasSales = await _db.OrderItems.AnyAsync(i => i.ProductID == id);
        var old = new
        {
            summary = "Product " + product.Label + " - \u20B1" + product.SellingPrice.ToString("N2"),
            product.Name,
            product.Flavor,
            category = product.Category != null ? product.Category.CategoryName : null,
            product.SellingPrice,
            product.CostPrice,
            product.StockQuantity,
            product.IsActive,
            product.IsAvailable,
            product.IsTest,
            product.ImagePath,
            hasSalesHistory = hasSales
        };

        await using var tx = await _db.Database.BeginTransactionAsync();
        if (hasSales)
        {
            // Sold products cannot be erased without breaking past orders, so they are hidden instead.
            _db.AuditLogs.Add(NewAudit("Products", id.ToString(), "DEACTIVATE", old, reason));
            await _db.SaveChangesAsync();
            await _db.Products.Where(p => p.ProductID == id)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, false));
            await tx.CommitAsync();
            return (true, "\"" + product.Label + "\" has sales history, so it was hidden from the POS instead of deleted. Remove its sales records first if you need it gone completely.");
        }

        _db.AuditLogs.Add(NewAudit("Products", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();
        await _db.InventoryLogs.Where(l => l.ProductID == id).ExecuteDeleteAsync();
        await _db.Products.Where(p => p.ProductID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();

        DeleteImage(product.ImagePath); // after the commit: a leftover file is harmless, a missing one is not
        return (true, "Product \"" + product.Label + "\" was removed.");
    }

    private async Task<(bool Ok, string Message)> RemoveCategoryAsync(int id, string reason)
    {
        var category = await _db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.CategoryID == id);
        if (category == null) return (false, "That category no longer exists.");

        int products = await _db.Products.CountAsync(p => p.CategoryID == id);
        if (products > 0)
            return (false, "Nothing was deleted. \"" + category.CategoryName + "\" still has " + products + " product(s). Move or remove them first, or set the category to inactive.");

        var old = new
        {
            summary = "Category " + category.CategoryName,
            category.CategoryName,
            category.DisplayOrder,
            category.IsActive,
            category.IsTest
        };

        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.AuditLogs.Add(NewAudit("Categories", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();
        await _db.Categories.Where(c => c.CategoryID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return (true, "Category \"" + category.CategoryName + "\" was removed.");
    }

    private async Task<(bool Ok, string Message)> RemoveExpenseAsync(int id, string reason)
    {
        var expense = await _db.Expenses.AsNoTracking().FirstOrDefaultAsync(e => e.ExpenseID == id);
        if (expense == null) return (false, "That expense no longer exists.");

        var old = new
        {
            summary = "Expense " + expense.Category + " - \u20B1" + expense.Amount.ToString("N2") + " on " + expense.ExpenseDate.ToString("yyyy-MM-dd"),
            date = expense.ExpenseDate.ToString("yyyy-MM-dd"),
            expense.Category,
            expense.Description,
            expense.Amount,
            expense.IsTest
        };

        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.AuditLogs.Add(NewAudit("Expenses", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();
        await _db.Expenses.Where(e => e.ExpenseID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return (true, "Expense was removed.");
    }

    private async Task<(bool Ok, string Message)> RemoveStockPoolAsync(int id, string reason)
    {
        var pool = await _db.StockPools.AsNoTracking().FirstOrDefaultAsync(x => x.StockPoolID == id);
        if (pool == null) return (false, "That shared stock no longer exists.");

        int users = await _db.Products.CountAsync(p => p.StockPoolID == id);
        if (users > 0)
            return (false, "Nothing was deleted. " + users + " product(s) still use \"" + pool.Name + "\". Edit them to use their own stock first.");

        var old = new
        {
            summary = "Shared stock " + pool.Name + " - " + pool.Quantity + " " + pool.Unit,
            pool.Name,
            pool.Unit,
            pool.Quantity,
            pool.LowStockThreshold,
            pool.IsTest
        };

        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.AuditLogs.Add(NewAudit("StockPools", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();
        await _db.StockPoolLogs.Where(l => l.StockPoolID == id).ExecuteDeleteAsync();
        await _db.StockPools.Where(x => x.StockPoolID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return (true, "Shared stock \"" + pool.Name + "\" was removed.");
    }

    private async Task<(bool Ok, string Message)> RemoveUserAsync(int id, string reason)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserID == id);
        if (user == null) return (false, "That user no longer exists.");
        if (CurrentUserId() == id) return (false, "Nothing was deleted. You cannot delete the account you are signed in with.");
        if (user.Role == Const.Admin && await _db.Users.CountAsync(u => u.Role == Const.Admin) <= 1)
            return (false, "Nothing was deleted. You cannot delete the last Admin account.");
        if (await _db.Orders.AnyAsync(o => o.CashierID == id))
            return (false, "Nothing was deleted. \"" + user.Username + "\" has handled orders, so the account must stay for the sales history.");

        // The password hash is deliberately not copied into the log.
        var old = new { summary = "User " + user.Username + " (" + user.Role + ")", user.Username, user.Role };

        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.AuditLogs.Add(NewAudit("Users", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();
        await _db.DeviceSubscriptions.Where(d => d.UserID == id).ExecuteDeleteAsync();
        await _db.Users.Where(u => u.UserID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return (true, "User \"" + user.Username + "\" was removed.");
    }

    // ------------------------------------------------------------------ Users
    [HttpGet]
    public async Task<IActionResult> Users()
    {
        var rows = await _db.Users.AsNoTracking()
            .OrderBy(u => u.Role).ThenBy(u => u.Username)
            .Select(u => new UserRow
            {
                UserID = u.UserID,
                Username = u.Username,
                Role = u.Role,
                Orders = _db.Orders.Count(o => o.CashierID == u.UserID)
            })
            .ToListAsync();
        return View(rows);
    }

    [HttpPost]
    public async Task<IActionResult> AddUser(string username, string password, string role)
    {
        username = (username ?? "").Trim();
        if (!Regex.IsMatch(username, @"^[A-Za-z0-9._-]{3,50}$"))
        {
            TempData["Error"] = "The username must be 3 to 50 letters, numbers, dots, dashes or underscores.";
            return RedirectToAction("Users");
        }
        if (string.IsNullOrEmpty(password) || password.Length < 8)
        {
            TempData["Error"] = "The password must be at least 8 characters.";
            return RedirectToAction("Users");
        }
        if (role != Const.Admin && role != Const.Cashier)
        {
            TempData["Error"] = "Choose Admin or Cashier.";
            return RedirectToAction("Users");
        }

        var lowered = username.ToLower();
        if (await _db.Users.AnyAsync(u => u.Username.ToLower() == lowered))
        {
            TempData["Error"] = "That username is already taken.";
            return RedirectToAction("Users");
        }

        _db.Users.Add(new User { Username = username, PasswordHash = PasswordHelper.Hash(password), Role = role });
        await _db.SaveChangesAsync();
        TempData["Success"] = "Account \"" + username + "\" created.";
        return RedirectToAction("Users");
    }

    // ------------------------------------------------------------------ Audit logs
    [HttpGet]
    public async Task<IActionResult> AuditLogs(string q, string table, string user, DateTime? fromDate, DateTime? toDate, int page = 1)
    {
        var query = _db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(table)) query = query.Where(a => a.TableName == table);
        if (!string.IsNullOrWhiteSpace(user)) query = query.Where(a => a.PerformedBy == user);
        if (fromDate.HasValue) { var f = fromDate.Value.Date; query = query.Where(a => a.Timestamp >= f); }
        if (toDate.HasValue) { var t = toDate.Value.Date.AddDays(1); query = query.Where(a => a.Timestamp < t); }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(a => a.RecordID.ToLower().Contains(term)
                || a.TableName.ToLower().Contains(term)
                || a.PerformedBy.ToLower().Contains(term)
                || (a.Reason != null && a.Reason.ToLower().Contains(term))
                || (a.OldValues != null && a.OldValues.ToLower().Contains(term)));
        }

        int total = await query.CountAsync();
        int pageCount = Math.Max(1, (int)Math.Ceiling(total / (double)AuditPageSize));
        page = Math.Min(Math.Max(1, page), pageCount);

        var logs = await query.OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.AuditLogID)
            .Skip((page - 1) * AuditPageSize).Take(AuditPageSize).ToListAsync();

        return View(new AuditLogsVM
        {
            Q = q,
            Table = table,
            User = user,
            From = fromDate,
            To = toDate,
            Page = page,
            PageCount = pageCount,
            Total = total,
            Tables = await _db.AuditLogs.Select(a => a.TableName).Distinct().OrderBy(x => x).ToListAsync(),
            Users = await _db.AuditLogs.Select(a => a.PerformedBy).Distinct().OrderBy(x => x).ToListAsync(),
            Rows = logs.Select(a => new AuditRow
            {
                AuditLogID = a.AuditLogID,
                Timestamp = a.Timestamp,
                PerformedBy = a.PerformedBy,
                TableName = a.TableName,
                RecordID = a.RecordID,
                Action = a.Action,
                Reason = a.Reason,
                OldValues = a.OldValues,
                Summary = AuditSummary(a.OldValues)
            }).ToList()
        });
    }

    // The first line shown in the table: the "summary" field saved with every log, or the start of the JSON.
    private static string AuditSummary(string json)
    {
        if (string.IsNullOrEmpty(json)) return "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.String)
                return s.GetString();
        }
        catch (JsonException) { /* not JSON: fall through */ }
        return json.Length > 120 ? json.Substring(0, 120) + "..." : json;
    }
}
