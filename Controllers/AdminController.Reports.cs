using ChicksNDrip.Helpers;
using ChicksNDrip.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

// Reports (Today, Yesterday, This week, This month, ...) and the full list of sales records.
public partial class AdminController
{
    private static readonly DateTime AllTimeStart = new DateTime(2000, 1, 1);
    private const int RecordsPageSize = 40;

    private static IQueryable<OrderRow> ToRows(IQueryable<Order> query)
    {
        return query.Select(o => new OrderRow
        {
            OrderID = o.OrderID,
            OrderNumber = o.OrderNumber,
            OrderDate = o.OrderDate,
            OrderType = o.OrderType,
            ItemsSold = o.Items.Sum(i => i.Quantity),
            DeliveryFee = o.DeliveryFee,
            TotalAmount = o.TotalAmount,
            PaymentMethod = o.PaymentMethod,
            BankName = o.BankName,
            IsTest = o.IsTest,
            Source = o.Source,
            FulfillmentStatus = o.FulfillmentStatus,
            CustomerName = o.CustomerName,
            Status = o.Status
        });
    }

    // start is inclusive, end is exclusive.
    private static void ResolveRange(string range, DateTime? fromDate, DateTime? toDate,
        out string key, out DateTime start, out DateTime end, out string label)
    {
        var today = AppClock.Today;
        int sinceMonday = ((int)today.DayOfWeek + 6) % 7;
        switch ((range ?? "today").ToLowerInvariant())
        {
            case "yesterday":
                key = "yesterday"; start = today.AddDays(-1); end = today; label = "Yesterday"; break;
            case "week":
                key = "week"; start = today.AddDays(-sinceMonday); end = start.AddDays(7); label = "This week"; break;
            case "lastweek":
                key = "lastweek"; start = today.AddDays(-sinceMonday - 7); end = start.AddDays(7); label = "Last week"; break;
            case "month":
                key = "month"; start = new DateTime(today.Year, today.Month, 1); end = start.AddMonths(1); label = "This month"; break;
            case "lastmonth":
                key = "lastmonth"; start = new DateTime(today.Year, today.Month, 1).AddMonths(-1); end = start.AddMonths(1); label = "Last month"; break;
            case "year":
                key = "year"; start = new DateTime(today.Year, 1, 1); end = start.AddYears(1); label = "This year"; break;
            case "all":
                key = "all"; start = AllTimeStart; end = today.AddDays(1); label = "All time"; break;
            case "custom":
                key = "custom";
                start = (fromDate ?? today).Date;
                end = (toDate ?? start).Date.AddDays(1);
                if (end <= start) end = start.AddDays(1);
                label = start.ToString("MMM d, yyyy") + (end.AddDays(-1) > start ? " to " + end.AddDays(-1).ToString("MMM d, yyyy") : "");
                break;
            default:
                key = "today"; start = today; end = today.AddDays(1); label = "Today"; break;
        }
    }

    [HttpGet]
    public IActionResult Reports(string range, DateTime? fromDate, DateTime? toDate)
    {
        ResolveRange(range, fromDate, toDate, out var key, out var start, out var end, out var label);

        var period = Summarize(start, end, out var banks);
        var overall = Summarize(AllTimeStart, AppClock.Today.AddDays(1), out _);

        // Aggregated in memory so decimal sums behave the same on PostgreSQL and SQLite.
        var items = _db.OrderItems.AsNoTracking()
            .Where(i => i.Order.Status == Const.Completed && i.Order.OrderDate >= start && i.Order.OrderDate < end)
            .Select(i => new { i.ProductID, i.Quantity, i.Subtotal })
            .ToList();
        var best = items
            .GroupBy(i => i.ProductID)
            .Select(g => new { ProductID = g.Key, Qty = g.Sum(x => x.Quantity), Revenue = g.Sum(x => x.Subtotal) })
            .OrderByDescending(x => x.Qty).ThenByDescending(x => x.Revenue)
            .Take(10)
            .ToList();
        var ids = best.Select(b => b.ProductID).ToList();
        var names = _db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.ProductID))
            .ToList()
            .ToDictionary(p => p.ProductID, p => p.Label);

        // Sales by day (or by month for long ranges).
        var completed = _db.Orders.AsNoTracking()
            .Where(o => o.Status == Const.Completed && o.OrderDate >= start && o.OrderDate < end)
            .Select(o => new { o.OrderDate, o.TotalAmount, o.TotalCost, o.DeliveryFee })
            .ToList();
        var expenseRows = _db.Expenses.AsNoTracking()
            .Where(e => e.ExpenseDate >= start && e.ExpenseDate < end)
            .Select(e => new { e.ExpenseDate, e.Amount })
            .ToList();

        bool byMonth = (end - start).TotalDays > 62;
        var days = new Dictionary<DateTime, DayRow>();
        DayRow RowFor(DateTime date)
        {
            var bucket = byMonth ? new DateTime(date.Year, date.Month, 1) : date.Date;
            if (!days.TryGetValue(bucket, out var row))
            {
                row = new DayRow { Date = bucket, Label = byMonth ? bucket.ToString("MMM yyyy") : bucket.ToString("ddd, MMM d") };
                days[bucket] = row;
            }
            return row;
        }
        foreach (var o in completed)
        {
            var row = RowFor(o.OrderDate);
            row.Orders++;
            row.Sales += o.TotalAmount - o.DeliveryFee;
            row.Delivery += o.DeliveryFee;
            row.Cogs += o.TotalCost;
        }
        foreach (var e in expenseRows) RowFor(e.ExpenseDate).Expenses += e.Amount;

        return View(new ReportVM
        {
            Range = key,
            RangeLabel = label,
            From = start,
            To = end.AddDays(-1),
            ByMonth = byMonth,
            Period = period,
            Overall = overall,
            Online = OnlineStatsFor(start, end),
            Banks = banks,
            BestSellers = best.Select(b => new BestSellerRow { Name = names[b.ProductID], Quantity = b.Qty, Revenue = b.Revenue }).ToList(),
            Days = days.Values.OrderByDescending(d => d.Date).ToList()
        });
    }

    // Every order (manual and online) with filters, totals, and a Remove button for each record.
    [HttpGet]
    public IActionResult Records(string range, DateTime? fromDate, DateTime? toDate, string source, string status, string q, int page = 1)
    {
        ResolveRange(range ?? "month", fromDate, toDate, out var key, out var start, out var end, out var label);

        var query = _db.Orders.AsNoTracking().Where(o => o.OrderDate >= start && o.OrderDate < end);
        if (source == Const.SourcePos || source == Const.SourceOnline) query = query.Where(o => o.Source == source);
        else source = null;
        if (status == Const.Completed || status == Const.Pending || status == Const.Voided || status == Const.Cancelled)
            query = query.Where(o => o.Status == status);
        else status = null;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(o => o.OrderNumber.ToLower().Contains(term)
                || (o.CustomerName != null && o.CustomerName.ToLower().Contains(term))
                || (o.CustomerPhone != null && o.CustomerPhone.Contains(term)));
        }

        int total = query.Count();
        int pageCount = Math.Max(1, (int)Math.Ceiling(total / (double)RecordsPageSize));
        page = Math.Min(Math.Max(1, page), pageCount);

        var money = query.Where(o => o.Status == Const.Completed)
            .Select(o => new { o.TotalAmount, o.DeliveryFee })
            .ToList();

        var rows = ToRows(query.OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.OrderID)
            .Skip((page - 1) * RecordsPageSize).Take(RecordsPageSize)).ToList();

        // What was sold in each order, with the size (1 pc, 2 pcs, Box...).
        var rowIds = rows.Select(x => x.OrderID).ToList();
        var lineRows = _db.OrderItems.AsNoTracking()
            .Where(i => rowIds.Contains(i.OrderID))
            .Select(i => new { i.OrderID, i.Quantity, i.VariantLabel, i.Product.Name, i.Product.Flavor })
            .ToList();
        foreach (var row in rows)
        {
            row.ItemsText = string.Join(", ", lineRows.Where(l => l.OrderID == row.OrderID).Select(l =>
                l.Quantity + " x " + l.Name + (string.IsNullOrEmpty(l.Flavor) ? "" : " " + l.Flavor) + (string.IsNullOrEmpty(l.VariantLabel) ? "" : " (" + l.VariantLabel + ")")));
        }

        return View(new RecordsVM
        {
            Range = key,
            RangeLabel = label,
            From = start,
            To = end.AddDays(-1),
            Source = source,
            Status = status,
            Q = q,
            Page = page,
            PageCount = pageCount,
            TotalRecords = total,
            FilteredCompleted = money.Count,
            FilteredSales = money.Sum(o => o.TotalAmount - o.DeliveryFee),
            FilteredDelivery = money.Sum(o => o.DeliveryFee),
            Overall = Summarize(AllTimeStart, AppClock.Today.AddDays(1), out _),
            Rows = rows
        });
    }
}
