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
    public DbSet<ShiftEntity> Shifts => Set<ShiftEntity>();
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
    public DbSet<PayrollItemRuleEntity> PayrollItemRules => Set<PayrollItemRuleEntity>();
    public DbSet<PayrollItemRuleEmployeeEntity> PayrollItemRuleEmployees => Set<PayrollItemRuleEmployeeEntity>();
    public DbSet<HolidayEntity> Holidays => Set<HolidayEntity>();
    public DbSet<EmployeeAllowanceEntity> EmployeeAllowances => Set<EmployeeAllowanceEntity>();
    public DbSet<EmployeeDeductionSettingEntity> EmployeeDeductionSettings => Set<EmployeeDeductionSettingEntity>();
    public DbSet<EmployeeDeductionEntity> EmployeeDeductions => Set<EmployeeDeductionEntity>();
    public DbSet<DeductionScheduleEntity> DeductionSchedules => Set<DeductionScheduleEntity>();
    public DbSet<AttendanceFileEntity> AttendanceFiles => Set<AttendanceFileEntity>();
    public DbSet<AttendanceImportEntity> AttendanceImports => Set<AttendanceImportEntity>();
    public DbSet<AttendanceEntity> AttendanceRecords => Set<AttendanceEntity>();
    public DbSet<AttendanceAdjustmentDetailEntity> AttendanceAdjustmentDetails => Set<AttendanceAdjustmentDetailEntity>();
    public DbSet<PayrollEntity> Payrolls => Set<PayrollEntity>();
    public DbSet<PayrollDetailEntity> PayrollDetails => Set<PayrollDetailEntity>();
    public DbSet<PayrollAdjustmentEntity> PayrollAdjustments => Set<PayrollAdjustmentEntity>();
    public DbSet<PayrollItemEntity> PayrollItems => Set<PayrollItemEntity>();
    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.AddInterceptors(DataChanges.CommitInterceptor.Instance);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        bool changesPages = ChangesPages();
        int saved = base.SaveChanges(acceptAllChangesOnSuccess);
        if (changesPages)
        {
            DataChanges.Mark();
        }
        return saved;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        bool changesPages = ChangesPages();
        int saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (changesPages)
        {
            DataChanges.Mark();
        }
        return saved;
    }

    /// <summary>Sessions and audit logs are written all the time and do not change what the pages show.</summary>
    private bool ChangesPages() => ChangeTracker.Entries().Any(e =>
        e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
        && e.Entity is not (AuthSessionEntity or AuditLogEntity));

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

            entity.HasIndex(e => e.AuthUserId)
                .HasDatabaseName("ux_employees_auth_user_id")
                .IsUnique()
                .HasFilter("auth_user_id IS NOT NULL");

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
                t.HasCheckConstraint("ck_employee_benefits_withholding_tax_amount", "withholding_tax_amount >= 0");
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
            entity.Property(b => b.HasWithholdingTax).HasDefaultValue(false);
            entity.Property(b => b.WithholdingTaxAmount).HasDefaultValue(0m);
        });

        modelBuilder.Entity<EmployeeSalaryEntity>(entity =>
        {
            entity.Property(s => s.SalaryType).HasDefaultValue("DAILY").ValueGeneratedNever();
            entity.ToTable(t => t.HasCheckConstraint("ck_employee_salaries_salary_type", "salary_type = 'DAILY'"));
        });

        modelBuilder.Entity<ShiftEntity>(entity =>
        {
            entity.ToTable(t =>
            {
                t.HasCheckConstraint(
                    "ck_shifts_times",
                    "start_minute BETWEEN 0 AND 1439 AND end_minute BETWEEN 0 AND 1439 AND break_start_minute BETWEEN 0 AND 1439 AND start_minute <> end_minute");
                t.HasCheckConstraint("ck_shifts_break", "break_minutes BETWEEN 0 AND 180");
            });

            // The migration also adds a unique index on the lower case name, which EF Core cannot describe.
            entity.HasAlternateKey(s => new { s.CompanyId, s.ShiftId }).HasName("ak_shifts_company_shift");
            entity.HasIndex(s => s.CompanyId)
                .HasDatabaseName("ux_shifts_company_default")
                .IsUnique()
                .HasFilter("is_default");
        });

        // Payroll lookups & configuration
        modelBuilder.Entity<PayrollPeriodEntity>()
            .HasIndex(p => new { p.CompanyId, p.PeriodYear, p.PeriodMonth, p.Cutoff })
            .IsUnique();

        modelBuilder.Entity<PayrollItemTypeEntity>()
            .HasIndex(t => t.ItemCode)
            .IsUnique();

        modelBuilder.Entity<PayrollSettingEntity>()
            .HasIndex(s => new { s.CompanyId, s.SettingKey, s.EffectiveFrom })
            .IsUnique();

        modelBuilder.Entity<PayrollItemRuleEntity>()
            .HasIndex(r => new { r.CompanyId, r.ItemTypeId, r.EffectiveFrom })
            .IsUnique();

        modelBuilder.Entity<PayrollItemRuleEntity>()
            .ToTable(t => t.HasCheckConstraint("ck_payroll_item_rules_eligibility", "eligibility IN ('ALL','SELECTED')"));

        modelBuilder.Entity<HolidayEntity>(entity =>
        {
            entity.HasIndex(h => new { h.CompanyId, h.HolidayDate }).IsUnique();
            entity.ToTable(t => t.HasCheckConstraint("ck_holidays_type", "holiday_type IN ('REGULAR','SPECIAL')"));
        });

        modelBuilder.Entity<EmployeeEntity>().Property(e => e.RestDays).HasDefaultValue((short)65).ValueGeneratedNever();

        modelBuilder.Entity<PayrollItemRuleEmployeeEntity>()
            .HasKey(e => new { e.RuleId, e.EmployeeId });

        // Employee allowances & deductions
        modelBuilder.Entity<EmployeeAllowanceEntity>()
            .HasOne(a => a.Employee)
            .WithMany(e => e.Allowances)
            .HasForeignKey(a => a.EmployeeId);

        // No link to employee_companies: saving an employee deletes and recreates those rows, which would erase the settings.
        modelBuilder.Entity<EmployeeDeductionSettingEntity>(entity =>
        {
            entity.HasIndex(s => new { s.EmployeeId, s.CompanyId, s.DeductionType })
                .HasDatabaseName("ux_employee_deduction_settings_type")
                .IsUnique();
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("ck_employee_deduction_settings_type", "deduction_type IN ('SSS','PHILHEALTH','PAGIBIG','TAX')");
                t.HasCheckConstraint("ck_employee_deduction_settings_mode", "mode IN ('COMPANY_RATE','CUSTOM','NOT_ENROLLED')");
                t.HasCheckConstraint(
                    "ck_employee_deduction_settings_amount",
                    "(mode = 'CUSTOM' AND custom_amount IS NOT NULL AND custom_amount > 0) OR (mode <> 'CUSTOM' AND custom_amount IS NULL)");
            });
        });

        modelBuilder.Entity<EmployeeDeductionEntity>(entity =>
        {
            entity.HasIndex(d => new { d.CompanyId, d.Status })
                .HasDatabaseName("ix_employee_deductions_company_status");
            entity.ToTable(t => t.HasCheckConstraint(
                "ck_employee_deductions_status",
                "status IN ('ACTIVE','SUSPENDED','PAID','CANCELLED','RETURNED')"));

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
        modelBuilder.Entity<AttendanceFileEntity>(entity =>
        {
            entity.ToTable("attendance_files", t =>
            {
                t.HasCheckConstraint("ck_attendance_files_status", "status IN ('DRAFT','COMMITTED','CANCELLED')");
                t.HasCheckConstraint("ck_attendance_files_compression", "compression IN ('GZIP','NONE')");
                t.HasCheckConstraint("ck_attendance_files_skipped_row_count", "skipped_row_count >= 0");
            });

            entity.Property(f => f.OriginalSizeBytes).HasDefaultValue(0L);
            entity.Property(f => f.StoredSizeBytes).HasDefaultValue(0L);
            entity.Property(f => f.ContentType).HasDefaultValue("application/octet-stream");
            entity.Property(f => f.Compression).HasDefaultValue("GZIP");
            entity.Property(f => f.DuplicateOverride).HasDefaultValue(false);
            entity.Property(f => f.ExtractedRowCount).HasDefaultValue(0);
            entity.Property(f => f.SkippedRowCount).HasDefaultValue(0);
            entity.Property(f => f.CommittedRowCount).HasDefaultValue(0);
            entity.Property(f => f.Status).HasDefaultValue("DRAFT");

            entity.HasIndex(f => new { f.CompanyId, f.FileHash })
                .HasDatabaseName("ix_attendance_files_company_hash");

            entity.HasIndex(f => new { f.CompanyId, f.PayrollPeriodId, f.UploadedAt })
                .HasDatabaseName("ix_attendance_files_company_period");

            entity.HasOne(f => f.UploadedByEmployee)
                .WithMany()
                .HasForeignKey(f => f.UploadedBy);

            entity.HasOne(f => f.CommittedByEmployee)
                .WithMany()
                .HasForeignKey(f => f.CommittedBy);
        });

        modelBuilder.Entity<AttendanceImportEntity>(entity =>
        {
            entity.ToTable("attendance_imports", t =>
            {
                t.HasCheckConstraint(
                    "ck_attendance_imports_status",
                    "status IN ('VALID','WARNING_CONFLICT','WARNING_INCOMPLETE','WARNING_NAME_MATCH','ERROR','EXCLUDED')");
                t.HasCheckConstraint(
                    "ck_attendance_imports_conflict_resolution",
                    "conflict_resolution IS NULL OR conflict_resolution IN ('OVERWRITE','KEEP','RECONCILE_PROJECTED')");
                t.HasCheckConstraint(
                    "ck_attendance_imports_late_minutes",
                    "late_minutes IS NULL OR late_minutes >= 0");
            });

            entity.Property(i => i.Status).HasDefaultValue("VALID");
            entity.Property(i => i.IsExcluded).HasDefaultValue(false);

            entity.HasIndex(i => new { i.AttendanceFileId, i.RowNumber })
                .HasDatabaseName("ix_attendance_imports_file_row");

            entity.HasOne(i => i.AttendanceFile)
                .WithMany(f => f.Imports)
                .HasForeignKey(i => i.AttendanceFileId);

            entity.HasOne(i => i.MatchedEmployee)
                .WithMany()
                .HasForeignKey(i => i.MatchedEmployeeId);

            entity.HasOne(i => i.UpdatedByEmployee)
                .WithMany()
                .HasForeignKey(i => i.UpdatedBy);
        });

        modelBuilder.Entity<AttendanceEntity>(entity =>
        {
            entity.HasIndex(a => new { a.EmployeeId, a.CompanyId, a.AttendanceDate })
                .HasDatabaseName("ux_attendance_employee_company_date")
                .IsUnique();

            entity.HasIndex(a => new { a.CompanyId, a.AttendanceDate })
                .HasDatabaseName("ix_attendance_company_date");

            entity.Property(a => a.ScheduledMinutes).HasDefaultValue(480).ValueGeneratedNever();
            entity.Property(a => a.ReconciledFromProjected).HasDefaultValue(false);
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("ck_attendance_scheduled_minutes", "scheduled_minutes BETWEEN 60 AND 1440");
                t.HasCheckConstraint(
                    "ck_attendance_status",
                    "attendance_status IN ('PRESENT','ABSENT','HALF_DAY','OVERTIME_ONLY','UNCONFIRMED')");
            });

            entity.HasOne(a => a.Employee)
                .WithMany(e => e.AttendanceRecords)
                .HasForeignKey(a => a.EmployeeId);

            entity.HasOne(a => a.AttendanceFile)
                .WithMany()
                .HasForeignKey(a => a.AttendanceFileId);

            entity.HasOne(a => a.Import)
                .WithMany()
                .HasForeignKey(a => a.ImportId);

            entity.HasOne(a => a.RecordedByEmployee)
                .WithMany()
                .HasForeignKey(a => a.RecordedBy);
        });

        modelBuilder.Entity<AttendanceAdjustmentDetailEntity>(entity =>
        {
            entity.HasIndex(d => new { d.AttendanceDate, d.AdjustmentId })
                .HasDatabaseName("ix_attendance_adjustment_details_date");

            entity.HasOne(d => d.Adjustment)
                .WithOne(a => a.AttendanceDetail)
                .HasForeignKey<AttendanceAdjustmentDetailEntity>(d => d.AdjustmentId);

            entity.HasOne(d => d.SourceAttendance)
                .WithMany()
                .HasForeignKey(d => d.SourceAttendanceId);

            entity.HasOne(d => d.VoidedByEmployee)
                .WithMany()
                .HasForeignKey(d => d.VoidedBy);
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
        modelBuilder.Entity<ShiftEntity>()
            .HasOne(s => s.Company)
            .WithMany(c => c.Shifts)
            .HasForeignKey(s => s.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EmployeeEntity>(entity =>
        {
            entity.HasOne(e => e.AssignedShift)
                .WithMany(s => s.Employees)
                .HasForeignKey(e => e.ShiftId)
                .HasConstraintName("fk_employees_shift")
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasIndex(e => e.ShiftId).HasDatabaseName("ix_employees_shift");
        });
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

        // Company-owned configuration disappears with its company and is never re-homed to a shared (NULL) row.
        modelBuilder.Entity<PayrollItemTypeEntity>()
            .HasOne<CompanyEntity>()
            .WithMany()
            .HasForeignKey(t => t.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ContributionRateEntity>()
            .HasOne<CompanyEntity>()
            .WithMany()
            .HasForeignKey(r => r.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<TaxBracketEntity>()
            .HasOne<CompanyEntity>()
            .WithMany()
            .HasForeignKey(r => r.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollSettingEntity>()
            .HasOne<CompanyEntity>()
            .WithMany()
            .HasForeignKey(s => s.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<HolidayEntity>()
            .HasOne<CompanyEntity>()
            .WithMany()
            .HasForeignKey(h => h.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollPeriodEntity>()
            .HasOne<CompanyEntity>()
            .WithMany()
            .HasForeignKey(p => p.CompanyId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PayrollItemRuleEntity>()
            .HasOne<CompanyEntity>()
            .WithMany()
            .HasForeignKey(r => r.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollItemRuleEntity>()
            .HasOne(r => r.ItemType)
            .WithMany()
            .HasForeignKey(r => r.ItemTypeId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollItemRuleEmployeeEntity>()
            .HasOne(e => e.Rule)
            .WithMany(r => r.Employees)
            .HasForeignKey(e => e.RuleId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PayrollItemRuleEmployeeEntity>()
            .HasOne<EmployeeEntity>()
            .WithMany()
            .HasForeignKey(e => e.EmployeeId)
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
            .HasOne(d => d.Company)
            .WithMany()
            .HasForeignKey(d => d.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<EmployeeDeductionEntity>()
            .HasOne(d => d.ReturnedByEmployee)
            .WithMany()
            .HasForeignKey(d => d.ReturnedBy)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<EmployeeDeductionSettingEntity>(entity =>
        {
            entity.HasOne(s => s.Employee)
                .WithMany()
                .HasForeignKey(s => s.EmployeeId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(s => s.Company)
                .WithMany()
                .HasForeignKey(s => s.CompanyId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<EmployeeEntity>()
                .WithMany()
                .HasForeignKey(s => s.UpdatedBy)
                .OnDelete(DeleteBehavior.SetNull);
        });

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

        modelBuilder.Entity<AttendanceFileEntity>()
            .HasOne(f => f.CommittedByEmployee)
            .WithMany()
            .HasForeignKey(f => f.CommittedBy)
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

        modelBuilder.Entity<AttendanceImportEntity>()
            .HasOne(i => i.UpdatedByEmployee)
            .WithMany()
            .HasForeignKey(i => i.UpdatedBy)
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
            .HasOne(a => a.AttendanceFile)
            .WithMany()
            .HasForeignKey(a => a.AttendanceFileId)
            .OnDelete(DeleteBehavior.SetNull);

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

        modelBuilder.Entity<AttendanceAdjustmentDetailEntity>()
            .HasOne(d => d.Adjustment)
            .WithOne(a => a.AttendanceDetail)
            .HasForeignKey<AttendanceAdjustmentDetailEntity>(d => d.AdjustmentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<AttendanceAdjustmentDetailEntity>()
            .HasOne(d => d.SourceAttendance)
            .WithMany()
            .HasForeignKey(d => d.SourceAttendanceId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<AttendanceAdjustmentDetailEntity>()
            .HasOne(d => d.VoidedByEmployee)
            .WithMany()
            .HasForeignKey(d => d.VoidedBy)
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
