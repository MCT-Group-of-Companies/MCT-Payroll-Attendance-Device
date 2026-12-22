using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Tests;

public class DbContextModelTests
{
    [Fact]
    public void PayrollDbContext_BuildsAllSchemaEntitiesWithoutErrors()
    {
        var options = new DbContextOptionsBuilder<PayrollDbContext>()
            .UseNpgsql("Host=localhost;Database=mct_payroll;Username=postgres;Password=test")
            .Options;

        using var db = DbContextFactory.Create(options);
        var entityTypes = db.Model.GetEntityTypes().ToList();

        Assert.Equal(21, entityTypes.Count);
        Assert.Contains(entityTypes, e => e.GetTableName() == "users");
        Assert.Contains(entityTypes, e => e.GetTableName() == "employees");
        Assert.Contains(entityTypes, e => e.GetTableName() == "attendance");
        Assert.Contains(entityTypes, e => e.GetTableName() == "payrolls");
        Assert.Contains(entityTypes, e => e.GetTableName() == "audit_logs");

        var usersEntity = entityTypes.Single(e => e.GetTableName() == "users");
        Assert.Contains(usersEntity.GetProperties(), p => p.GetColumnName() == "is_admin");
    }

    [Fact]
    public void AuthRepository_HashPassword_ProducesPbkdf2Format()
    {
        string hash = AuthRepository.HashPassword("Secret123!");
        Assert.StartsWith("pbkdf2$100000$", hash, StringComparison.Ordinal);
        Assert.Equal(4, hash.Split('$').Length);
    }

    [Fact]
    public void DbContextFactory_ResolveConnectionString_AppliesEnvironmentVariables()
    {
        string? prevPass = Environment.GetEnvironmentVariable("DB_PASSWORD");
        try
        {
            Environment.SetEnvironmentVariable("DB_PASSWORD", "test_secret_123");
            string conn = DbContextFactory.ResolveConnectionString("Host=localhost;Port=5432;Database=mct_payroll;Username=postgres");
            Assert.Contains("Password=test_secret_123", conn, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DB_PASSWORD", prevPass);
        }
    }
}
