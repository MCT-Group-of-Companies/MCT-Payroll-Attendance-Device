using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MCT.PayrollAttendance.Data;

/// <summary>
/// Design-time factory used by EF Core CLI tools (<c>dotnet ef migrations ...</c>, <c>dotnet ef database update</c>).
/// Resolves the Supabase PostgreSQL connection string from <c>.env</c>, environment variables, or <c>appsettings.json</c>.
/// </summary>
public sealed class PayrollDbContextFactory : IDesignTimeDbContextFactory<PayrollDbContext>
{
    public PayrollDbContext CreateDbContext(string[] args)
    {
        DbContextFactory.LoadDotEnvIfPresent();

        string connectionString = DbContextFactory.ResolveReachableHost(
            DbContextFactory.ResolveConnectionString());

        var options = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(PayrollDbContext).Assembly.FullName))
            .Options;

        return new PayrollDbContext(options);
    }
}
