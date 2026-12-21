namespace ChicksNDrip.Helpers;

/// <summary>
/// Where uploaded product images live on disk. Defaults to wwwroot/uploads.
/// On Render, attach a persistent disk and set UPLOAD_PATH (for example /var/data/uploads) so images survive redeploys.
/// Files are always served from the public URL prefix /uploads.
/// </summary>
public class UploadPaths
{
    public const string UrlPrefix = "/uploads/products/";

    public string Root { get; }
    public string Products { get; }

    public UploadPaths(IConfiguration config, IWebHostEnvironment env)
    {
        var configured = config["Storage:UploadPath"];
        if (string.IsNullOrWhiteSpace(configured)) configured = Environment.GetEnvironmentVariable("UPLOAD_PATH");

        Root = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "uploads")
            : configured;
        Products = Path.Combine(Root, "products");
        Directory.CreateDirectory(Products);
    }
}
