using System.Net;
using System.Text.Json;
using ChicksNDrip.Data;
using ChicksNDrip.Models;
using WebPush;

namespace ChicksNDrip.Services;

/// <summary>
/// Web Push alerts (works on Android, desktop, and iPhone/iPad when the site is added to the Home Screen).
/// Keys are generated once and kept in the database, or supplied with VAPID_PUBLIC_KEY / VAPID_PRIVATE_KEY.
/// A failed push never blocks an order.
/// </summary>
public class PushService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PushService> _log;

    public PushService(IServiceScopeFactory scopes, ILogger<PushService> log)
    {
        _scopes = scopes;
        _log = log;
    }

    private static string Env(string name) => Environment.GetEnvironmentVariable(name);

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    public void EnsureKeys(SettingsService settings)
    {
        if (!string.IsNullOrWhiteSpace(Env("VAPID_PUBLIC_KEY")) && !string.IsNullOrWhiteSpace(Env("VAPID_PRIVATE_KEY"))) return;
        if (!string.IsNullOrEmpty(settings.Get(Const.KeyVapidPublic)) && !string.IsNullOrEmpty(settings.Get(Const.KeyVapidPrivate))) return;

        var keys = VapidHelper.GenerateVapidKeys();
        settings.Set(Const.KeyVapidPublic, keys.PublicKey);
        settings.Set(Const.KeyVapidPrivate, keys.PrivateKey);
    }

    public string PublicKey(SettingsService settings)
    {
        return FirstNonEmpty(Env("VAPID_PUBLIC_KEY"), settings.Get(Const.KeyVapidPublic));
    }

    private static string Subject() => FirstNonEmpty(Env("VAPID_SUBJECT"), "mailto:admin@chicksndrip.app");

    // Fire and forget: used when a customer places an order.
    public void NotifyAll(string title, string body, string url)
    {
        _ = Task.Run(async () =>
        {
            try { await SendAsync(title, body, url); }
            catch (Exception ex) { _log.LogWarning(ex, "Push notification failed."); }
        });
    }

    public async Task<(int Sent, int Failed)> SendAsync(string title, string body, string url)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = scope.ServiceProvider.GetRequiredService<SettingsService>();

        var publicKey = FirstNonEmpty(Env("VAPID_PUBLIC_KEY"), settings.Get(Const.KeyVapidPublic));
        var privateKey = FirstNonEmpty(Env("VAPID_PRIVATE_KEY"), settings.Get(Const.KeyVapidPrivate));
        if (string.IsNullOrEmpty(publicKey) || string.IsNullOrEmpty(privateKey)) return (0, 0);

        var vapid = new VapidDetails(Subject(), publicKey, privateKey);
        var client = new WebPushClient();
        var payload = JsonSerializer.Serialize(new { title, body, url, tag = "online-order" });

        int sent = 0, failed = 0;
        foreach (var device in db.DeviceSubscriptions.ToList())
        {
            try
            {
                await client.SendNotificationAsync(new PushSubscription(device.Endpoint, device.P256dh, device.Auth), payload, vapid);
                sent++;
            }
            catch (WebPushException ex)
            {
                failed++;
                // 404 / 410 mean the device unsubscribed or the browser data was cleared.
                if (ex.StatusCode == HttpStatusCode.Gone || ex.StatusCode == HttpStatusCode.NotFound)
                    db.DeviceSubscriptions.Remove(device);
                _log.LogWarning("Push to a device failed: {Status}", (int)ex.StatusCode);
            }
            catch (Exception ex)
            {
                failed++;
                _log.LogWarning(ex, "Push to a device failed.");
            }
        }
        db.SaveChanges();
        return (sent, failed);
    }
}
