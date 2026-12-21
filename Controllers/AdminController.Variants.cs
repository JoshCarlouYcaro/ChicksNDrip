using ChicksNDrip.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

// Sizes (1 pc, 2 pcs, Box of 4...) and sub-categories, all typed in by the admin.
public partial class AdminController
{
    [HttpGet]
    public IActionResult Variants()
    {
        return View(new VariantsVM
        {
            Categories = _db.Categories.AsNoTracking().OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList(),
            SubCategories = _db.SubCategories.AsNoTracking().Include(s => s.Category)
                .OrderBy(s => s.Category.DisplayOrder).ThenBy(s => s.DisplayOrder).ThenBy(s => s.Name).ToList(),
            Groups = _db.OptionGroups.AsNoTracking().Include(g => g.Items).OrderBy(g => g.Name).ToList()
        });
    }

    [HttpPost]
    public IActionResult SaveSubCategory(int id, int categoryId, string name, int displayOrder, bool isActive = true)
    {
        name = (name ?? "").Trim();
        if (name.Length < 2 || name.Length > 80) return VariantError("The sub-category name must be 2 to 80 characters.");
        if (!_db.Categories.Any(c => c.CategoryID == categoryId)) return VariantError("Choose a category.");
        var lowered = name.ToLower();
        if (_db.SubCategories.Any(s => s.CategoryID == categoryId && s.Name.ToLower() == lowered && s.SubCategoryID != id))
            return VariantError("That category already has a sub-category named \"" + name + "\".");

        if (id == 0)
        {
            _db.SubCategories.Add(new SubCategory { CategoryID = categoryId, Name = name, DisplayOrder = displayOrder, IsActive = isActive });
        }
        else
        {
            var sub = _db.SubCategories.Find(id);
            if (sub == null) return NotFound();
            sub.CategoryID = categoryId;
            sub.Name = name;
            sub.DisplayOrder = displayOrder;
            sub.IsActive = isActive;
        }
        _db.SaveChanges();
        TempData["Success"] = "Sub-category \"" + name + "\" saved.";
        return RedirectToAction("Variants");
    }

    [HttpPost]
    public IActionResult SaveOptionGroup(int id, string name, bool isActive = true)
    {
        name = (name ?? "").Trim();
        if (name.Length < 2 || name.Length > 80) return VariantError("The name must be 2 to 80 characters.");
        var lowered = name.ToLower();
        if (_db.OptionGroups.Any(g => g.Name.ToLower() == lowered && g.OptionGroupID != id))
            return VariantError("A size list named \"" + name + "\" already exists.");

        if (id == 0)
        {
            _db.OptionGroups.Add(new OptionGroup { Name = name, IsActive = isActive });
        }
        else
        {
            var group = _db.OptionGroups.Find(id);
            if (group == null) return NotFound();
            group.Name = name;
            group.IsActive = isActive;
        }
        _db.SaveChanges();
        TempData["Success"] = "Size list \"" + name + "\" saved.";
        return RedirectToAction("Variants");
    }

    // owner "Group": a size of a shared size list (ownerId = the list). owner "Product": a size of one product.
    [HttpPost]
    public IActionResult SaveOption(string owner, int ownerId, int id, string label, decimal price, int poolUnits, int displayOrder, bool isActive = true)
    {
        label = (label ?? "").Trim();
        if (label.Length < 1 || label.Length > 60) return OptionError(owner, ownerId, "The size name must be 1 to 60 characters.");
        if (price < 0 || price > 1000000) return OptionError(owner, ownerId, "Enter a valid price.");
        if (poolUnits < 1 || poolUnits > 1000) return OptionError(owner, ownerId, "Pieces used must be 1 or more.");

        if (owner == "Group")
        {
            if (!_db.OptionGroups.Any(g => g.OptionGroupID == ownerId)) return NotFound();
            if (id == 0)
            {
                _db.OptionGroupItems.Add(new OptionGroupItem { OptionGroupID = ownerId, Label = label, Price = price, PoolUnits = poolUnits, DisplayOrder = displayOrder, IsActive = isActive });
            }
            else
            {
                var item = _db.OptionGroupItems.FirstOrDefault(i => i.OptionGroupItemID == id && i.OptionGroupID == ownerId);
                if (item == null) return NotFound();
                item.Label = label; item.Price = price; item.PoolUnits = poolUnits; item.DisplayOrder = displayOrder; item.IsActive = isActive;
            }
        }
        else if (owner == "Product")
        {
            if (!_db.Products.Any(p => p.ProductID == ownerId)) return NotFound();
            if (id == 0)
            {
                _db.ProductVariantOptions.Add(new ProductVariantOption { ProductID = ownerId, Label = label, Price = price, PoolUnits = poolUnits, DisplayOrder = displayOrder, IsActive = isActive });
            }
            else
            {
                var option = _db.ProductVariantOptions.FirstOrDefault(o => o.ProductVariantOptionID == id && o.ProductID == ownerId);
                if (option == null) return NotFound();
                option.Label = label; option.Price = price; option.PoolUnits = poolUnits; option.DisplayOrder = displayOrder; option.IsActive = isActive;
            }
        }
        else
        {
            return NotFound();
        }
        _db.SaveChanges();
        TempData["Success"] = "Size \"" + label + "\" saved.";
        return OptionBack(owner, ownerId);
    }

    [HttpGet]
    public IActionResult ProductOptions(int id)
    {
        var product = _db.Products.AsNoTracking().Include(p => p.VariantOptions).Include(p => p.OptionGroup).FirstOrDefault(p => p.ProductID == id);
        if (product == null) return NotFound();
        return View(new ProductOptionsVM
        {
            Product = product,
            Options = product.VariantOptions.OrderBy(o => o.DisplayOrder).ThenBy(o => o.Label).ToList()
        });
    }

    private IActionResult VariantError(string message)
    {
        TempData["Error"] = message;
        return RedirectToAction("Variants");
    }

    private IActionResult OptionError(string owner, int ownerId, string message)
    {
        TempData["Error"] = message;
        return OptionBack(owner, ownerId);
    }

    private IActionResult OptionBack(string owner, int ownerId)
    {
        return owner == "Product" ? RedirectToAction("ProductOptions", new { id = ownerId }) : RedirectToAction("Variants");
    }

    // ------------------------------------------------------------------ removal (called from Remove, REMOVE-confirmed and audited)
    private async Task<(bool Ok, string Message)> RemoveSubCategoryAsync(int id, string reason)
    {
        var sub = await _db.SubCategories.AsNoTracking().Include(s => s.Category).FirstOrDefaultAsync(s => s.SubCategoryID == id);
        if (sub == null) return (false, "That sub-category no longer exists.");

        var old = new { summary = "Sub-category " + sub.Name, sub.Name, category = sub.Category?.CategoryName, sub.DisplayOrder, sub.IsActive };
        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.AuditLogs.Add(NewAudit("SubCategories", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();
        // Products that used it simply lose the label.
        await _db.Products.Where(p => p.SubCategoryID == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.SubCategoryID, p => (int?)null));
        await _db.SubCategories.Where(s => s.SubCategoryID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return (true, "Sub-category \"" + sub.Name + "\" was removed.");
    }

    private async Task<(bool Ok, string Message)> RemoveOptionGroupAsync(int id, string reason)
    {
        var group = await _db.OptionGroups.AsNoTracking().Include(g => g.Items).FirstOrDefaultAsync(g => g.OptionGroupID == id);
        if (group == null) return (false, "That size list no longer exists.");

        int users = await _db.Products.CountAsync(p => p.OptionGroupID == id);
        if (users > 0) return (false, "Nothing was deleted. " + users + " product(s) still use \"" + group.Name + "\". Change their sizes first.");

        var old = new
        {
            summary = "Size list " + group.Name + " (" + group.Items.Count + " sizes)",
            group.Name,
            sizes = group.Items.OrderBy(i => i.DisplayOrder).Select(i => new { i.Label, i.Price, pieces = i.PoolUnits, i.IsActive }).ToList()
        };
        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.AuditLogs.Add(NewAudit("OptionGroups", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();
        await _db.OptionGroupItems.Where(i => i.OptionGroupID == id).ExecuteDeleteAsync();
        await _db.OptionGroups.Where(g => g.OptionGroupID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return (true, "Size list \"" + group.Name + "\" was removed.");
    }

    private async Task<(bool Ok, string Message)> RemoveOptionGroupItemAsync(int id, string reason)
    {
        var item = await _db.OptionGroupItems.AsNoTracking().Include(i => i.OptionGroup).FirstOrDefaultAsync(i => i.OptionGroupItemID == id);
        if (item == null) return (false, "That size no longer exists.");

        var old = new { summary = "Size " + item.Label + " - \u20B1" + item.Price.ToString("N2"), list = item.OptionGroup?.Name, item.Label, item.Price, pieces = item.PoolUnits };
        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.AuditLogs.Add(NewAudit("OptionGroupItems", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();
        await _db.OptionGroupItems.Where(i => i.OptionGroupItemID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return (true, "Size \"" + item.Label + "\" was removed. Past orders keep their size name.");
    }

    private async Task<(bool Ok, string Message)> RemoveProductOptionAsync(int id, string reason)
    {
        var option = await _db.ProductVariantOptions.AsNoTracking().Include(o => o.Product).FirstOrDefaultAsync(o => o.ProductVariantOptionID == id);
        if (option == null) return (false, "That size no longer exists.");

        var old = new { summary = "Product size " + option.Label + " - \u20B1" + option.Price.ToString("N2"), product = option.Product?.Label, option.Label, option.Price, pieces = option.PoolUnits };
        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.AuditLogs.Add(NewAudit("ProductVariantOptions", id.ToString(), "DELETE", old, reason));
        await _db.SaveChangesAsync();
        await _db.ProductVariantOptions.Where(o => o.ProductVariantOptionID == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return (true, "Size \"" + option.Label + "\" was removed. Past orders keep their size name.");
    }
}
