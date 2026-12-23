using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MCT.PayrollAttendance.Data;

/// <summary>
/// Design-time factory used by EF Core CLI tools (<c>dotnet ef migrations ...</c>, <c>dotnet ef database update</c>).
/// Uses configured connection settings when available, falling back to a local PostgreSQL connection string
/// so migrations can be scaffolded without requiring a live database connection.
/// </summary>
public sealed class PayrollDbContextFactory : IDesignTimeDbContextFactory<PayrollDbContext>
{
    private const string DesignTimeFallbackConnection =
        "Host=localhost;Port=5432;Database=mct_payroll;Username=postgres;Password=postgres";

    public PayrollDbContext CreateDbContext(string[] args)
    {
        DbContextFactory.LoadDotEnvIfPresent();

        string connectionString;
        try
        {
            connectionString = DbContextFactory.ResolveConnectionString();
        }
        catch (InvalidOperationException)
        {
            connectionString = DesignTimeFallbackConnection;
        }

        var options = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(PayrollDbContext).Assembly.FullName))
            .Options;

        return new PayrollDbContext(options);
    }
}
