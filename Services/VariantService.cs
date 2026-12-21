using ChicksNDrip.Models;

namespace ChicksNDrip.Services;

/// <summary>One size a product can be sold in, already resolved from the product's own list or its option group.</summary>
public class VariantOption
{
    public int Id { get; set; }
    public string Label { get; set; }
    public decimal Price { get; set; }
    public int Units { get; set; }
}

/// <summary>One thing the cashier or customer can tap: a product, or one size of a product.</summary>
public class MenuSku
{
    public long Id { get; set; }              // productId * 1,000,000 + variant id (unique per product and size)
    public int ProductId { get; set; }
    public int? VariantId { get; set; }
    public int CategoryId { get; set; }
    public string SubCategory { get; set; }
    public string Name { get; set; }
    public string Flavor { get; set; }
    public string VariantLabel { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }            // how many of this size can still be sold
    public int LowStock { get; set; }
    public int? PoolId { get; set; }          // shared stock; negative = the product's own stock shared by its sizes
    public int PoolUnits { get; set; }        // pieces one of this size takes out of that stock
    public int PoolQty { get; set; }
    public bool IsTest { get; set; }
    public bool Available { get; set; }
    public string Image { get; set; }
    public string Initials { get; set; }
}

public static class VariantResolver
{
    // Sizes a product is sold in: its own list when OverrideOptions is on, otherwise its option group, otherwise none.
    // Needs VariantOptions / OptionGroup.Items loaded (Include).
    public static List<VariantOption> Options(Product p)
    {
        if (p.OverrideOptions)
        {
            return (p.VariantOptions ?? new List<ProductVariantOption>())
                .Where(o => o.IsActive)
                .OrderBy(o => o.DisplayOrder).ThenBy(o => o.Label)
                .Select(o => new VariantOption { Id = o.ProductVariantOptionID, Label = o.Label, Price = o.Price, Units = Math.Max(1, o.PoolUnits) })
                .ToList();
        }
        if (p.OptionGroupID.HasValue && p.OptionGroup != null && p.OptionGroup.IsActive)
        {
            return (p.OptionGroup.Items ?? new List<OptionGroupItem>())
                .Where(i => i.IsActive)
                .OrderBy(i => i.DisplayOrder).ThenBy(i => i.Label)
                .Select(i => new VariantOption { Id = i.OptionGroupItemID, Label = i.Label, Price = i.Price, Units = Math.Max(1, i.PoolUnits) })
                .ToList();
        }
        return new List<VariantOption>();
    }

    // Returns an error message, or null when the choice is valid. variant stays null for products without sizes.
    public static string Resolve(Product p, int? variantId, out VariantOption variant)
    {
        variant = null;
        var options = Options(p);
        if (options.Count == 0) return variantId.HasValue ? p.Label + " has no size options." : null;
        if (!variantId.HasValue) return "Choose a size for " + p.Label + ".";
        variant = options.FirstOrDefault(o => o.Id == variantId.Value);
        return variant == null ? "That size of " + p.Label + " is no longer available." : null;
    }

    // Pieces one sale of this line takes out of stock.
    public static int UnitsPerSale(Product p, VariantOption v)
    {
        if (v != null) return v.Units;
        return p.StockPoolID.HasValue ? Math.Max(1, p.PoolUnits) : 1;
    }

    // Cost of one sold line: Product.CostPrice is the cost of one piece when sizes are used.
    public static decimal UnitCost(Product p, VariantOption v) => v != null ? p.CostPrice * v.Units : p.CostPrice;
}

public static class MenuSkus
{
    public static List<MenuSku> Build(IEnumerable<Product> products)
    {
        var list = new List<MenuSku>();
        foreach (var p in products)
        {
            var options = VariantResolver.Options(p);
            if (options.Count == 0) list.Add(Make(p, null));
            else foreach (var o in options) list.Add(Make(p, o));
        }
        return list;
    }

    private static MenuSku Make(Product p, VariantOption v)
    {
        int units = VariantResolver.UnitsPerSale(p, v);
        int? poolId;
        int poolQty;
        int stock;
        if (p.StockPoolID.HasValue)
        {
            poolId = p.StockPoolID;
            poolQty = p.StockPool != null ? p.StockPool.Quantity : 0;
            stock = poolQty / units;
        }
        else if (v != null)
        {
            // Own stock shared by this product's sizes: the browser treats it like a pool so carts cannot overshoot.
            poolId = -p.ProductID;
            poolQty = p.StockQuantity;
            stock = poolQty / units;
        }
        else
        {
            poolId = null;
            poolQty = 0;
            stock = p.StockQuantity;
        }

        return new MenuSku
        {
            Id = (long)p.ProductID * 1000000L + (v != null ? v.Id : 0),
            ProductId = p.ProductID,
            VariantId = v?.Id,
            CategoryId = p.CategoryID,
            SubCategory = p.SubCategory?.Name,
            Name = p.Name,
            Flavor = p.Flavor,
            VariantLabel = v?.Label,
            Price = v != null ? v.Price : p.SellingPrice,
            Stock = stock,
            LowStock = p.LowStockThreshold,
            PoolId = poolId,
            PoolUnits = units,
            PoolQty = poolQty,
            IsTest = p.IsTest,
            Available = p.IsAvailable,
            Image = string.IsNullOrEmpty(p.ImagePath) ? null : p.ImagePath,
            Initials = p.Initials
        };
    }
}
