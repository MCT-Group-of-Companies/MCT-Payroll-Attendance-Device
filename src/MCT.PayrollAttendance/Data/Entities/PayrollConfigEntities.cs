using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

[Table("payroll_periods")]
public class PayrollPeriodEntity
{
    [Key]
    [Column("payroll_period_id")]
    public long PayrollPeriodId { get; set; }

    /// <summary>Owning company. NULL only for shared periods created before per-company schedules.</summary>
    [Column("company_id")]
    public long? CompanyId { get; set; }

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

    /// <summary>NULL = built-in type shared by every company; otherwise visible to this company only.</summary>
    [Column("company_id")]
    public long? CompanyId { get; set; }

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

    /// <summary>NULL = starting rates for companies that have not saved their own; otherwise this company only.</summary>
    [Column("company_id")]
    public long? CompanyId { get; set; }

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

    /// <summary>NULL = starting rates for companies that have not saved their own; otherwise this company only.</summary>
    [Column("company_id")]
    public long? CompanyId { get; set; }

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

    /// <summary>Owning company. NULL = shared default used when the company has no value.</summary>
    [Column("company_id")]
    public long? CompanyId { get; set; }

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

/// <summary>
/// One dated version of how a company applies a payroll item (allowance, deduction, or contribution schedule).
/// </summary>
[Table("payroll_item_rules")]
public class PayrollItemRuleEntity
{
    [Key]
    [Column("rule_id")]
    public long RuleId { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }

    [Column("item_type_id")]
    public long ItemTypeId { get; set; }

    [Required, MaxLength(50)]
    [Column("frequency")]
    public string Frequency { get; set; } = "EVERY_PERIOD";

    [Required, MaxLength(50)]
    [Column("calc_method")]
    public string CalcMethod { get; set; } = "FIXED";

    /// <summary>Pesos per payday when FIXED; fraction of basic pay when PERCENT_BASIC (0.05 = 5%).</summary>
    [Column("amount", TypeName = "numeric(15,4)")]
    public decimal Amount { get; set; }

    [Required, MaxLength(50)]
    [Column("eligibility")]
    public string Eligibility { get; set; } = "ALL";

    [Column("is_taxable")]
    public bool IsTaxable { get; set; } = true;

    [Column("effective_from")]
    public DateOnly EffectiveFrom { get; set; }

    [Column("effective_to")]
    public DateOnly? EffectiveTo { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public PayrollItemTypeEntity ItemType { get; set; } = null!;
    public ICollection<PayrollItemRuleEmployeeEntity> Employees { get; set; } = new List<PayrollItemRuleEmployeeEntity>();
}

/// <summary>Employees covered by a rule whose eligibility is SELECTED.</summary>
[Table("payroll_item_rule_employees")]
public class PayrollItemRuleEmployeeEntity
{
    [Column("rule_id")]
    public long RuleId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    public PayrollItemRuleEntity Rule { get; set; } = null!;
}

/// <summary>A holiday observed by one company.</summary>
[Table("holidays")]
public class HolidayEntity
{
    [Key]
    [Column("holiday_id")]
    public long HolidayId { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }

    [Column("holiday_date")]
    public DateOnly HolidayDate { get; set; }

    [Required, MaxLength(100)]
    [Column("holiday_name")]
    public string HolidayName { get; set; } = string.Empty;

    /// <summary>REGULAR or SPECIAL (special non-working).</summary>
    [Required, MaxLength(50)]
    [Column("holiday_type")]
    public string HolidayType { get; set; } = "REGULAR";

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}
