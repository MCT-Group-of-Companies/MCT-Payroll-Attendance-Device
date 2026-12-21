using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

[Table("payroll_periods")]
public class PayrollPeriodEntity
{
    [Key]
    [Column("payroll_period_id")]
    public long PayrollPeriodId { get; set; }

    [Required, MaxLength(50)]
    [Column("period_name")]
    public string PeriodName { get; set; } = string.Empty;

    [Column("period_year")]
    public short PeriodYear { get; set; }

    [Column("period_month")]
    public short PeriodMonth { get; set; }

    [Column("cutoff")]
    public short Cutoff { get; set; }

    [Column("start_date")]
    public DateOnly StartDate { get; set; }

    [Column("end_date")]
    public DateOnly EndDate { get; set; }

    [Column("pay_date")]
    public DateOnly PayDate { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }
}

[Table("payroll_item_types")]
public class PayrollItemTypeEntity
{
    [Key]
    [Column("item_type_id")]
    public long ItemTypeId { get; set; }

    [Required, MaxLength(50)]
    [Column("item_code")]
    public string ItemCode { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    [Column("item_name")]
    public string ItemName { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    [Column("category")]
    public string Category { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    [Column("frequency")]
    public string Frequency { get; set; } = "EVERY_PERIOD";

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}

[Table("contribution_rates")]
public class ContributionRateEntity
{
    [Key]
    [Column("contribution_rate_id")]
    public long ContributionRateId { get; set; }

    [Required, MaxLength(50)]
    [Column("contribution_type")]
    public string ContributionType { get; set; } = string.Empty;

    [Column("salary_from", TypeName = "numeric(15,2)")]
    public decimal SalaryFrom { get; set; }

    [Column("salary_to", TypeName = "numeric(15,2)")]
    public decimal? SalaryTo { get; set; }

    [Required, MaxLength(50)]
    [Column("rate_type")]
    public string RateType { get; set; } = string.Empty;

    [Column("employee_share", TypeName = "numeric(15,4)")]
    public decimal EmployeeShare { get; set; }

    [Column("employer_share", TypeName = "numeric(15,4)")]
    public decimal EmployerShare { get; set; }

    [Column("effective_from")]
    public DateOnly EffectiveFrom { get; set; }

    [Column("effective_to")]
    public DateOnly? EffectiveTo { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}

[Table("tax_brackets")]
public class TaxBracketEntity
{
    [Key]
    [Column("tax_bracket_id")]
    public long TaxBracketId { get; set; }

    [Required, MaxLength(50)]
    [Column("pay_basis")]
    public string PayBasis { get; set; } = string.Empty;

    [Column("bracket_from", TypeName = "numeric(15,2)")]
    public decimal BracketFrom { get; set; }

    [Column("bracket_to", TypeName = "numeric(15,2)")]
    public decimal? BracketTo { get; set; }

    [Column("base_tax", TypeName = "numeric(15,2)")]
    public decimal BaseTax { get; set; }

    [Column("rate", TypeName = "numeric(7,4)")]
    public decimal Rate { get; set; }

    [Column("effective_from")]
    public DateOnly EffectiveFrom { get; set; }

    [Column("effective_to")]
    public DateOnly? EffectiveTo { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}

[Table("payroll_settings")]
public class PayrollSettingEntity
{
    [Key]
    [Column("setting_id")]
    public long SettingId { get; set; }

    [Required, MaxLength(100)]
    [Column("setting_key")]
    public string SettingKey { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    [Column("setting_value")]
    public string SettingValue { get; set; } = string.Empty;

    [MaxLength(250)]
    [Column("description")]
    public string? Description { get; set; }

    [Column("effective_from")]
    public DateOnly EffectiveFrom { get; set; }

    [Column("effective_to")]
    public DateOnly? EffectiveTo { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}
