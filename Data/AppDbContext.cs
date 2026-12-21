using ChicksNDrip.Models;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Data;

public class AppDbContext : DbContext, IDataProtectionKeyContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users { get; set; }
    public DbSet<Category> Categories { get; set; }
    public DbSet<Product> Products { get; set; }
    public DbSet<Order> Orders { get; set; }
    public DbSet<OrderItem> OrderItems { get; set; }
    public DbSet<InventoryLog> InventoryLogs { get; set; }
    public DbSet<Expense> Expenses { get; set; }
    public DbSet<AppSetting> AppSettings { get; set; }
    public DbSet<DeviceSubscription> DeviceSubscriptions { get; set; }
    public DbSet<AuditLog> AuditLogs { get; set; }
    public DbSet<StockPool> StockPools { get; set; }
    public DbSet<StockPoolLog> StockPoolLogs { get; set; }
    public DbSet<SubCategory> SubCategories { get; set; }
    public DbSet<OptionGroup> OptionGroups { get; set; }
    public DbSet<OptionGroupItem> OptionGroupItems { get; set; }
    public DbSet<ProductVariantOption> ProductVariantOptions { get; set; }

    // Keeps login cookies and anti-forgery tokens valid across restarts and redeploys.
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(18, 2);
        // Timestamps are stored as Philippine local time, so use a column type with no time zone.
        if (Database.IsNpgsql()) builder.Properties<DateTime>().HaveColumnType("timestamp without time zone");
    }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.Entity<User>().HasIndex(u => u.Username).IsUnique();
        mb.Entity<Order>().HasIndex(o => o.OrderDate);
        mb.Entity<Expense>().HasIndex(e => e.ExpenseDate);

        mb.Entity<Product>().HasOne(p => p.Category).WithMany(c => c.Products)
            .HasForeignKey(p => p.CategoryID).OnDelete(DeleteBehavior.Restrict);
        // Online orders have no cashier until staff handle them, so the cashier is optional.
        mb.Entity<Order>().HasOne(o => o.Cashier).WithMany()
            .HasForeignKey(o => o.CashierID).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        mb.Entity<Order>().HasIndex(o => o.PublicToken).IsUnique();
        mb.Entity<Order>().HasIndex(o => new { o.Source, o.Status });
        mb.Entity<DeviceSubscription>().HasIndex(s => s.Endpoint).IsUnique();

        mb.Entity<Product>().HasOne(p => p.StockPool).WithMany()
            .HasForeignKey(p => p.StockPoolID).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        mb.Entity<StockPoolLog>().HasOne<StockPool>().WithMany()
            .HasForeignKey(l => l.StockPoolID).OnDelete(DeleteBehavior.Restrict);
        mb.Entity<StockPoolLog>().HasIndex(l => l.OrderID);

        mb.Entity<SubCategory>().HasOne(s => s.Category).WithMany()
            .HasForeignKey(s => s.CategoryID).OnDelete(DeleteBehavior.Restrict);
        mb.Entity<Product>().HasOne(p => p.SubCategory).WithMany()
            .HasForeignKey(p => p.SubCategoryID).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        mb.Entity<Product>().HasOne(p => p.OptionGroup).WithMany()
            .HasForeignKey(p => p.OptionGroupID).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        mb.Entity<OptionGroupItem>().HasOne(i => i.OptionGroup).WithMany(g => g.Items)
            .HasForeignKey(i => i.OptionGroupID).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<ProductVariantOption>().HasOne(o => o.Product).WithMany(p => p.VariantOptions)
            .HasForeignKey(o => o.ProductID).OnDelete(DeleteBehavior.Cascade);

        mb.Entity<AuditLog>().HasIndex(a => a.Timestamp);
        mb.Entity<AuditLog>().HasIndex(a => a.TableName);
        if (Database.IsNpgsql())
            mb.Entity<AuditLog>().Property(a => a.Timestamp).HasColumnType("timestamp without time zone");

        // Be explicit for the one nullable timestamp: Npgsql refuses "unspecified" times in timestamptz columns.
        if (Database.IsNpgsql())
            mb.Entity<Order>().Property(o => o.StatusUpdatedAt).HasColumnType("timestamp without time zone");
        mb.Entity<OrderItem>().HasOne(i => i.Order).WithMany(o => o.Items)
            .HasForeignKey(i => i.OrderID).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<OrderItem>().HasOne(i => i.Product).WithMany()
            .HasForeignKey(i => i.ProductID).OnDelete(DeleteBehavior.Restrict);
        mb.Entity<InventoryLog>().HasOne(l => l.Product).WithMany()
            .HasForeignKey(l => l.ProductID).OnDelete(DeleteBehavior.Restrict);
    }
}
