using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ChicksNDrip.Models
{
    public static class Const
    {
        public const string Admin = "Admin";
        public const string Cashier = "Cashier";
        public const string Completed = "Completed";
        public const string Voided = "Voided";
        public const string StockIn = "StockIn";
        public const string SaleDeduction = "SaleDeduction";
        public const string VoidReturn = "VoidReturn";
        public const string Adjust = "Adjust";

        // Order lifecycle. Status drives the sales figures; FulfillmentStatus is the customer-facing step.
        public const string Pending = "Pending";
        public const string Cancelled = "Cancelled";
        public const string SourcePos = "POS";
        public const string SourceOnline = "Online";
        public const string TypeDelivery = "Delivery";
        public const string StepWaiting = "Waiting";
        public const string StepPreparing = "Preparing";
        public const string StepOnTheWay = "OnTheWay";
        public const string StepDelivered = "Delivered";
        public const string StepCancelled = "Cancelled";

        // Keys of the AppSettings table.
        public const string KeyOnlineEnabled = "online.enabled";
        public const string KeyDeliveryFee = "online.deliveryFee";
        public const string KeyGCashNumber = "gcash.number";
        public const string KeyGCashName = "gcash.name";
        public const string KeyVapidPublic = "vapid.public";
        public const string KeyVapidPrivate = "vapid.private";
        public const decimal DiscountRate = 0.20m;

        public const string PayCash = "Cash";
        public const string PayGCash = "GCash";
        public const string PayBank = "Online Bank";
        public static readonly string[] PaymentMethods = { PayCash, PayGCash, PayBank };
        public static readonly string[] BankSuggestions =
        {
            "BDO", "BPI", "Metrobank", "UnionBank", "Landbank", "Security Bank", "PNB",
            "RCBC", "China Bank", "EastWest", "Maya", "GoTyme", "SeaBank"
        };
        public static readonly string[] ExpenseCategories =
        {
            "Ingredients Restock", "LPG", "Electricity", "Water",
            "Staff Daily Wage", "Packaging", "Miscellaneous"
        };
    }

    public class User
    {
        [Key]
        public int UserID { get; set; }

        [Required, StringLength(50)]
        public string Username { get; set; }

        [Required]
        public string PasswordHash { get; set; }

        [Required, StringLength(20)]
        public string Role { get; set; }
    }

    public class Category
    {
        public int CategoryID { get; set; }

        [Required(ErrorMessage = "Category name is required."), StringLength(80)]
        [Display(Name = "Category Name")]
        public string CategoryName { get; set; }

        [Display(Name = "Display Order")]
        public int DisplayOrder { get; set; }

        public bool IsActive { get; set; }

        // Test items are removed by "Clear test data" in the admin panel.
        public bool IsTest { get; set; }

        public virtual ICollection<Product> Products { get; set; }
    }

    public class Product
    {
        public int ProductID { get; set; }
        public int CategoryID { get; set; }

        [ForeignKey("CategoryID")]
        public virtual Category Category { get; set; }

        [Required, StringLength(100)]
        public string Name { get; set; }

        [StringLength(100)]
        public string Flavor { get; set; }

        public decimal SellingPrice { get; set; }
        public decimal CostPrice { get; set; }
        // Own stock. Ignored when the product draws from a shared stock pool.
        public int StockQuantity { get; set; }
        public int LowStockThreshold { get; set; }

        // Optional shared stock, for example one chicken supply (100 pcs) used by Regular, Boneless and Poppers.
        public int? StockPoolID { get; set; }

        [ForeignKey("StockPoolID")]
        public virtual StockPool StockPool { get; set; }

        // Pieces taken from the pool for every 1 sold.
        public int PoolUnits { get; set; } = 1;

        // Optional sub-category label (for example "Pieces" or "Box") under the category.
        public int? SubCategoryID { get; set; }

        [ForeignKey("SubCategoryID")]
        public virtual SubCategory SubCategory { get; set; }

        // The sizes this product is sold in (1 pc, 2 pcs, Box of 4...). Either a shared option group, or its own list
        // when OverrideOptions is on. Each size has its own price and pieces used.
        public int? OptionGroupID { get; set; }

        [ForeignKey("OptionGroupID")]
        public virtual OptionGroup OptionGroup { get; set; }

        public bool OverrideOptions { get; set; }

        public virtual ICollection<ProductVariantOption> VariantOptions { get; set; }
        public bool IsActive { get; set; }
        public bool IsTest { get; set; }

        // Turn off to show "Not available" on the POS and the customer menu without deleting the product.
        public bool IsAvailable { get; set; } = true;

        // Either a root-relative path (/uploads/products/x.jpg) or a full Supabase Storage URL.
        [StringLength(500)]
        public string ImagePath { get; set; }

        [NotMapped]
        public string Label
        {
            get { return string.IsNullOrWhiteSpace(Flavor) ? Name : Name + " - " + Flavor; }
        }

        // How many can still be sold. For pooled products this needs StockPool to be loaded (Include).
        [NotMapped]
        public int AvailableStock
        {
            get
            {
                if (!StockPoolID.HasValue) return StockQuantity;
                return StockPool == null ? 0 : StockPool.Quantity / Math.Max(1, PoolUnits);
            }
        }

        [NotMapped]
        public string StockStatus
        {
            get
            {
                if (AvailableStock <= 0) return "out";
                if (AvailableStock <= LowStockThreshold) return "low";
                return "ok";
            }
        }

        [NotMapped]
        public string Initials
        {
            get
            {
                var s = (Name ?? "").Trim();
                if (s.Length == 0) return "?";
                var parts = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var r = parts.Length > 1 ? parts[0].Substring(0, 1) + parts[1].Substring(0, 1) : s.Substring(0, Math.Min(2, s.Length));
                return r.ToUpperInvariant();
            }
        }
    }

    public class Order
    {
        public int OrderID { get; set; }

        [Required, StringLength(30)]
        public string OrderNumber { get; set; }

        public DateTime OrderDate { get; set; }

        [Required, StringLength(20)]
        public string OrderType { get; set; }

        [StringLength(20)]
        public string DiscountType { get; set; }

        public decimal DiscountAmount { get; set; }

        // Optional delivery fee. It is part of TotalAmount (what the customer pays) but is reported separately.
        public decimal DeliveryFee { get; set; }

        [Required, StringLength(20)]
        public string PaymentMethod { get; set; }

        [StringLength(60)]
        public string BankName { get; set; }

        public bool IsTest { get; set; }

        // Amount collected from the customer = items - discount + delivery fee.
        public decimal TotalAmount { get; set; }
        public decimal TotalCost { get; set; }
        public decimal CashTendered { get; set; }
        public decimal ChangeAmount { get; set; }
        public int? CashierID { get; set; }

        [ForeignKey("CashierID")]
        public virtual User Cashier { get; set; }

        // Pending (online order in progress) | Completed | Voided | Cancelled
        [Required, StringLength(20)]
        public string Status { get; set; }

        [Required, StringLength(10)]
        public string Source { get; set; } = Const.SourcePos;

        // Online orders only: Waiting | Preparing | OnTheWay | Delivered | Cancelled
        [StringLength(20)]
        public string FulfillmentStatus { get; set; }

        [StringLength(60)]
        public string CustomerName { get; set; }

        [StringLength(30)]
        public string CustomerPhone { get; set; }

        // Block and lot.
        [StringLength(250)]
        public string DeliveryAddress { get; set; }

        [StringLength(300)]
        public string CustomerNotes { get; set; }

        // GCash reference number typed by the customer (optional).
        [StringLength(60)]
        public string PaymentReference { get; set; }

        // Random token in the customer's tracking link, so order pages cannot be guessed.
        [StringLength(40)]
        public string PublicToken { get; set; }

        public DateTime? StatusUpdatedAt { get; set; }

        public virtual ICollection<OrderItem> Items { get; set; }
    }

    public class OrderItem
    {
        public int OrderItemID { get; set; }
        public int OrderID { get; set; }

        [ForeignKey("OrderID")]
        public virtual Order Order { get; set; }

        public int ProductID { get; set; }

        [ForeignKey("ProductID")]
        public virtual Product Product { get; set; }

        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal UnitCost { get; set; }
        public decimal Subtotal { get; set; }

        // Snapshot of where this line's stock came from, so a void or cancel can put it back correctly.
        public int? StockPoolID { get; set; }

        // Pieces taken from stock for this line (pool, or the product's own stock). 0 on orders made before variants.
        public int PoolPieces { get; set; }

        // Snapshot of the size that was sold, so receipts and history never change if the options are edited later.
        public int? VariantOptionId { get; set; }

        [StringLength(60)]
        public string VariantLabel { get; set; }

        [NotMapped]
        public string DisplayName
        {
            get
            {
                var name = Product != null ? Product.Label : "(deleted product)";
                return string.IsNullOrEmpty(VariantLabel) ? name : name + " - " + VariantLabel;
            }
        }
    }

    public class InventoryLog
    {
        [Key]
        public int LogID { get; set; }
        public int ProductID { get; set; }

        [ForeignKey("ProductID")]
        public virtual Product Product { get; set; }

        [Required, StringLength(20)]
        public string ActionType { get; set; }

        public int QuantityChanged { get; set; }
        public decimal UnitCost { get; set; }
        public DateTime DateLogged { get; set; }

        // The order that caused this movement (sale or void), when there is one.
        public int? OrderID { get; set; }
    }

    public class Expense
    {
        public int ExpenseID { get; set; }
        public DateTime ExpenseDate { get; set; }

        [Required, StringLength(60)]
        public string Category { get; set; }

        [StringLength(250)]
        public string Description { get; set; }

        public decimal Amount { get; set; }
        public bool IsTest { get; set; }
    }

    // One supply counted in pieces (for example "Chicken", 100 pcs) shared by several products.
    public class StockPool
    {
        public int StockPoolID { get; set; }

        [Required, StringLength(80)]
        public string Name { get; set; }

        [Required, StringLength(20)]
        public string Unit { get; set; } = "pcs";

        public int Quantity { get; set; }
        public int LowStockThreshold { get; set; }
        public bool IsTest { get; set; }

        [NotMapped]
        public string StockStatus
        {
            get
            {
                if (Quantity <= 0) return "out";
                if (Quantity <= LowStockThreshold) return "low";
                return "ok";
            }
        }
    }

    public class StockPoolLog
    {
        public int StockPoolLogID { get; set; }
        public int StockPoolID { get; set; }
        public int? ProductID { get; set; }
        public int? OrderID { get; set; }

        // StockIn | Sale (SaleDeduction) | VoidReturn | Adjust
        [Required, StringLength(20)]
        public string ActionType { get; set; }

        public int QuantityChanged { get; set; }
        public DateTime DateLogged { get; set; }
    }

    public class SubCategory
    {
        public int SubCategoryID { get; set; }
        public int CategoryID { get; set; }

        [ForeignKey("CategoryID")]
        public virtual Category Category { get; set; }

        [Required, StringLength(80)]
        public string Name { get; set; }

        public int DisplayOrder { get; set; }
        public bool IsActive { get; set; } = true;
    }

    // A reusable list of sizes, for example "Chicken pieces": 1 pc, 2 pcs, Box of 4.
    public class OptionGroup
    {
        public int OptionGroupID { get; set; }

        [Required, StringLength(80)]
        public string Name { get; set; }

        public bool IsActive { get; set; } = true;
        public virtual ICollection<OptionGroupItem> Items { get; set; }
    }

    public class OptionGroupItem
    {
        public int OptionGroupItemID { get; set; }
        public int OptionGroupID { get; set; }

        [ForeignKey("OptionGroupID")]
        public virtual OptionGroup OptionGroup { get; set; }

        [Required, StringLength(60)]
        public string Label { get; set; }

        // Selling price of one of this size.
        public decimal Price { get; set; }

        // Pieces taken from stock for one of this size (1 pc = 1, 2 pcs = 2, Box of 4 = 4).
        public int PoolUnits { get; set; } = 1;

        public int DisplayOrder { get; set; }
        public bool IsActive { get; set; } = true;
    }

    // A size list that belongs to one product only (used when Product.OverrideOptions is on).
    public class ProductVariantOption
    {
        public int ProductVariantOptionID { get; set; }
        public int ProductID { get; set; }

        [ForeignKey("ProductID")]
        public virtual Product Product { get; set; }

        [Required, StringLength(60)]
        public string Label { get; set; }

        public decimal Price { get; set; }
        public int PoolUnits { get; set; } = 1;
        public int DisplayOrder { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public class AppSetting
    {
        [Key, StringLength(100)]
        public string Key { get; set; }

        [StringLength(2000)]
        public string Value { get; set; }
    }

    // A phone, tablet or computer that turned on order alerts (Web Push).
    public class DeviceSubscription
    {
        public int DeviceSubscriptionID { get; set; }

        [Required, StringLength(1000)]
        public string Endpoint { get; set; }

        [Required, StringLength(200)]
        public string P256dh { get; set; }

        [Required, StringLength(100)]
        public string Auth { get; set; }

        public int? UserID { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
