using System.Globalization;
using System.Threading.RateLimiting;
using ChicksNDrip.Data;
using ChicksNDrip.Helpers;
using ChicksNDrip.Services;
using ChicksNDrip.Models;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Supabase.Extensions.DependencyInjection; // 1. DITO

// Dot decimal separator and ISO dates everywhere, regardless of the server's locale.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

// MVC. Every POST is anti-forgery protected; the POS and customer pages send the token in the X-CSRF-Token header.
builder.Services.AddControllersWithViews(options =>
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-Token");

// Database: PostgreSQL (Supabase, Render, ...) when DATABASE_URL is set, otherwise SQLite for local runs.
var (dbProvider, dbConnection) = DbSetup.Resolve(builder.Configuration);
if (dbProvider == DbSetup.Sqlite)
{
    var dataSource = new SqliteConnectionStringBuilder(dbConnection).DataSource;
    var folder = Path.GetDirectoryName(Path.GetFullPath(dataSource));
    if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
}
builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (dbProvider == DbSetup.Postgres) options.UseNpgsql(dbConnection);
    else options.UseSqlite(dbConnection);
});

// Services
builder.Services.AddHttpClient();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddSingleton<PushService>();
builder.Services.AddSingleton<UploadPaths>();
var supabase = SupabaseOptions.FromConfig(builder.Configuration);
builder.Services.AddSingleton(supabase);
if (supabase.IsConfigured) builder.Services.AddSingleton<IImageStore, SupabaseImageStore>();
else builder.Services.AddSingleton<IImageStore, LocalImageStore>();

// 2. DITO (bago ang builder.Build())
if (!string.IsNullOrWhiteSpace(builder.Configuration["Supabase:Url"]) &&
    !string.IsNullOrWhiteSpace(builder.Configuration["Supabase:Key"]))
{
    builder.Services.AddSupabase(
        builder.Configuration["Supabase:Url"]!,
        builder.Configuration["Supabase:Key"]!
    );
}

// Guests can place orders without logging in, so that endpoint is rate limited per IP address.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("place-order", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 8,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

// Cookie login with Admin / Cashier roles (customers are guests and never log in).
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/Index";
        options.Cookie.Name = "cnd.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization();

// Store data-protection keys in the database so sessions survive restarts and redeploys.
builder.Services.AddDataProtection()
    .SetApplicationName("ChicksNDrip")
    .PersistKeysToDbContext<AppDbContext>();

// The host's proxy terminates HTTPS and forwards plain HTTP to the container.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    DbInitializer.Initialize(db, app.Configuration, app.Logger, dbProvider);
    app.Services.GetRequiredService<PushService>().EnsureKeys(scope.ServiceProvider.GetRequiredService<SettingsService>());
    app.Services.GetRequiredService<IImageStore>().Initialize();
}

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/error");
}

var contentTypes = new FileExtensionContentTypeProvider();
contentTypes.Mappings[".webmanifest"] = "application/manifest+json";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypes });

// Images saved on local disk are served from /uploads, wherever UPLOAD_PATH points.
var uploads = app.Services.GetRequiredService<UploadPaths>();
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploads.Root),
    RequestPath = "/uploads"
});

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Text("ok"));
app.Map("/error", () => Results.Problem("Something went wrong. Please go back and try again.", statusCode: 500));

// 3. OPTIONAL TEST ENDPOINT (kung kailangan mo lang i-inject ang Supabase.Client)
// app.MapGet("/todos", async (Supabase.Client client) =>
// {
//     await client.InitializeAsync();
//     var response = await client.From<Todo>().Get();
//     return response.Models;
// });

app.MapControllerRoute(name: "default", pattern: "{controller=Account}/{action=Index}/{id?}");

app.Run();
