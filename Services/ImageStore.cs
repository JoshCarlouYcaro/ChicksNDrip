using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ChicksNDrip.Helpers;

namespace ChicksNDrip.Services;

/// <summary>Where product images are saved. Product.ImagePath stores whatever Save returns.</summary>
public interface IImageStore
{
    void Initialize();
    string Save(IFormFile file, string extension);
    void Delete(string path);
    string Describe();
}

/// <summary>Files on the server's disk (wwwroot/uploads or UPLOAD_PATH). Not durable on free hosting.</summary>
public class LocalImageStore : IImageStore
{
    private readonly UploadPaths _paths;

    public LocalImageStore(UploadPaths paths)
    {
        _paths = paths;
    }

    public void Initialize() { }

    public string Describe() => "Local disk";

    public string Save(IFormFile file, string extension)
    {
        var name = Guid.NewGuid().ToString("N") + extension;
        using (var stream = File.Create(Path.Combine(_paths.Products, name)))
        {
            file.CopyTo(stream);
        }
        return UploadPaths.UrlPrefix + name;
    }

    public void Delete(string path)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith(UploadPaths.UrlPrefix)) return;
        var full = Path.Combine(_paths.Products, Path.GetFileName(path));
        if (File.Exists(full)) File.Delete(full);
    }
}

public class SupabaseOptions
{
    public string Url { get; init; }
    public string ServiceKey { get; init; }
    public string Bucket { get; init; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Url) && !string.IsNullOrWhiteSpace(ServiceKey);

    // secret / service_role bypass Storage's row level security. publishable / anon do not, so uploads are refused.
    public string KeyKind
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ServiceKey)) return "missing";
            if (ServiceKey.StartsWith("sb_secret_", StringComparison.Ordinal)) return "secret";
            if (ServiceKey.StartsWith("sb_publishable_", StringComparison.Ordinal)) return "publishable";

            var parts = ServiceKey.Split('.');
            if (parts.Length == 3)
            {
                try
                {
                    var payload = parts[1].Replace('-', '+').Replace('_', '/');
                    payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
                    using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                    if (doc.RootElement.TryGetProperty("role", out var role))
                    {
                        var name = role.GetString();
                        if (name == "service_role") return "service_role";
                        if (name == "anon") return "anon";
                    }
                }
                catch (Exception) { /* not a readable JWT */ }
                return "jwt";
            }
            return "unknown";
        }
    }

    public bool IsWrongKey => KeyKind == "publishable" || KeyKind == "anon";

    public static SupabaseOptions FromConfig(IConfiguration config)
    {
        string Pick(string configKey, string envName)
        {
            var value = config[configKey];
            if (string.IsNullOrWhiteSpace(value)) value = Environment.GetEnvironmentVariable(envName);
            return value?.Trim();
        }

        var bucket = Pick("Supabase:Bucket", "SUPABASE_BUCKET");
        return new SupabaseOptions
        {
            Url = Pick("Supabase:Url", "SUPABASE_URL")?.TrimEnd('/'),
            ServiceKey = Pick("Supabase:ServiceKey", "SUPABASE_SERVICE_KEY"),
            Bucket = string.IsNullOrWhiteSpace(bucket) ? "product-images" : bucket
        };
    }
}

/// <summary>
/// Supabase Storage through its REST API. Images live in a public bucket, so they survive redeploys and
/// restarts on any host. Uses the project's secret / service_role key, which must stay on the server.
/// </summary>
public class SupabaseImageStore : IImageStore
{
    private readonly HttpClient _http;
    private readonly SupabaseOptions _options;
    private readonly ILogger<SupabaseImageStore> _log;

    public SupabaseImageStore(IHttpClientFactory factory, SupabaseOptions options, ILogger<SupabaseImageStore> log)
    {
        _http = factory.CreateClient();
        _http.Timeout = TimeSpan.FromSeconds(30);
        _options = options;
        _log = log;
    }

    // Legacy service_role keys are JWTs and go in both headers. New sb_secret_ keys are not JWTs: apikey only.
    private const string KeyHelp =
        "SUPABASE_SERVICE_KEY must be the secret key (starts with sb_secret_) or the legacy service_role key, "
        + "from Supabase > Project Settings > API Keys. The publishable and anon keys are refused by Storage.";

    private string WrongKeyMessage() =>
        "The key in SUPABASE_SERVICE_KEY is the " + _options.KeyKind + " key, which Storage refuses for uploads. " + KeyHelp;

    public string Describe() =>
        _options.IsWrongKey ? "Supabase Storage - WRONG KEY (" + _options.KeyKind + ")" : "Supabase Storage";

    private void Authorize(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("apikey", _options.ServiceKey);
        if (_options.ServiceKey.StartsWith("eyJ", StringComparison.Ordinal))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ServiceKey);
    }

    public void Initialize()
    {
        if (_options.IsWrongKey) _log.LogError("{Message}", WrongKeyMessage());
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _options.Url + "/storage/v1/bucket");
            Authorize(request);
            request.Content = new StringContent(
                JsonSerializer.Serialize(new { id = _options.Bucket, name = _options.Bucket, @public = true }),
                Encoding.UTF8, "application/json");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var response = _http.Send(request, timeout.Token);
            // 200 = created. A 4xx usually means the bucket already exists, which is fine.
            _log.LogInformation("Supabase Storage bucket '{Bucket}' check returned {Status}.", _options.Bucket, (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not reach Supabase Storage at startup. Image uploads will fail until it is reachable.");
        }
    }

    public string Save(IFormFile file, string extension)
    {
        if (_options.IsWrongKey) throw new InvalidOperationException(WrongKeyMessage());

        var name = Guid.NewGuid().ToString("N") + extension;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_options.Url}/storage/v1/object/{_options.Bucket}/{name}");
        Authorize(request);
        using var stream = file.OpenReadStream();
        var content = new StreamContent(stream);
        content.Headers.ContentType = new MediaTypeHeaderValue(ContentTypeFor(extension));
        request.Content = content;

        using var response = _http.Send(request);
        if (!response.IsSuccessStatusCode)
        {
            string body = "";
            try { using var reader = new StreamReader(response.Content.ReadAsStream()); body = reader.ReadToEnd(); } catch (Exception) { }
            _log.LogError("Supabase Storage upload failed: {Status} {Body}", (int)response.StatusCode, body);

            bool permission = body.Contains("row-level security", StringComparison.OrdinalIgnoreCase)
                || body.Contains("Unauthorized", StringComparison.OrdinalIgnoreCase)
                || (int)response.StatusCode == 401 || (int)response.StatusCode == 403;
            if (permission) throw new InvalidOperationException("Supabase refused the upload (permission). " + KeyHelp);
            if ((int)response.StatusCode == 404) throw new InvalidOperationException("Supabase could not find the storage bucket '" + _options.Bucket + "'. Check SUPABASE_URL and SUPABASE_BUCKET.");
            throw new InvalidOperationException("Supabase Storage rejected the upload (HTTP " + (int)response.StatusCode + ").");
        }
        return $"{_options.Url}/storage/v1/object/public/{_options.Bucket}/{name}";
    }

    public void Delete(string path)
    {
        var prefix = $"{_options.Url}/storage/v1/object/public/{_options.Bucket}/";
        if (string.IsNullOrEmpty(path) || !path.StartsWith(prefix, StringComparison.Ordinal)) return;
        var name = path.Substring(prefix.Length);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{_options.Url}/storage/v1/object/{_options.Bucket}");
            Authorize(request);
            request.Content = new StringContent(JsonSerializer.Serialize(new { prefixes = new[] { name } }), Encoding.UTF8, "application/json");
            using var response = _http.Send(request);
            if (!response.IsSuccessStatusCode) _log.LogWarning("Supabase Storage delete returned {Status} for {Name}.", (int)response.StatusCode, name);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not delete {Name} from Supabase Storage.", name);
        }
    }

    private static string ContentTypeFor(string extension) => extension switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };
}
