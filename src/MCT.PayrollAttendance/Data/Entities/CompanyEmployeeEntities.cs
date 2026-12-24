using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

[Table("companies")]
public class CompanyEntity
{
    [Key]
    [Column("company_id")]
    public long CompanyId { get; set; }

    [Required, MaxLength(50)]
    [Column("company_name")]
    public string CompanyName { get; set; } = string.Empty;

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<EmployeeCompanyEntity> EmployeeCompanies { get; set; } = new List<EmployeeCompanyEntity>();
    public ICollection<ShiftEntity> Shifts { get; set; } = new List<ShiftEntity>();
}

[Table("employee_companies")]
public class EmployeeCompanyEntity
{
    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
    public CompanyEntity Company { get; set; } = null!;
}

[Table("employees")]
public class EmployeeEntity
{
    [Key]
    [Column("employee_id")]
    public long EmployeeId { get; set; }

    /// <summary>Optional shift assigned to this employee.</summary>
    [Column("shift_id")]
    public long? ShiftId { get; set; }
    [Required, MaxLength(50)]
    [Column("employee_code")]
    public string EmployeeCode { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    [Column("employee_name")]
    public string EmployeeName { get; set; } = string.Empty;

    [MaxLength(100)]
    [Column("employee_email")]
    public string? EmployeeEmail { get; set; }

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "ACTIVE";

    [Required, MaxLength(50)]
    [Column("role")]
    public string Role { get; set; } = "EMPLOYEE";

    /// <summary>Weekly rest days as bits: Sunday = 1, Monday = 2 ... Saturday = 64. Default is Saturday and Sunday.</summary>
    [Column("rest_days")]
    public short RestDays { get; set; } = 65;

    [Column("auth_user_id")]
    public Guid? AuthUserId { get; set; }

    [Column("failed_login_attempts")]
    public int FailedLoginAttempts { get; set; }

    [Column("locked_until")]
    public DateTimeOffset? LockedUntil { get; set; }

    [Column("last_login_at")]
    public DateTimeOffset? LastLoginAt { get; set; }

    [Column("must_change_password")]
    public bool MustChangePassword { get; set; }

    [Column("temp_password_expires_at")]
    public DateTimeOffset? TempPasswordExpiresAt { get; set; }

    [Column("date_hired")]
    public DateOnly DateHired { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Required, MaxLength(20)]
    [Column("shift")]
    public string Shift { get; set; } = "MORNING";

    [Required, MaxLength(7)]
    [Column("working_days", TypeName = "char(7)")]
    public string WorkingDays { get; set; } = "0111110";

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public ShiftEntity? AssignedShift { get; set; }
    public EmployeeSalaryEntity? Salary { get; set; }
    public EmployeeBenefitsEntity? Benefits { get; set; }
    public ICollection<EmployeeCompanyEntity> EmployeeCompanies { get; set; } = new List<EmployeeCompanyEntity>();
    public ICollection<AuthSessionEntity> AuthSessions { get; set; } = new List<AuthSessionEntity>();
    public ICollection<EmployeeAllowanceEntity> Allowances { get; set; } = new List<EmployeeAllowanceEntity>();
    public ICollection<EmployeeDeductionEntity> Deductions { get; set; } = new List<EmployeeDeductionEntity>();
    public ICollection<AttendanceEntity> AttendanceRecords { get; set; } = new List<AttendanceEntity>();
}

[Table("employee_salaries")]
public class EmployeeSalaryEntity
{
    [Key]
    [Column("salary_info_id")]
    public long SalaryInfoId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Required, MaxLength(50)]
    [Column("salary_type")]
    public string SalaryType { get; set; } = "DAILY";

    /// <summary>The daily rate.</summary>
    [Column("basic_salary", TypeName = "numeric(15,2)")]
    public decimal BasicSalary { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
}

[Table("employee_benefits")]
public class EmployeeBenefitsEntity
{
    [Key]
    [Column("benefit_id")]
    public long BenefitId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Column("has_sss")]
    public bool HasSss { get; set; }

    [Column("sss_amount", TypeName = "numeric(15,2)")]
    public decimal SssAmount { get; set; }

    [Column("has_philhealth")]
    public bool HasPhilHealth { get; set; }

    [Column("philhealth_amount", TypeName = "numeric(15,2)")]
    public decimal PhilHealthAmount { get; set; }

    [Column("has_pagibig")]
    public bool HasPagIbig { get; set; }

    [Column("pagibig_amount", TypeName = "numeric(15,2)")]
    public decimal PagIbigAmount { get; set; }

    [Column("has_cash_bond")]
    public bool HasCashBond { get; set; }

    [Column("cash_bond_amount", TypeName = "numeric(15,2)")]
    public decimal CashBondAmount { get; set; }

    [Column("has_others")]
    public bool HasOthers { get; set; }

    [Column("others_amount", TypeName = "numeric(15,2)")]
    public decimal OthersAmount { get; set; }

    [Column("has_withholding_tax")]
    public bool HasWithholdingTax { get; set; }

    [Column("withholding_tax_amount", TypeName = "numeric(15,2)")]
    public decimal WithholdingTaxAmount { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
}
