using System.Web;
using Npgsql;

namespace ChicksNDrip.Data;

public static class DbSetup
{
    public const string Postgres = "Postgres";
    public const string Sqlite = "Sqlite";

    /// <summary>
    /// Picks the database. A DATABASE_URL environment variable (Supabase, Render, Neon...) always means PostgreSQL.
    /// Otherwise Database:Provider decides (default Sqlite, which needs no setup for local runs).
    /// </summary>
    public static (string Provider, string ConnectionString) Resolve(IConfiguration config)
    {
        var url = Environment.GetEnvironmentVariable("DATABASE_URL");
        if (!string.IsNullOrWhiteSpace(url)) return (Postgres, FromDatabaseUrl(url.Trim()));

        var provider = config["Database:Provider"] ?? Sqlite;
        if (provider.Equals(Postgres, StringComparison.OrdinalIgnoreCase))
        {
            var cs = config.GetConnectionString("Postgres");
            if (string.IsNullOrWhiteSpace(cs))
                throw new InvalidOperationException("Database:Provider is Postgres but no ConnectionStrings:Postgres or DATABASE_URL was supplied.");
            return (Postgres, FromDatabaseUrl(cs.Trim()));
        }

        var sqlite = config.GetConnectionString("Sqlite");
        if (string.IsNullOrWhiteSpace(sqlite)) sqlite = "Data Source=App_Data/chicksndrip.db";
        return (Sqlite, sqlite);
    }

    // Converts postgresql://user:password@host:port/dbname?... into an Npgsql connection string.
    // Special characters in the password must be URL-encoded (for example @ becomes %40).
    private static string FromDatabaseUrl(string value)
    {
        if (!value.Contains("://")) return value; // already an Npgsql connection string

        var uri = new Uri(value);
        var userInfo = uri.UserInfo.Split(':', 2);
        var query = HttpUtility.ParseQueryString(uri.Query);
        var port = uri.Port > 0 ? uri.Port : 5432;
        var database = uri.AbsolutePath.Trim('/');
        var isSupabase = uri.Host.Contains("supabase", StringComparison.OrdinalIgnoreCase);
        var requireSsl = isSupabase || string.Equals(query["sslmode"], "require", StringComparison.OrdinalIgnoreCase);

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = port,
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "",
            Database = string.IsNullOrEmpty(database) ? "postgres" : database,
            SslMode = requireSsl ? SslMode.Require : SslMode.Prefer,
            TrustServerCertificate = true,
            MaxPoolSize = 10 // poolers have a small connection budget
        };

        // Supabase transaction pooler (port 6543 / pgbouncer=true) does not allow session resets.
        if (port == 6543 || string.Equals(query["pgbouncer"], "true", StringComparison.OrdinalIgnoreCase))
            builder.NoResetOnClose = true;

        return builder.ConnectionString;
    }
}
