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

[Table("employee_deductions")]
public class EmployeeDeductionEntity
{
    [Key]
    [Column("deduction_id")]
    public long DeductionId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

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
    public long CreatedBy { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
    public PayrollItemTypeEntity ItemType { get; set; } = null!;
    public PayrollPeriodEntity ReferencePeriod { get; set; } = null!;
    public PayrollPeriodEntity FirstDeductionPeriod { get; set; } = null!;
    public EmployeeEntity CreatedByEmployee { get; set; } = null!;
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
