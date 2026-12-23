using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;

namespace MCT.PayrollAttendance.Data;

/// <summary>
/// Entity Framework Core DbContext for the MCT Payroll &amp; Attendance PostgreSQL schema.
/// Schema changes are managed via EF Core Migrations in <c>Data/Migrations</c>.
/// </summary>
public sealed class PayrollDbContext : DbContext
{
    public PayrollDbContext(DbContextOptions<PayrollDbContext> options) : base(options)
    {
    }

    public DbSet<CompanyEntity> Companies => Set<CompanyEntity>();
    public DbSet<EmployeeCompanyEntity> EmployeeCompanies => Set<EmployeeCompanyEntity>();
    public DbSet<EmployeeEntity> Employees => Set<EmployeeEntity>();
    public DbSet<AuthSessionEntity> AuthSessions => Set<AuthSessionEntity>();
    public DbSet<EmployeeSalaryEntity> EmployeeSalaries => Set<EmployeeSalaryEntity>();
    public DbSet<EmployeeBenefitsEntity> EmployeeBenefits => Set<EmployeeBenefitsEntity>();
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

        // Companies & employees
        modelBuilder.Entity<CompanyEntity>()
            .HasIndex(c => c.CompanyName)
            .IsUnique();

        modelBuilder.Entity<EmployeeEntity>(entity =>
        {
            entity.ToTable("employees", t =>
            {
                t.HasCheckConstraint(
                    "ck_employees_role_credentials",
                    "(role = 'EMPLOYEE' AND auth_user_id IS NULL) OR (role IN ('ADMIN','SUPERVISOR') AND employee_email IS NOT NULL AND btrim(employee_email) <> '')");
                t.HasCheckConstraint(
                    "ck_employees_failed_login_attempts",
                    "failed_login_attempts >= 0");
                if (Database.IsNpgsql())
                {
                    t.HasCheckConstraint(
                        "ck_employees_shift",
                        "shift IN ('MORNING','NIGHT')");
                    t.HasCheckConstraint(
                        "ck_employees_working_days",
                        "working_days ~ '^[01]{7}$' AND position('1' in working_days) > 0");
                }
            });

            entity.HasIndex(e => e.EmployeeCode).IsUnique();
            entity.HasIndex(e => new { e.CompanyId, e.Status })
                .HasDatabaseName("ix_employees_company_status");

            entity.HasIndex(e => e.AuthUserId)
                .HasDatabaseName("ux_employees_auth_user_id")
                .IsUnique()
                .HasFilter("auth_user_id IS NOT NULL");

            entity.HasOne(e => e.Company)
                .WithMany(c => c.Employees)
                .HasForeignKey(e => e.CompanyId);

            entity.HasOne(e => e.Salary)
                .WithOne(s => s.Employee)
                .HasForeignKey<EmployeeSalaryEntity>(s => s.EmployeeId);

            entity.HasOne(e => e.Benefits)
                .WithOne(b => b.Employee)
                .HasForeignKey<EmployeeBenefitsEntity>(b => b.EmployeeId);

            if (Database.IsNpgsql())
            {
                entity.Property(e => e.DateHired)
                    .HasDefaultValueSql("CURRENT_DATE");
            }

            entity.Property(e => e.Shift)
                .HasDefaultValue("MORNING");

            entity.Property(e => e.WorkingDays)
                .HasDefaultValue("0111110")
                .IsFixedLength();

            entity.Property(e => e.MustChangePassword)
                .HasDefaultValue(false);
        });

        modelBuilder.Entity<AuthSessionEntity>(entity =>
        {
            entity.HasIndex(s => s.TokenHash)
                .HasDatabaseName("ux_auth_sessions_token_hash")
                .IsUnique();

            entity.HasIndex(s => new { s.EmployeeId, s.RevokedAt, s.ExpiresAt })
                .HasDatabaseName("ix_auth_sessions_employee_active");

            entity.HasOne(s => s.Employee)
                .WithMany(e => e.AuthSessions)
                .HasForeignKey(s => s.EmployeeId);
        });

        modelBuilder.Entity<EmployeeCompanyEntity>(entity =>
        {
            entity.HasKey(ec => new { ec.EmployeeId, ec.CompanyId });

            entity.HasOne(ec => ec.Employee)
                .WithMany(e => e.EmployeeCompanies)
                .HasForeignKey(ec => ec.EmployeeId);

            entity.HasOne(ec => ec.Company)
                .WithMany(c => c.EmployeeCompanies)
                .HasForeignKey(ec => ec.CompanyId);
        });

        modelBuilder.Entity<EmployeeSalaryEntity>()
            .HasIndex(s => s.EmployeeId)
            .IsUnique();

        modelBuilder.Entity<EmployeeBenefitsEntity>(entity =>
        {
            entity.ToTable("employee_benefits", t =>
            {
                t.HasCheckConstraint("ck_employee_benefits_sss_amount", "sss_amount >= 0");
                t.HasCheckConstraint("ck_employee_benefits_philhealth_amount", "philhealth_amount >= 0");
                t.HasCheckConstraint("ck_employee_benefits_pagibig_amount", "pagibig_amount >= 0");
                t.HasCheckConstraint("ck_employee_benefits_cash_bond_amount", "cash_bond_amount >= 0");
                t.HasCheckConstraint("ck_employee_benefits_others_amount", "others_amount >= 0");
            });

            entity.HasIndex(b => b.EmployeeId).IsUnique();
            entity.Property(b => b.HasSss).HasDefaultValue(false);
            entity.Property(b => b.SssAmount).HasDefaultValue(0m);
            entity.Property(b => b.HasPhilHealth).HasDefaultValue(false);
            entity.Property(b => b.PhilHealthAmount).HasDefaultValue(0m);
            entity.Property(b => b.HasPagIbig).HasDefaultValue(false);
            entity.Property(b => b.PagIbigAmount).HasDefaultValue(0m);
            entity.Property(b => b.HasCashBond).HasDefaultValue(false);
            entity.Property(b => b.CashBondAmount).HasDefaultValue(0m);
            entity.Property(b => b.HasOthers).HasDefaultValue(false);
            entity.Property(b => b.OthersAmount).HasDefaultValue(0m);
        });

        // Payroll lookups & configuration
        modelBuilder.Entity<PayrollPeriodEntity>()
            .HasIndex(p => new { p.PeriodYear, p.PeriodMonth, p.Cutoff })
            .IsUnique();

        modelBuilder.Entity<PayrollItemTypeEntity>()
            .HasIndex(t => t.ItemCode)
            .IsUnique();

        modelBuilder.Entity<PayrollSettingEntity>()
            .HasIndex(s => new { s.SettingKey, s.EffectiveFrom })
            .IsUnique();

        // Employee allowances & deductions
        modelBuilder.Entity<EmployeeAllowanceEntity>()
            .HasOne(a => a.Employee)
            .WithMany(e => e.Allowances)
            .HasForeignKey(a => a.EmployeeId);

        modelBuilder.Entity<EmployeeDeductionEntity>(entity =>
        {
            entity.HasOne(d => d.Employee)
                .WithMany(e => e.Deductions)
                .HasForeignKey(d => d.EmployeeId);

            entity.HasOne(d => d.ReferencePeriod)
                .WithMany()
                .HasForeignKey(d => d.ReferencePeriodId);

            entity.HasOne(d => d.FirstDeductionPeriod)
                .WithMany()
                .HasForeignKey(d => d.FirstDeductionPeriodId);

            entity.HasOne(d => d.CreatedByEmployee)
                .WithMany()
                .HasForeignKey(d => d.CreatedBy);
        });

        modelBuilder.Entity<DeductionScheduleEntity>()
            .HasIndex(s => new { s.DeductionId, s.PayrollPeriodId })
            .IsUnique();

        // Attendance
        modelBuilder.Entity<AttendanceFileEntity>()
            .HasOne(f => f.UploadedByEmployee)
            .WithMany()
            .HasForeignKey(f => f.UploadedBy);

        modelBuilder.Entity<AttendanceImportEntity>(entity =>
        {
            entity.HasOne(i => i.AttendanceFile)
                .WithMany(f => f.Imports)
                .HasForeignKey(i => i.AttendanceFileId);

            entity.HasOne(i => i.MatchedEmployee)
                .WithMany()
                .HasForeignKey(i => i.MatchedEmployeeId);
        });

        modelBuilder.Entity<AttendanceEntity>(entity =>
        {
            entity.HasIndex(a => new { a.EmployeeId, a.AttendanceDate })
                .IsUnique();

            entity.HasOne(a => a.Employee)
                .WithMany(e => e.AttendanceRecords)
                .HasForeignKey(a => a.EmployeeId);

            entity.HasOne(a => a.Import)
                .WithMany()
                .HasForeignKey(a => a.ImportId);

            entity.HasOne(a => a.RecordedByEmployee)
                .WithMany()
                .HasForeignKey(a => a.RecordedBy);
        });

        // Payroll
        modelBuilder.Entity<PayrollEntity>(entity =>
        {
            entity.HasIndex(p => new { p.CompanyId, p.PayrollPeriodId })
                .IsUnique();

            entity.HasOne(p => p.CreatedByEmployee)
                .WithMany()
                .HasForeignKey(p => p.CreatedBy);

            entity.HasOne(p => p.ApprovedByEmployee)
                .WithMany()
                .HasForeignKey(p => p.ApprovedBy);

            entity.HasOne(p => p.DistributedByEmployee)
                .WithMany()
                .HasForeignKey(p => p.DistributedBy);
        });

        modelBuilder.Entity<PayrollDetailEntity>(entity =>
        {
            entity.HasIndex(d => new { d.PayrollId, d.EmployeeId })
                .IsUnique();

            entity.HasOne(d => d.Employee)
                .WithMany()
                .HasForeignKey(d => d.EmployeeId);
        });

        modelBuilder.Entity<PayrollAdjustmentEntity>(entity =>
        {
            entity.HasOne(a => a.Employee)
                .WithMany()
                .HasForeignKey(a => a.EmployeeId);

            entity.HasOne(a => a.CreatedByEmployee)
                .WithMany()
                .HasForeignKey(a => a.CreatedBy);
        });

        // Audit logs
        modelBuilder.Entity<AuditLogEntity>(entity =>
        {
            entity.HasOne(a => a.Employee)
                .WithMany()
                .HasForeignKey(a => a.EmployeeId);

            entity.HasOne(a => a.Company)
                .WithMany()
                .HasForeignKey(a => a.CompanyId);

            entity.HasIndex(a => new { a.EmployeeId, a.CreatedAt })
                .HasDatabaseName("ix_audit_logs_employee");
        });

        // Enforce RESTRICT by default across all relationships, then apply explicit CASCADE / SET NULL per spec 0003.
        foreach (var fk in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
        {
            fk.DeleteBehavior = DeleteBehavior.Restrict;
        }

        // Explicit CASCADE and SET NULL delete behaviors per spec 0003.
        modelBuilder.Entity<EmployeeEntity>()
            .HasOne(e => e.Company)
            .WithMany(c => c.Employees)
            .HasForeignKey(e => e.CompanyId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<EmployeeCompanyEntity>()
            .HasOne(ec => ec.Employee)
            .WithMany(e => e.EmployeeCompanies)
            .HasForeignKey(ec => ec.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EmployeeCompanyEntity>()
            .HasOne(ec => ec.Company)
            .WithMany(c => c.EmployeeCompanies)
            .HasForeignKey(ec => ec.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EmployeeSalaryEntity>()
            .HasOne(s => s.Employee)
            .WithOne(e => e.Salary)
            .HasForeignKey<EmployeeSalaryEntity>(s => s.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EmployeeBenefitsEntity>()
            .HasOne(b => b.Employee)
            .WithOne(e => e.Benefits)
            .HasForeignKey<EmployeeBenefitsEntity>(b => b.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EmployeeAllowanceEntity>()
            .HasOne(a => a.Employee)
            .WithMany(e => e.Allowances)
            .HasForeignKey(a => a.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EmployeeDeductionEntity>()
            .HasOne(d => d.Employee)
            .WithMany(e => e.Deductions)
            .HasForeignKey(d => d.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EmployeeDeductionEntity>()
            .HasOne(d => d.CreatedByEmployee)
            .WithMany()
            .HasForeignKey(d => d.CreatedBy)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<DeductionScheduleEntity>()
            .HasOne(s => s.Deduction)
            .WithMany(d => d.Schedules)
            .HasForeignKey(s => s.DeductionId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AttendanceFileEntity>()
            .HasOne(f => f.Company)
            .WithMany()
            .HasForeignKey(f => f.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AttendanceFileEntity>()
            .HasOne(f => f.UploadedByEmployee)
            .WithMany()
            .HasForeignKey(f => f.UploadedBy)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<AttendanceImportEntity>()
            .HasOne(i => i.AttendanceFile)
            .WithMany(f => f.Imports)
            .HasForeignKey(i => i.AttendanceFileId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AttendanceImportEntity>()
            .HasOne(i => i.MatchedEmployee)
            .WithMany()
            .HasForeignKey(i => i.MatchedEmployeeId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<AttendanceEntity>()
            .HasOne(a => a.Employee)
            .WithMany(e => e.AttendanceRecords)
            .HasForeignKey(a => a.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AttendanceEntity>()
            .HasOne(a => a.Company)
            .WithMany()
            .HasForeignKey(a => a.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AttendanceEntity>()
            .HasOne(a => a.Import)
            .WithMany()
            .HasForeignKey(a => a.ImportId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<AttendanceEntity>()
            .HasOne(a => a.RecordedByEmployee)
            .WithMany()
            .HasForeignKey(a => a.RecordedBy)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PayrollEntity>()
            .HasOne(p => p.Company)
            .WithMany()
            .HasForeignKey(p => p.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollEntity>()
            .HasOne(p => p.CreatedByEmployee)
            .WithMany()
            .HasForeignKey(p => p.CreatedBy)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PayrollEntity>()
            .HasOne(p => p.ApprovedByEmployee)
            .WithMany()
            .HasForeignKey(p => p.ApprovedBy)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PayrollEntity>()
            .HasOne(p => p.DistributedByEmployee)
            .WithMany()
            .HasForeignKey(p => p.DistributedBy)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PayrollDetailEntity>()
            .HasOne(d => d.Payroll)
            .WithMany(p => p.Details)
            .HasForeignKey(d => d.PayrollId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollDetailEntity>()
            .HasOne(d => d.Employee)
            .WithMany()
            .HasForeignKey(d => d.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollItemEntity>()
            .HasOne(i => i.PayrollDetail)
            .WithMany(d => d.Items)
            .HasForeignKey(i => i.PayrollDetailId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollItemEntity>()
            .HasOne(i => i.Schedule)
            .WithMany()
            .HasForeignKey(i => i.ScheduleId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PayrollItemEntity>()
            .HasOne(i => i.Adjustment)
            .WithMany()
            .HasForeignKey(i => i.AdjustmentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollAdjustmentEntity>()
            .HasOne(a => a.Employee)
            .WithMany()
            .HasForeignKey(a => a.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollAdjustmentEntity>()
            .HasOne(a => a.OriginPayrollDetail)
            .WithMany()
            .HasForeignKey(a => a.OriginPayrollDetailId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollAdjustmentEntity>()
            .HasOne(a => a.AppliedPayroll)
            .WithMany()
            .HasForeignKey(a => a.AppliedPayrollId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PayrollAdjustmentEntity>()
            .HasOne(a => a.CreatedByEmployee)
            .WithMany()
            .HasForeignKey(a => a.CreatedBy)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<AuthSessionEntity>()
            .HasOne(s => s.Employee)
            .WithMany(e => e.AuthSessions)
            .HasForeignKey(s => s.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AuditLogEntity>()
            .HasOne(a => a.Employee)
            .WithMany()
            .HasForeignKey(a => a.EmployeeId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<AuditLogEntity>()
            .HasOne(a => a.Company)
            .WithMany()
            .HasForeignKey(a => a.CompanyId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
