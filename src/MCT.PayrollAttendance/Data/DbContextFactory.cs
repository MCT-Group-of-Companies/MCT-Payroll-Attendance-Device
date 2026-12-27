using System.Net;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace MCT.PayrollAttendance.Data;

/// <summary>
/// Creates short-lived <see cref="PayrollDbContext"/> instances for WinForms operations.
/// Resolves credentials from environment variables or a local .env file (never stored in appsettings.json).
/// </summary>
public static class DbContextFactory
{
    private static readonly object OptionsLock = new();
    private static DbContextOptions<PayrollDbContext>? _cachedOptions;

    private static DbContextOptions<PayrollDbContext> GetOrBuildOptions()
    {
        if (_cachedOptions is not null)
        {
            return _cachedOptions;
        }

        lock (OptionsLock)
        {
            if (_cachedOptions is not null)
            {
                return _cachedOptions;
            }

            // Do not cache exceptions so fixing .env or environment variables can recover without restart.
            DbContextOptions<PayrollDbContext> built = BuildOptions();
            _cachedOptions = built;
            return built;
        }
    }

    internal static void ResetCache()
    {
        lock (OptionsLock)
        {
            _cachedOptions = null;
        }
    }

    private static DbContextOptions<PayrollDbContext> BuildOptions()
    {
        LoadDotEnvIfPresent();

        string connectionString = ResolveReachableHost(ResolveConnectionString());
        return new DbContextOptionsBuilder<PayrollDbContext>()
            .UseNpgsql(LimitPoolSize(connectionString))
            .Options;
    }

    // Screens load several things at once, and the database allows only a small number of connections
    // shared by every PC, so each app keeps to a few.
    private static string LimitPoolSize(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (!builder.ContainsKey("Maximum Pool Size"))
        {
            builder.MaxPoolSize = 5;
        }
        return builder.ConnectionString;
    }

    internal static string ResolveReachableHost(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        string? host = builder.Host;

        if (string.IsNullOrWhiteSpace(host)
            || host.Contains(',')
            || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || IPAddress.TryParse(host, out _)
            || builder.SslMode == SslMode.VerifyFull)
        {
            return connectionString;
        }

        IPAddress[] addresses;
        try
        {
            addresses = Dns.GetHostAddresses(host);
        }
        catch
        {
            return connectionString;
        }

        if (addresses.Length <= 1)
        {
            return connectionString;
        }

        int port = builder.Port > 0 ? builder.Port : 5432;
        IPAddress? reachable = Task.Run(() => FindFirstReachableIpAsync(addresses, port, timeoutMs: 2500))
            .GetAwaiter()
            .GetResult();

        if (reachable is null)
        {
            return connectionString;
        }

        builder.Host = reachable.ToString();
        return builder.ConnectionString;
    }

    private static async Task<IPAddress?> FindFirstReachableIpAsync(IPAddress[] addresses, int port, int timeoutMs)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        var tasks = addresses.Select(ip => ProbeIpAsync(ip, port, cts.Token)).ToList();

        while (tasks.Count > 0)
        {
            Task<IPAddress?> completed = await Task.WhenAny(tasks);
            tasks.Remove(completed);

            IPAddress? result = await completed;
            if (result is not null)
            {
                await cts.CancelAsync();
                return result;
            }
        }

        return null;
    }

    private static async Task<IPAddress?> ProbeIpAsync(IPAddress ip, int port, CancellationToken ct)
    {
        using var client = new TcpClient(ip.AddressFamily);
        try
        {
            await client.ConnectAsync(ip, port, ct);
            return client.Connected ? ip : null;
        }
        catch
        {
            return null;
        }
    }

    public static string ResolveConnectionString(string? baseConfigConnection = null)
    {
        string? fullEnvConn = Environment.GetEnvironmentVariable("PAYROLL_DB_CONNECTION");
        NpgsqlConnectionStringBuilder builder;
        bool hasExplicitSslMode;

        if (!string.IsNullOrWhiteSpace(fullEnvConn))
        {
            builder = new NpgsqlConnectionStringBuilder(fullEnvConn);
            hasExplicitSslMode = HasExplicitSslMode(fullEnvConn);
        }
        else
        {
            if (baseConfigConnection is null)
            {
                var config = new ConfigurationBuilder()
                    .SetBasePath(AppContext.BaseDirectory)
                    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
                    .Build();
                baseConfigConnection = config.GetConnectionString("PayrollDb")
                    ?? config.GetConnectionString("DefaultConnection");
            }

            builder = new NpgsqlConnectionStringBuilder(baseConfigConnection ?? string.Empty);
            hasExplicitSslMode = HasExplicitSslMode(baseConfigConnection);

            string? host = Environment.GetEnvironmentVariable("DB_HOST");
            string? port = Environment.GetEnvironmentVariable("DB_PORT");
            string? db = Environment.GetEnvironmentVariable("DB_NAME");
            string? user = Environment.GetEnvironmentVariable("DB_USER");
            string? pass = Environment.GetEnvironmentVariable("DB_PASSWORD");

            if (!string.IsNullOrWhiteSpace(host)) builder.Host = host;
            if (int.TryParse(port, out int parsedPort)) builder.Port = parsedPort;
            if (!string.IsNullOrWhiteSpace(db)) builder.Database = db;
            if (!string.IsNullOrWhiteSpace(user)) builder.Username = user;
            if (!string.IsNullOrWhiteSpace(pass)) builder.Password = pass;
        }

        if (string.IsNullOrWhiteSpace(builder.Host) || string.IsNullOrWhiteSpace(builder.Database))
        {
            throw new InvalidOperationException(
                "Database connection is not configured. Set DB_HOST, DB_NAME, DB_USER, DB_PASSWORD (or PAYROLL_DB_CONNECTION) in .env.");
        }

        ApplySslMode(builder, hasExplicitSslMode);

        return builder.ConnectionString;
    }

    private static bool HasExplicitSslMode(string? rawConnectionString)
    {
        if (string.IsNullOrWhiteSpace(rawConnectionString))
        {
            return false;
        }

        return rawConnectionString.Contains("sslmode", StringComparison.OrdinalIgnoreCase)
            || rawConnectionString.Contains("ssl mode", StringComparison.OrdinalIgnoreCase);
    }

    private static void ApplySslMode(NpgsqlConnectionStringBuilder builder, bool hasExplicitSslMode)
    {
        string? envSslMode = Environment.GetEnvironmentVariable("DB_SSL_MODE");
        if (!string.IsNullOrWhiteSpace(envSslMode))
        {
            string trimmed = envSslMode.Trim();
            if (int.TryParse(trimmed, out _)
                || !Enum.TryParse<SslMode>(trimmed, ignoreCase: true, out SslMode parsed)
                || !Enum.IsDefined(parsed))
            {
                throw new InvalidOperationException(
                    $"Unrecognized DB_SSL_MODE value '{trimmed}'. Allowed values: Disable, Allow, Prefer, Require, VerifyCA, VerifyFull.");
            }

            builder.SslMode = parsed;
            return;
        }

        if (!hasExplicitSslMode)
        {
            builder.SslMode = SslMode.Prefer;
        }
    }

    /// <summary>
    /// Searches from the executable directory and working directory upward for a .env file and loads unset variables.
    /// </summary>
    public static void LoadDotEnvIfPresent()
    {
        string? envPath = FindDotEnvFile(AppContext.BaseDirectory)
            ?? FindDotEnvFile(Directory.GetCurrentDirectory());

        if (envPath is null)
        {
            return;
        }

        foreach (string rawLine in File.ReadAllLines(envPath))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            int eqIndex = line.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            string key = line[..eqIndex].Trim();
            string value = line[(eqIndex + 1)..].Trim();

            if (value.Length >= 2 &&
                ((value.StartsWith('"') && value.EndsWith('"')) ||
                 (value.StartsWith('\'') && value.EndsWith('\''))))
            {
                value = value[1..^1];
            }

            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    private static string? FindDotEnvFile(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, ".env");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        return null;
    }

    /// <summary>
    /// Creates a new <see cref="PayrollDbContext"/> using the configured PostgreSQL connection string.
    /// </summary>
    public static PayrollDbContext Create() => new(GetOrBuildOptions());

    /// <summary>
    /// Creates a new <see cref="PayrollDbContext"/> with explicit options (useful for unit/integration tests).
    /// </summary>
    public static PayrollDbContext Create(DbContextOptions<PayrollDbContext> options) => new(options);

    /// <summary>
    /// Verifies that the configured PostgreSQL database is reachable.
    /// </summary>
    public static async Task<bool> CanConnectAsync(CancellationToken ct = default)
    {
        try
        {
            await using var db = Create();
            return await db.Database.CanConnectAsync(ct);
        }
        catch
        {
            return false;
        }
    }
}
