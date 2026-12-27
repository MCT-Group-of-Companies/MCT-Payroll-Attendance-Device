using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

[Table("employee_allowances")]
public class EmployeeAllowanceEntity
{
    [Key]
    [Column("allowance_id")]
    public long AllowanceId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Column("item_type_id")]
    public long ItemTypeId { get; set; }

    [Column("amount", TypeName = "numeric(15,2)")]
    public decimal Amount { get; set; }

    [Column("effective_date")]
    public DateOnly EffectiveDate { get; set; }

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "ACTIVE";

    [MaxLength(250)]
    [Column("remarks")]
    public string? Remarks { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
    public PayrollItemTypeEntity ItemType { get; set; } = null!;
}

/// <summary>How one company's rule for SSS, PhilHealth, Pag-IBIG, or tax applies to one employee.</summary>
[Table("employee_deduction_settings")]
public class EmployeeDeductionSettingEntity
{
    [Key]
    [Column("setting_id")]
    public long SettingId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }

    [Required, MaxLength(50)]
    [Column("deduction_type")]
    public string DeductionType { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    [Column("mode")]
    public string Mode { get; set; } = "COMPANY_RATE";

    /// <summary>The typed monthly amount. Set only when the mode is CUSTOM.</summary>
    [Column("custom_amount", TypeName = "numeric(15,2)")]
    public decimal? CustomAmount { get; set; }

    [Column("updated_by")]
    public long? UpdatedBy { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
    public CompanyEntity Company { get; set; } = null!;
}

[Table("employee_deductions")]
public class EmployeeDeductionEntity
{
    [Key]
    [Column("deduction_id")]
    public long DeductionId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    /// <summary>The company whose payroll collects this. Null only for old rows whose company could not be found; those are never deducted.</summary>
    [Column("company_id")]
    public long? CompanyId { get; set; }

    [Column("item_type_id")]
    public long ItemTypeId { get; set; }

    [Column("total_amount", TypeName = "numeric(15,2)")]
    public decimal TotalAmount { get; set; }

    [Column("installment_amount", TypeName = "numeric(15,2)")]
    public decimal InstallmentAmount { get; set; }

    [Column("number_of_installments")]
    public int NumberOfInstallments { get; set; }

    [Column("balance", TypeName = "numeric(15,2)")]
    public decimal Balance { get; set; }

    [Column("date_issued")]
    public DateOnly DateIssued { get; set; }

    [Column("reference_period_id")]
    public long ReferencePeriodId { get; set; }

    [Column("first_deduction_period_id")]
    public long FirstDeductionPeriodId { get; set; }

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "ACTIVE";

    [MaxLength(250)]
    [Column("remarks")]
    public string? Remarks { get; set; }

    [Column("created_by")]
    public long? CreatedBy { get; set; }

    /// <summary>What was given back when a cash bond was returned.</summary>
    [Column("returned_amount", TypeName = "numeric(15,2)")]
    public decimal? ReturnedAmount { get; set; }

    [Column("returned_on")]
    public DateOnly? ReturnedOn { get; set; }

    [Column("returned_by")]
    public long? ReturnedBy { get; set; }

    [MaxLength(250)]
    [Column("return_note")]
    public string? ReturnNote { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
    public PayrollItemTypeEntity ItemType { get; set; } = null!;
    public PayrollPeriodEntity ReferencePeriod { get; set; } = null!;
    public PayrollPeriodEntity FirstDeductionPeriod { get; set; } = null!;
    public CompanyEntity? Company { get; set; }
    public EmployeeEntity? CreatedByEmployee { get; set; }
    public EmployeeEntity? ReturnedByEmployee { get; set; }
    public ICollection<DeductionScheduleEntity> Schedules { get; set; } = new List<DeductionScheduleEntity>();
}

[Table("deduction_schedules")]
public class DeductionScheduleEntity
{
    [Key]
    [Column("schedule_id")]
    public long ScheduleId { get; set; }

    [Column("deduction_id")]
    public long DeductionId { get; set; }

    [Column("payroll_period_id")]
    public long PayrollPeriodId { get; set; }

    [Column("amount", TypeName = "numeric(15,2)")]
    public decimal Amount { get; set; }

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "SCHEDULED";

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public EmployeeDeductionEntity Deduction { get; set; } = null!;
    public PayrollPeriodEntity PayrollPeriod { get; set; } = null!;
}
