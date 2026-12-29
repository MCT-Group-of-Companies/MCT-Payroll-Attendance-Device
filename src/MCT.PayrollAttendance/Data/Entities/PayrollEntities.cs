using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

[Table("payrolls")]
public class PayrollEntity
{
    [Key]
    [Column("payroll_id")]
    public long PayrollId { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }

    [Column("payroll_period_id")]
    public long PayrollPeriodId { get; set; }

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "DRAFT";

    [Column("total_employees")]
    public int TotalEmployees { get; set; }

    [Column("total_gross_salary", TypeName = "numeric(15,2)")]
    public decimal TotalGrossSalary { get; set; }

    [Column("total_deductions", TypeName = "numeric(15,2)")]
    public decimal TotalDeductions { get; set; }

    [Column("total_net_salary", TypeName = "numeric(15,2)")]
    public decimal TotalNetSalary { get; set; }

    [Column("total_employer_contribution", TypeName = "numeric(15,2)")]
    public decimal TotalEmployerContribution { get; set; }

    [Column("created_by")]
    public long? CreatedBy { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("submitted_at")]
    public DateTimeOffset? SubmittedAt { get; set; }

    [Column("approved_by")]
    public long? ApprovedBy { get; set; }

    [Column("approved_at")]
    public DateTimeOffset? ApprovedAt { get; set; }

    [Column("distributed_by")]
    public long? DistributedBy { get; set; }

    [Column("distributed_at")]
    public DateTimeOffset? DistributedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public CompanyEntity Company { get; set; } = null!;
    public PayrollPeriodEntity PayrollPeriod { get; set; } = null!;
    public EmployeeEntity? CreatedByEmployee { get; set; }
    public EmployeeEntity? ApprovedByEmployee { get; set; }
    public EmployeeEntity? DistributedByEmployee { get; set; }
    public ICollection<PayrollDetailEntity> Details { get; set; } = new List<PayrollDetailEntity>();
}

[Table("payroll_details")]
public class PayrollDetailEntity
{
    [Key]
    [Column("payroll_detail_id")]
    public long PayrollDetailId { get; set; }

    [Column("payroll_id")]
    public long PayrollId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Column("basic_salary", TypeName = "numeric(15,2)")]
    public decimal BasicSalary { get; set; }

    [Column("total_allowances", TypeName = "numeric(15,2)")]
    public decimal TotalAllowances { get; set; }

    [Column("total_overtime", TypeName = "numeric(15,2)")]
    public decimal TotalOvertime { get; set; }

    [Column("total_other_earnings", TypeName = "numeric(15,2)")]
    public decimal TotalOtherEarnings { get; set; }

    [Column("gross_salary", TypeName = "numeric(15,2)")]
    public decimal GrossSalary { get; set; }

    [Column("total_deductions", TypeName = "numeric(15,2)")]
    public decimal TotalDeductions { get; set; }

    [Column("net_salary", TypeName = "numeric(15,2)")]
    public decimal NetSalary { get; set; }

    /// <summary>Daily pay rate active when this payroll detail was approved; preserved for historical adjustment delta computation.</summary>
    [Column("daily_rate", TypeName = "numeric(15,2)")]
    public decimal? DailyRate { get; set; }

    /// <summary>Basic pay less absences, lates, and undertime. 13th month pay is this, summed for the year, divided by 12.</summary>
    [Column("basic_earned", TypeName = "numeric(15,2)")]
    public decimal BasicEarned { get; set; }

    /// <summary>The pay that tax is computed on. Null means the row was saved before this was kept.</summary>
    [Column("taxable_income", TypeName = "numeric(15,2)")]
    public decimal? TaxableIncome { get; set; }

    /// <summary>JSON of the supervisor's manual edits (PayrollAdjustments); null when the row is fully computed.</summary>
    [Column("manual_edits")]
    public string? ManualEdits { get; set; }

    /// <summary>These four are what the payslip prints. Only approval writes them, so later edits to the records do not change it.</summary>
    [Column("employee_code_snapshot")]
    public string? EmployeeCodeSnapshot { get; set; }

    [Column("employee_name_snapshot")]
    public string? EmployeeNameSnapshot { get; set; }

    [Column("company_name_snapshot")]
    public string? CompanyNameSnapshot { get; set; }

    [Column("shift_snapshot")]
    public string? ShiftSnapshot { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public PayrollEntity Payroll { get; set; } = null!;
    public EmployeeEntity Employee { get; set; } = null!;
    public ICollection<PayrollItemEntity> Items { get; set; } = new List<PayrollItemEntity>();
}

[Table("payroll_adjustments")]
public class PayrollAdjustmentEntity
{
    [Key]
    [Column("adjustment_id")]
    public long AdjustmentId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Column("origin_payroll_detail_id")]
    public long OriginPayrollDetailId { get; set; }

    [Required, MaxLength(50)]
    [Column("adjustment_type")]
    public string AdjustmentType { get; set; } = string.Empty;

    [Column("amount", TypeName = "numeric(15,2)")]
    public decimal Amount { get; set; }

    [Required, MaxLength(250)]
    [Column("reason")]
    public string Reason { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "PENDING";

    [Column("applied_payroll_id")]
    public long? AppliedPayrollId { get; set; }

    [Column("created_by")]
    public long? CreatedBy { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
    public PayrollDetailEntity OriginPayrollDetail { get; set; } = null!;
    public PayrollEntity? AppliedPayroll { get; set; }
    public EmployeeEntity? CreatedByEmployee { get; set; }
    public AttendanceAdjustmentDetailEntity? AttendanceDetail { get; set; }
}

[Table("payroll_items")]
public class PayrollItemEntity
{
    [Key]
    [Column("payroll_item_id")]
    public long PayrollItemId { get; set; }

    [Column("payroll_detail_id")]
    public long PayrollDetailId { get; set; }

    [Column("item_type_id")]
    public long ItemTypeId { get; set; }

    [Column("amount", TypeName = "numeric(15,2)")]
    public decimal Amount { get; set; }

    [Column("schedule_id")]
    public long? ScheduleId { get; set; }

    [Column("adjustment_id")]
    public long? AdjustmentId { get; set; }

    [MaxLength(250)]
    [Column("remarks")]
    public string? Remarks { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    public PayrollDetailEntity PayrollDetail { get; set; } = null!;
    public PayrollItemTypeEntity ItemType { get; set; } = null!;
    public DeductionScheduleEntity? Schedule { get; set; }
    public PayrollAdjustmentEntity? Adjustment { get; set; }
}
