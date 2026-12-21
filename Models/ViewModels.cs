using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ChicksNDrip.Models
{
    public class LoginViewModel
    {
        [Required(ErrorMessage = "Enter your username.")]
        public string Username { get; set; }

        [Required(ErrorMessage = "Enter your password."), DataType(DataType.Password)]
        public string Password { get; set; }

        [Display(Name = "Keep me signed in on this device")]
        public bool RememberMe { get; set; } = true;
    }

    public class OrderRow
    {
        public int OrderID { get; set; }
        public string OrderNumber { get; set; }
        public DateTime OrderDate { get; set; }
        public string OrderType { get; set; }
        public int ItemsSold { get; set; }
        public decimal DeliveryFee { get; set; }
        public decimal TotalAmount { get; set; }
        public string PaymentMethod { get; set; }
        public string BankName { get; set; }
        public bool IsTest { get; set; }
        public string Source { get; set; }
        public string FulfillmentStatus { get; set; }
        public string CustomerName { get; set; }
        public string ItemsText { get; set; }
        public string Status { get; set; }
    }

    public class BestSellerRow
    {
        public string Name { get; set; }
        public int Quantity { get; set; }
        public decimal Revenue { get; set; }
    }

    public class BankRow
    {
        public string Name { get; set; }
        public int Count { get; set; }
        public decimal Amount { get; set; }
    }

    // Figures for one period. Sales exclude delivery fees; Cash + GCash + Bank = Sales + Delivery.
    public class PeriodSummary
    {
        public int Orders { get; set; }
        public decimal Sales { get; set; }
        public decimal Cogs { get; set; }
        public decimal Expenses { get; set; }
        public decimal Delivery { get; set; }

        public decimal Cash { get; set; }
        public int CashCount { get; set; }
        public decimal GCash { get; set; }
        public int GCashCount { get; set; }
        public decimal Bank { get; set; }
        public int BankCount { get; set; }

        public int OnlineOrders { get; set; }
        public decimal OnlineSales { get; set; }

        public decimal Costs { get { return Cogs + Expenses; } }
        public decimal Net { get { return Sales - Cogs - Expenses; } }
        public decimal Collected { get { return Cash + GCash + Bank; } }
    }

    public class OnlineStats
    {
        public int Waiting { get; set; }
        public int Preparing { get; set; }
        public int OnTheWay { get; set; }
        public int Delivered { get; set; }
        public int Cancelled { get; set; }
        public int ActiveNow { get; set; }
    }

    public class DashboardVM
    {
        public string Range { get; set; }
        public string RangeLabel { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }

        public PeriodSummary Today { get; set; }
        public PeriodSummary Overall { get; set; }
        public OnlineStats OnlineToday { get; set; }
        public PeriodSummary Period { get; set; }
        public List<BankRow> Banks { get; set; }

        public List<BestSellerRow> BestSellers { get; set; }
        public List<OrderRow> Recent { get; set; }

        public int TestCategories { get; set; }
        public int TestProducts { get; set; }
        public int TestOrders { get; set; }
    }

    public class DayRow
    {
        public DateTime Date { get; set; }
        public string Label { get; set; }
        public int Orders { get; set; }
        public decimal Sales { get; set; }
        public decimal Delivery { get; set; }
        public decimal Cogs { get; set; }
        public decimal Expenses { get; set; }
        public decimal Net { get { return Sales - Cogs - Expenses; } }
    }

    public class ReportVM
    {
        public string Range { get; set; }
        public string RangeLabel { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public bool ByMonth { get; set; }

        public PeriodSummary Period { get; set; }
        public PeriodSummary Overall { get; set; }
        public OnlineStats Online { get; set; }
        public List<BankRow> Banks { get; set; }
        public List<BestSellerRow> BestSellers { get; set; }
        public List<DayRow> Days { get; set; }
    }

    public class RecordsVM
    {
        public string Range { get; set; }
        public string RangeLabel { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public string Source { get; set; }
        public string Status { get; set; }
        public string Q { get; set; }

        public int Page { get; set; }
        public int PageCount { get; set; }
        public int TotalRecords { get; set; }

        // Totals for the records that match the filters (completed orders only).
        public decimal FilteredSales { get; set; }
        public decimal FilteredDelivery { get; set; }
        public int FilteredCompleted { get; set; }

        public PeriodSummary Overall { get; set; }
        public List<OrderRow> Rows { get; set; }
    }

    public class UserRow
    {
        public int UserID { get; set; }
        public string Username { get; set; }
        public string Role { get; set; }
        public int Orders { get; set; }
    }

    public class AuditRow
    {
        public int AuditLogID { get; set; }
        public DateTime Timestamp { get; set; }
        public string PerformedBy { get; set; }
        public string TableName { get; set; }
        public string RecordID { get; set; }
        public string Action { get; set; }
        public string Reason { get; set; }
        public string Summary { get; set; }
        public string OldValues { get; set; }
    }

    public class AuditLogsVM
    {
        public string Q { get; set; }
        public string Table { get; set; }
        public string User { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public int Page { get; set; }
        public int PageCount { get; set; }
        public int Total { get; set; }
        public List<string> Tables { get; set; }
        public List<string> Users { get; set; }
        public List<AuditRow> Rows { get; set; }
    }

    public class PoolRow
    {
        public int StockPoolID { get; set; }
        public string Name { get; set; }
        public string Unit { get; set; }
        public int Quantity { get; set; }
        public int LowStockThreshold { get; set; }
        public bool IsTest { get; set; }
        public string Status { get; set; }
        public List<string> Products { get; set; }
    }

    public class PoolLogRow
    {
        public DateTime DateLogged { get; set; }
        public string PoolName { get; set; }
        public string Unit { get; set; }
        public string ProductLabel { get; set; }
        public string ActionType { get; set; }
        public int QuantityChanged { get; set; }
    }

    public class VariantsVM
    {
        public List<Category> Categories { get; set; }
        public List<SubCategory> SubCategories { get; set; }
        public List<OptionGroup> Groups { get; set; }
    }

    public class ProductOptionsVM
    {
        public Product Product { get; set; }
        public List<ProductVariantOption> Options { get; set; }
    }

    public class TestDataVM
    {
        public int Categories { get; set; }
        public int Products { get; set; }
        public int Orders { get; set; }
        public int Expenses { get; set; }
        public int AllCategories { get; set; }
        public int AllProducts { get; set; }
        public int AllOrders { get; set; }
        public int AllExpenses { get; set; }
    }

    public class ProductFormVM
    {
        public int ProductID { get; set; }

        [Required(ErrorMessage = "Select a category.")]
        [Display(Name = "Category")]
        public int? CategoryID { get; set; }

        [Required(ErrorMessage = "Product name is required."), StringLength(100)]
        [Display(Name = "Product Name")]
        public string Name { get; set; }

        [StringLength(100)]
        [Display(Name = "Flavor Name")]
        public string Flavor { get; set; }

        [Required(ErrorMessage = "Enter a selling price."), Range(0.01, 1000000, ErrorMessage = "Selling price must be greater than zero.")]
        [Display(Name = "Selling Price")]
        public decimal? SellingPrice { get; set; }

        [Required(ErrorMessage = "Enter a cost price."), Range(0, 1000000, ErrorMessage = "Cost price cannot be negative.")]
        [Display(Name = "Cost Price / COGS")]
        public decimal? CostPrice { get; set; }

        [Range(0, 1000000, ErrorMessage = "Stock cannot be negative.")]
        [Display(Name = "Initial Stock Quantity")]
        public int StockQuantity { get; set; }

        [Range(0, 100000, ErrorMessage = "Alert level cannot be negative.")]
        [Display(Name = "Low-Stock Alert Level")]
        public int LowStockThreshold { get; set; }

        [Display(Name = "Active / Show on POS")]
        public bool IsActive { get; set; }

        [Display(Name = "Test item")]
        public bool IsTest { get; set; }

        [Display(Name = "Available")]
        public bool IsAvailable { get; set; } = true;

        [Display(Name = "Shared stock")]
        public int? StockPoolID { get; set; }

        [Range(1, 1000, ErrorMessage = "Enter how many pieces one sale uses (1 or more).")]
        [Display(Name = "Pieces used per 1 sold")]
        public int PoolUnits { get; set; } = 1;

        public IEnumerable<SelectListItem> Pools { get; set; }

        [Display(Name = "Sub-category")]
        public int? SubCategoryID { get; set; }

        [Display(Name = "Sizes")]
        public int? OptionGroupID { get; set; }

        [Display(Name = "Use this product's own sizes and prices")]
        public bool OverrideOptions { get; set; }

        public IEnumerable<SelectListItem> SubCategories { get; set; }
        public IEnumerable<SelectListItem> OptionGroups { get; set; }

        public string ExistingImagePath { get; set; }

        [Display(Name = "Remove current image")]
        public bool RemoveImage { get; set; }

        public IFormFile ImageFile { get; set; }

        public IEnumerable<SelectListItem> Categories { get; set; }
    }

    public class SettingsVM
    {
        public bool OnlineEnabled { get; set; }
        public decimal DeliveryFee { get; set; }
        public string GCashNumber { get; set; }
        public string GCashName { get; set; }

        public string CustomerUrl { get; set; }
        public int PushDevices { get; set; }
        public string StorageMode { get; set; }
    }

    public class PlaceOrderRequest
    {
        public string Name { get; set; }
        public string Phone { get; set; }
        public string Address { get; set; }
        public string Notes { get; set; }
        public string PaymentMethod { get; set; }
        public string PaymentReference { get; set; }
        public decimal CashAmount { get; set; }
        public List<CartItemDto> Items { get; set; }
    }

    public class SetStatusRequest
    {
        public int OrderId { get; set; }
        public string Status { get; set; }
    }

    public class ProductToggleRequest
    {
        public int ProductId { get; set; }
    }

    public class PushKeysDto
    {
        public string P256dh { get; set; }
        public string Auth { get; set; }
    }

    public class PushSubscribeRequest
    {
        public string Endpoint { get; set; }
        public PushKeysDto Keys { get; set; }
    }

    public class CartItemDto
    {
        public int ProductId { get; set; }

        // The chosen size (ProductVariantOption or OptionGroupItem id). Null for products without sizes.
        public int? VariantOptionId { get; set; }

        public int Quantity { get; set; }
    }

    public class CheckoutRequest
    {
        public string OrderType { get; set; }
        public string DiscountType { get; set; }
        public string PaymentMethod { get; set; }
        public string BankName { get; set; }
        public decimal DeliveryFee { get; set; }
        public decimal CashTendered { get; set; }
        public List<CartItemDto> Items { get; set; }
    }
}
