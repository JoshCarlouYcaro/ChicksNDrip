using System.Globalization;
using ChicksNDrip.Data;
using ChicksNDrip.Models;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Services;

/// <summary>Small key/value store in the database (online ordering switch, delivery fee, GCash details, push keys).</summary>
public class SettingsService
{
    private readonly AppDbContext _db;

    public SettingsService(AppDbContext db)
    {
        _db = db;
    }

    public string Get(string key, string fallback = null)
    {
        var value = _db.AppSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefault();
        return string.IsNullOrEmpty(value) ? fallback : value;
    }

    public void Set(string key, string value)
    {
        var row = _db.AppSettings.Find(key);
        if (row == null) _db.AppSettings.Add(new AppSetting { Key = key, Value = value });
        else row.Value = value;
        _db.SaveChanges();
    }

    public bool OnlineEnabled => Get(Const.KeyOnlineEnabled, "true") != "false";

    public decimal DeliveryFee
    {
        get
        {
            return decimal.TryParse(Get(Const.KeyDeliveryFee, "0"), NumberStyles.Number, CultureInfo.InvariantCulture, out var fee) && fee >= 0
                ? fee
                : 0m;
        }
    }

    public string GCashNumber => Get(Const.KeyGCashNumber, "");
    public string GCashName => Get(Const.KeyGCashName, "");
}
