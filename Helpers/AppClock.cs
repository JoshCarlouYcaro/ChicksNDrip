namespace ChicksNDrip.Helpers;

/// <summary>
/// Business time. Render containers run in UTC, but "today" for the shop must follow Philippine time,
/// so every timestamp is created here. Override with the APP_TIMEZONE environment variable.
/// </summary>
public static class AppClock
{
    private static readonly TimeZoneInfo Zone = Resolve();

    private static TimeZoneInfo Resolve()
    {
        var configured = Environment.GetEnvironmentVariable("APP_TIMEZONE");
        foreach (var id in new[] { configured, "Asia/Manila", "Singapore Standard Time" })
        {
            if (string.IsNullOrWhiteSpace(id)) continue;
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception) { /* try the next candidate */ }
        }
        return TimeZoneInfo.Local;
    }

    public static DateTime Now =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone), DateTimeKind.Unspecified);

    public static DateTime Today => Now.Date;
}
