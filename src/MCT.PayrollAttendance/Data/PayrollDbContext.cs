using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Data;

/// <summary>
/// Entity Framework Core DbContext mapped 1:1 to docs/payroll_schema_v3.sql (PostgreSQL).
/// </summary>
public sealed class PayrollDbContext : DbContext
{
    public PayrollDbContext(DbContextOptions<PayrollDbContext> options) : base(options)
    {
    }

    public DbSet<RoleEntity> Roles => Set<RoleEntity>();
    public DbSet<PermissionEntity> Permissions => Set<PermissionEntity>();
    public DbSet<RolePermissionEntity> RolePermissions => Set<RolePermissionEntity>();
    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<CompanyEntity> Companies => Set<CompanyEntity>();
    public DbSet<UserCompanyEntity> UserCompanies => Set<UserCompanyEntity>();
    public DbSet<EmployeeEntity> Employees => Set<EmployeeEntity>();
    public DbSet<EmployeeSalaryEntity> EmployeeSalaries => Set<EmployeeSalaryEntity>();
    public DbSet<PayrollPeriodEntity> PayrollPeriods => Set<PayrollPeriodEntity>();
    public DbSet<PayrollItemTypeEntity> PayrollItemTypes => Set<PayrollItemTypeEntity>();
    public DbSet<ContributionRateEntity> ContributionRates => Set<ContributionRateEntity>();
    public DbSet<TaxBracketEntity> TaxBrackets => Set<TaxBracketEntity>();
    public DbSet<PayrollSettingEntity> PayrollSettings => Set<PayrollSettingEntity>();
    public DbSet<EmployeeAllowanceEntity> EmployeeAllowances => Set<EmployeeAllowanceEntity>();
    public DbSet<EmployeeDeductionEntity> EmployeeDeductions => Set<EmployeeDeductionEntity>();
    public DbSet<DeductionScheduleEntity> DeductionSchedules => Set<DeductionScheduleEntity>();
    public DbSet<AttendanceFileEntity> AttendanceFiles => Set<AttendanceFileEntity>();
    public DbSet<AttendanceImportEntity> AttendanceImports => Set<AttendanceImportEntity>();
    public DbSet<AttendanceEntity> AttendanceRecords => Set<AttendanceEntity>();
    public DbSet<PayrollEntity> Payrolls => Set<PayrollEntity>();
    public DbSet<PayrollDetailEntity> PayrollDetails => Set<PayrollDetailEntity>();
    public DbSet<PayrollAdjustmentEntity> PayrollAdjustments => Set<PayrollAdjustmentEntity>();
    public DbSet<PayrollItemEntity> PayrollItems => Set<PayrollItemEntity>();
    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Enforce RESTRICT by default across all relationships, matching payroll_schema_v3.sql.
        foreach (var fk in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
        {
            fk.DeleteBehavior = DeleteBehavior.Restrict;
        }

        // Composite keys
        modelBuilder.Entity<RolePermissionEntity>()
            .HasKey(rp => new { rp.RoleId, rp.PermissionId });

        modelBuilder.Entity<RolePermissionEntity>()
            .HasOne(rp => rp.Role)
            .WithMany(r => r.RolePermissions)
            .HasForeignKey(rp => rp.RoleId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<UserCompanyEntity>()
            .HasKey(uc => new { uc.UserId, uc.CompanyId });

        modelBuilder.Entity<UserCompanyEntity>()
            .HasOne(uc => uc.User)
            .WithMany(u => u.UserCompanies)
            .HasForeignKey(uc => uc.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Unique constraints & indexes
        modelBuilder.Entity<RoleEntity>().HasIndex(r => r.RoleName).IsUnique();
        modelBuilder.Entity<PermissionEntity>().HasIndex(p => p.PermissionCode).IsUnique();
        modelBuilder.Entity<UserEntity>().HasIndex(u => u.Username).IsUnique();
        modelBuilder.Entity<CompanyEntity>().HasIndex(c => c.CompanyName).IsUnique();

        modelBuilder.Entity<EmployeeEntity>().HasIndex(e => e.EmployeeCode).IsUnique();
        modelBuilder.Entity<EmployeeEntity>().HasIndex(e => new { e.CompanyId, e.Status });

        modelBuilder.Entity<EmployeeSalaryEntity>()
            .HasIndex(s => s.EmployeeId)
            .IsUnique();

        modelBuilder.Entity<EmployeeEntity>()
            .HasOne(e => e.Salary)
            .WithOne(s => s.Employee)
            .HasForeignKey<EmployeeSalaryEntity>(s => s.EmployeeId);

        modelBuilder.Entity<PayrollPeriodEntity>()
            .HasIndex(p => new { p.PeriodYear, p.PeriodMonth, p.Cutoff })
            .IsUnique();

        modelBuilder.Entity<PayrollItemTypeEntity>()
            .HasIndex(t => t.ItemCode)
            .IsUnique();

        modelBuilder.Entity<PayrollSettingEntity>()
            .HasIndex(s => new { s.SettingKey, s.EffectiveFrom })
            .IsUnique();

        modelBuilder.Entity<DeductionScheduleEntity>()
            .HasIndex(s => new { s.DeductionId, s.PayrollPeriodId })
            .IsUnique();

        modelBuilder.Entity<AttendanceImportEntity>()
            .HasOne(i => i.AttendanceFile)
            .WithMany(f => f.Imports)
            .HasForeignKey(i => i.AttendanceFileId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AttendanceEntity>()
            .HasIndex(a => new { a.EmployeeId, a.AttendanceDate })
            .IsUnique();

        modelBuilder.Entity<AttendanceEntity>()
            .HasOne(a => a.Import)
            .WithMany()
            .HasForeignKey(a => a.ImportId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PayrollEntity>()
            .HasIndex(p => new { p.CompanyId, p.PayrollPeriodId })
            .IsUnique();

        modelBuilder.Entity<PayrollEntity>()
            .HasOne(p => p.CreatedByUser)
            .WithMany()
            .HasForeignKey(p => p.CreatedBy);

        modelBuilder.Entity<PayrollEntity>()
            .HasOne(p => p.ApprovedByUser)
            .WithMany()
            .HasForeignKey(p => p.ApprovedBy);

        modelBuilder.Entity<PayrollEntity>()
            .HasOne(p => p.DistributedByUser)
            .WithMany()
            .HasForeignKey(p => p.DistributedBy);

        modelBuilder.Entity<PayrollDetailEntity>()
            .HasIndex(d => new { d.PayrollId, d.EmployeeId })
            .IsUnique();

        modelBuilder.Entity<EmployeeDeductionEntity>()
            .HasOne(d => d.ReferencePeriod)
            .WithMany()
            .HasForeignKey(d => d.ReferencePeriodId);

        modelBuilder.Entity<EmployeeDeductionEntity>()
            .HasOne(d => d.FirstDeductionPeriod)
            .WithMany()
            .HasForeignKey(d => d.FirstDeductionPeriodId);

        modelBuilder.Entity<EmployeeDeductionEntity>()
            .HasOne(d => d.CreatedByUser)
            .WithMany()
            .HasForeignKey(d => d.CreatedBy);
    }
}
