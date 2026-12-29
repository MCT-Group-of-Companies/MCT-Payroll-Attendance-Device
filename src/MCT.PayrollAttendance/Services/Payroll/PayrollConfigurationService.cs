using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>
/// Value is what applies on StartsOn, the day a save would start. CurrentValue is what applies until then.
/// Upcoming is a change dated after StartsOn; saving replaces it.
/// </summary>
public sealed record SettingDto(
    SettingDefinition Definition,
    decimal Value,
    DateOnly StartsOn,
    decimal CurrentValue,
    decimal? UpcomingValue = null,
    DateOnly? UpcomingFrom = null);

public sealed record CompanySettingsDto(RuleStarts Starts, IReadOnlyList<SettingDto> Settings);

public sealed record PayrollItemDto(
    long ItemTypeId,
    string Name,
    bool IsEarning,
    string Frequency,
    string CalcMethod,
    decimal Amount,
    string Eligibility,
    bool IsTaxable,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    IReadOnlyList<long> EmployeeIds,
    string Status);

/// <summary>CurrentFrequency is what applies until the month a save would start in.</summary>
public sealed record ContributionFrequencyDto(string Code, string Name, string Frequency, string CurrentFrequency);

/// <summary>A contribution the company added itself. Its rates are saved under Code, like those of SSS.</summary>
public sealed record CompanyContributionDto(
    long ItemTypeId,
    string Code,
    string Name,
    string Eligibility,
    bool IsBeforeTax,
    IReadOnlyList<long> EmployeeIds,
    string Status);

public sealed record CompanyItemsDto(
    RuleStarts Starts,
    IReadOnlyList<PayrollItemDto> Items,
    IReadOnlyList<ContributionFrequencyDto> ContributionFrequencies,
    IReadOnlyList<CompanyContributionDto> Contributions);

/// <summary>Frequency and FirstRate are used only for a new contribution. Later they change through the schedule and the rate table.</summary>
public sealed record SaveContributionRequest(
    long? ItemTypeId,
    string Name,
    string Eligibility,
    bool IsBeforeTax,
    IReadOnlyList<long> EmployeeIds,
    string Frequency = "EVERY_PERIOD",
    ContributionRateInput? FirstRate = null);

public sealed record SaveItemRequest(
    long? ItemTypeId,
    string Name,
    bool IsEarning,
    string Frequency,
    string CalcMethod,
    decimal Amount,
    string Eligibility,
    bool IsTaxable,
    DateOnly? EffectiveTo,
    IReadOnlyList<long> EmployeeIds);

public sealed record ItemSaved(long ItemTypeId, DateOnly StartsOn);

public sealed record ContributionRateInput(decimal SalaryFrom, string RateType, decimal EmployeeShare, decimal EmployerShare);

public sealed record TaxBracketInput(decimal BracketFrom, decimal BaseTax, decimal Rate);

/// <summary>IsDefault marks the starting rates, which a company uses until its own version takes effect.</summary>
public sealed record ContributionRateVersion(string Type, DateOnly EffectiveFrom, bool IsDefault, IReadOnlyList<ContributionRateInput> Rows);

public sealed record TaxBracketVersion(DateOnly EffectiveFrom, bool IsDefault, IReadOnlyList<TaxBracketInput> Rows);

public sealed record GovernmentRatesDto(
    RuleStarts Starts,
    IReadOnlyList<ContributionRateVersion> Contributions,
    IReadOnlyList<TaxBracketVersion> TaxBrackets);

public sealed record HolidayDto(long HolidayId, DateOnly Date, string Name, HolidayType Type);

public sealed record ConfigurationHistoryDto(
    DateTimeOffset ChangedAt,
    string ChangedBy,
    string Action,
    string Area,
    string? OldValues,
    string? NewValues);

/// <remarks>
/// Saves choose their own start date (see <see cref="RuleStarts"/>) and return it. Pass the date the user was shown as the
/// expected start: if a payroll was approved since then, nothing is saved and the result is StartDateChanged.
/// </remarks>
public interface IPayrollConfigurationService
{
    Task<ServiceResult<CompanySettingsDto>> GetSettingsAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    /// <summary>Returns the start date of each setting that changed. Empty when nothing did.</summary>
    Task<ServiceResult<IReadOnlyDictionary<string, DateOnly>>> SaveSettingsAsync(
        string? sessionToken,
        long companyId,
        SettingSection section,
        IReadOnlyDictionary<string, decimal> values,
        RuleStarts? expectedStarts = null,
        CancellationToken ct = default);

    Task<ServiceResult<CompanyItemsDto>> ListItemsAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    Task<ServiceResult<ItemSaved>> SaveItemAsync(
        string? sessionToken,
        long companyId,
        SaveItemRequest request,
        DateOnly? expectedStart = null,
        CancellationToken ct = default);

    /// <summary>Stops an allowance, deduction, or company contribution after the current cutoff.</summary>
    Task<ServiceResult<bool>> StopItemAsync(string? sessionToken, long companyId, long itemTypeId, CancellationToken ct = default);

    /// <summary>Adds a contribution besides SSS, PhilHealth, and Pag-IBIG, or changes who pays it and how it is taxed.</summary>
    Task<ServiceResult<ItemSaved>> SaveContributionAsync(
        string? sessionToken,
        long companyId,
        SaveContributionRequest request,
        DateOnly? expectedStart = null,
        CancellationToken ct = default);

    Task<ServiceResult<DateOnly>> SaveContributionFrequencyAsync(
        string? sessionToken,
        long companyId,
        string itemCode,
        string frequency,
        DateOnly? expectedStart = null,
        CancellationToken ct = default);

    /// <summary>
    /// Contribution and tax rates for one company: its own versions plus the starting rates it falls back to.
    /// Saving only ever affects the given company; the starting rates are never modified.
    /// </summary>
    Task<ServiceResult<GovernmentRatesDto>> GetGovernmentRatesAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    Task<ServiceResult<DateOnly>> SaveContributionRatesAsync(
        string? sessionToken,
        long companyId,
        string type,
        IReadOnlyList<ContributionRateInput> rows,
        DateOnly? expectedStart = null,
        CancellationToken ct = default);

    Task<ServiceResult<DateOnly>> SaveTaxBracketsAsync(
        string? sessionToken,
        long companyId,
        IReadOnlyList<TaxBracketInput> rows,
        DateOnly? expectedStart = null,
        CancellationToken ct = default);

    Task<ServiceResult<IReadOnlyList<HolidayDto>>> ListHolidaysAsync(string? sessionToken, long companyId, int year, CancellationToken ct = default);

    /// <summary>Adds a holiday, or changes it when the date already has one.</summary>
    Task<ServiceResult<bool>> SaveHolidayAsync(
        string? sessionToken,
        long companyId,
        DateOnly date,
        string name,
        HolidayType type,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> DeleteHolidayAsync(string? sessionToken, long companyId, long holidayId, CancellationToken ct = default);

    Task<ServiceResult<IReadOnlyList<ConfigurationHistoryDto>>> GetHistoryAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    /// <summary>Rules for the current cutoff and the ones before it, newest first. periodStart begins at an earlier cutoff.</summary>
    Task<ServiceResult<IReadOnlyList<PayrollRules>>> GetPayrollRulesAsync(
        string? sessionToken,
        long companyId,
        int periodCount = 1,
        DateOnly? periodStart = null,
        CancellationToken ct = default);
}

/// <summary>
/// Company-scoped payroll configuration, including contribution and tax rates. Every change is dated and audited;
/// a cutoff always uses the values in effect on its first day.
/// </summary>
public sealed class PayrollConfigurationService : IPayrollConfigurationService
{
    public const string AuditModuleConfig = "CONFIG";

    private const int HistoryLimit = 200;

    private static readonly string[] Frequencies = ["EVERY_PERIOD", "FIRST_CUTOFF", "SECOND_CUTOFF"];
    private static readonly string[] CalcMethods = ["FIXED", "PERCENT_BASIC"];
    private static readonly string[] Eligibilities = ["ALL", "SELECTED"];
    private static readonly string[] ContributionTypes = DeductionTypes.Contributions;

    /// <summary>Built-in deductions whose cutoff can be chosen.</summary>
    private static readonly string[] ScheduledDeductions = [.. PayrollItemCodes.Contributions, PayrollItemCodes.Tax];

    private readonly IAuthorizationService _authorizationService;
    private readonly Func<PayrollDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;

    public PayrollConfigurationService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null,
        TimeProvider? timeProvider = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    private DateOnly Today => DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

    public async Task<ServiceResult<CompanySettingsDto>> GetSettingsAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<CompanySettingsDto>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        RuleStarts starts = await RuleStarts.LoadAsync(db, companyId, history, Today, ct);
        SettingsSnapshot current = history.At(Today);
        List<PayrollSettingEntity> later = await db.PayrollSettings
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.EffectiveFrom > Today)
            .OrderBy(s => s.EffectiveFrom)
            .ToListAsync(ct);

        var settings = PayrollSettingCatalog.All.Select(def =>
        {
            DateOnly start = starts.For(def.Key);
            PayrollSettingEntity? next = later.FirstOrDefault(u => u.SettingKey == def.Key && u.EffectiveFrom > start);
            return new SettingDto(
                def,
                history.At(start)[def.Key],
                start,
                current[def.Key],
                next is null ? null : history.At(next.EffectiveFrom)[def.Key],
                next?.EffectiveFrom);
        }).ToList();

        return ServiceResult<CompanySettingsDto>.Ok(new CompanySettingsDto(starts, settings), auth);
    }

    public Task<ServiceResult<IReadOnlyDictionary<string, DateOnly>>> SaveSettingsAsync(
        string? sessionToken,
        long companyId,
        SettingSection section,
        IReadOnlyDictionary<string, decimal> values,
        RuleStarts? expectedStarts = null,
        CancellationToken ct = default)
    {
        string? invalid = null;
        foreach (var (key, value) in values)
        {
            SettingDefinition? def = PayrollSettingCatalog.All.FirstOrDefault(d => d.Key == key && d.Section == section);
            if (def is null)
            {
                invalid = $"Unknown setting '{key}'.";
                break;
            }
            if (value < def.Min || value > def.Max || (def.WholeNumber && value != Math.Truncate(value)))
            {
                string kind = def.WholeNumber ? "a whole number" : "a number";
                invalid = $"{def.Label} must be {kind} from {def.Min:0.##} to {def.Max:0.##}.";
                break;
            }
        }

        return ChangeRulesAsync<IReadOnlyDictionary<string, DateOnly>>(sessionToken, companyId, invalid, async (db, auth, history, starts, now) =>
        {
            if (expectedStarts is not null && values.Keys.FirstOrDefault(k => expectedStarts.For(k) != starts.For(k)) is { } moved)
            {
                return StartMoved<IReadOnlyDictionary<string, DateOnly>>(starts.For(moved));
            }

            List<string> keys = values.Keys.ToList();
            List<PayrollSettingEntity> rows = await db.PayrollSettings
                .Where(s => s.CompanyId == companyId && keys.Contains(s.SettingKey))
                .ToListAsync(ct);

            var saved = new Dictionary<string, DateOnly>();
            foreach (var group in values.GroupBy(v => starts.For(v.Key)))
            {
                DateOnly start = group.Key;
                SettingsSnapshot before = history.At(start);
                var oldValues = new Dictionary<string, object?>();
                var newValues = new Dictionary<string, object?>();
                var replaced = new List<object>();
                foreach (var (key, value) in group)
                {
                    List<PayrollSettingEntity> chain = rows.Where(r => r.SettingKey == key).ToList();
                    List<PayrollSettingEntity> later = chain.Where(r => r.EffectiveFrom > start).ToList();
                    if (before[key] == value && later.Count == 0)
                    {
                        continue;
                    }

                    // What the user sees on the form is what applies from now on, so changes dated later are dropped.
                    db.PayrollSettings.RemoveRange(later);
                    replaced.AddRange(later.Select(r => new { key, value = r.SettingValue, effective_from = r.EffectiveFrom }));
                    foreach (PayrollSettingEntity earlier in chain.Where(r => r.EffectiveFrom < start && (r.EffectiveTo is null || r.EffectiveTo >= start)))
                    {
                        earlier.EffectiveTo = start.AddDays(-1);
                        earlier.UpdatedAt = now;
                    }

                    PayrollSettingEntity? row = chain.FirstOrDefault(r => r.EffectiveFrom == start);
                    if (row is null)
                    {
                        row = new PayrollSettingEntity
                        {
                            CompanyId = companyId,
                            SettingKey = key,
                            Description = PayrollSettingCatalog.Get(key).Label,
                            EffectiveFrom = start,
                            CreatedAt = now
                        };
                        db.PayrollSettings.Add(row);
                    }
                    row.SettingValue = value.ToString(CultureInfo.InvariantCulture);
                    row.EffectiveTo = null;
                    row.UpdatedAt = now;

                    saved[key] = start;
                    oldValues[key] = before[key];
                    newValues[key] = value;
                }

                if (newValues.Count > 0)
                {
                    AddAudit(db, auth, companyId, "UPDATE", "payroll_settings", null,
                        WithReplaced(oldValues, replaced), WithEffectiveDate(newValues, start), now);
                }
            }
            return ServiceResult<IReadOnlyDictionary<string, DateOnly>>.Ok(saved, auth);
        }, ct);
    }

    public async Task<ServiceResult<CompanyItemsDto>> ListItemsAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<CompanyItemsDto>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        RuleStarts starts = await RuleStarts.LoadAsync(db, companyId, history, Today, ct);
        List<PayrollItemRuleEntity> rules = await LoadRulesAsync(db, companyId, ct);

        List<PayrollItemDto> all = rules
            .Where(r => r.ItemType.CompanyId == companyId)
            .GroupBy(r => r.ItemTypeId)
            .Select(g =>
            {
                // Show the version a save would replace, else the next one, else the last one it had.
                PayrollItemRuleEntity rule = g.FirstOrDefault(r => IsEffective(r, starts.Cutoff))
                    ?? g.Where(r => r.EffectiveFrom > starts.Cutoff).MinBy(r => r.EffectiveFrom)
                    ?? g.MaxBy(r => r.EffectiveFrom)!;
                bool activeNow = g.Any(r => IsEffective(r, Today));
                string status = !activeNow ? (rule.EffectiveFrom > Today ? "Scheduled" : "Ended")
                    : g.Any(r => r.EffectiveFrom > Today) ? "Change scheduled"
                    : "Active";
                return new PayrollItemDto(
                    g.Key,
                    rule.ItemType.ItemName,
                    rule.ItemType.Category == "EARNING",
                    rule.Frequency,
                    rule.CalcMethod,
                    rule.Amount,
                    rule.Eligibility,
                    rule.IsTaxable,
                    rule.EffectiveFrom,
                    rule.EffectiveTo,
                    rule.Employees.Select(e => e.EmployeeId).ToList(),
                    status);
            })
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<PayrollItemTypeEntity> contributionTypes = await db.PayrollItemTypes
            .AsNoTracking()
            .Where(t => t.CompanyId == null && ScheduledDeductions.Contains(t.ItemCode))
            .ToListAsync(ct);
        List<ContributionFrequencyDto> frequencies = ScheduledDeductions
            .Select(code => contributionTypes.FirstOrDefault(t => t.ItemCode == code))
            .OfType<PayrollItemTypeEntity>()
            .Select(t => new ContributionFrequencyDto(
                t.ItemCode,
                t.ItemName,
                FrequencyOn(t, starts.Month),
                FrequencyOn(t, Today)))
            .ToList();
        string FrequencyOn(PayrollItemTypeEntity type, DateOnly date) =>
            rules.FirstOrDefault(r => r.ItemTypeId == type.ItemTypeId && IsEffective(r, date))?.Frequency ?? type.Frequency;

        Dictionary<long, PayrollItemTypeEntity> ownTypes = rules
            .Where(r => r.ItemType.CompanyId == companyId)
            .GroupBy(r => r.ItemTypeId)
            .ToDictionary(g => g.Key, g => g.First().ItemType);
        List<PayrollItemDto> contributions = all.Where(i => i.CalcMethod == CompanyItemRule.RateTable).ToList();
        frequencies.AddRange(contributions.Select(c => new ContributionFrequencyDto(
            ownTypes[c.ItemTypeId].ItemCode,
            c.Name,
            FrequencyOn(ownTypes[c.ItemTypeId], starts.Month),
            FrequencyOn(ownTypes[c.ItemTypeId], Today))));

        return ServiceResult<CompanyItemsDto>.Ok(
            new CompanyItemsDto(
                starts,
                all.Except(contributions).ToList(),
                frequencies,
                contributions.Select(c => new CompanyContributionDto(
                    c.ItemTypeId, ownTypes[c.ItemTypeId].ItemCode, c.Name, c.Eligibility, !c.IsTaxable, c.EmployeeIds, c.Status)).ToList()),
            auth);
    }

    public Task<ServiceResult<ItemSaved>> SaveItemAsync(
        string? sessionToken,
        long companyId,
        SaveItemRequest request,
        DateOnly? expectedStart = null,
        CancellationToken ct = default)
    {
        string name = (request.Name ?? string.Empty).Trim();
        List<long> employeeIds = request.Eligibility == "SELECTED" ? request.EmployeeIds.Distinct().ToList() : [];
        string? invalid =
            name.Length is 0 or > 100 ? "Name is required and must be 100 characters or fewer."
            : !Frequencies.Contains(request.Frequency)
                || !CalcMethods.Contains(request.CalcMethod)
                || !Eligibilities.Contains(request.Eligibility) ? "Choose a valid schedule, computation, and eligibility."
            : request.Amount is <= 0m or > 10_000_000m ? "Amount must be greater than zero."
            : request.CalcMethod == "PERCENT_BASIC" && request.Amount > 1m ? "A percentage cannot be more than 100% of basic pay."
            : request.Eligibility == "SELECTED" && employeeIds.Count == 0 ? "Select at least one employee."
            : null;

        return ChangeRulesAsync<ItemSaved>(sessionToken, companyId, invalid, async (db, auth, _, starts, now) =>
        {
            DateOnly start = starts.Cutoff;
            if (expectedStart is { } shown && shown != start)
            {
                return StartMoved<ItemSaved>(start);
            }
            if (request.EffectiveTo < start)
            {
                return Invalid<ItemSaved>($"The end date cannot be before {DateText(start)}, the day this change starts.");
            }

            if (!await AllWorkHereAsync(db, companyId, employeeIds, ct))
            {
                return Invalid<ItemSaved>(NotInCompany);
            }

            // Only this company's own types can match, so another company's category can never be read or edited here.
            PayrollItemTypeEntity? type = null;
            if (request.ItemTypeId is { } requestedId)
            {
                type = await db.PayrollItemTypes.FirstOrDefaultAsync(t => t.ItemTypeId == requestedId && t.CompanyId == companyId, ct);
                if (type is null)
                {
                    return ServiceResult<ItemSaved>.Fail(ServiceErrorCode.NotFound, "This category was not found in the active company.");
                }
                if (await IsCompanyContributionAsync(db, companyId, type.ItemCode, ct))
                {
                    return Invalid<ItemSaved>("This is a contribution. Change it in Contributions.");
                }
            }

            long currentTypeId = type?.ItemTypeId ?? 0;
            if (await IsNameUsedAsync(db, companyId, name, currentTypeId, ct))
            {
                return ServiceResult<ItemSaved>.Fail(ServiceErrorCode.Conflict, $"'{name}' already exists in this company.");
            }

            bool isNew = type is null;
            string? oldName = type?.ItemName;
            if (type is null)
            {
                type = new PayrollItemTypeEntity
                {
                    CompanyId = companyId,
                    ItemCode = $"C{companyId}_{Guid.NewGuid():N}",
                    Category = request.IsEarning ? "EARNING" : "DEDUCTION",
                    CreatedAt = now
                };
                db.PayrollItemTypes.Add(type);
            }
            type.ItemName = name;
            type.Frequency = request.Frequency;
            type.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            var rule = new PayrollItemRuleEntity
            {
                CompanyId = companyId,
                ItemTypeId = type.ItemTypeId,
                Frequency = request.Frequency,
                CalcMethod = request.CalcMethod,
                Amount = request.Amount,
                Eligibility = request.Eligibility,
                IsTaxable = !request.IsEarning || request.IsTaxable,
                EffectiveFrom = start,
                EffectiveTo = request.EffectiveTo,
                CreatedAt = now,
                UpdatedAt = now,
                Employees = employeeIds.Select(id => new PayrollItemRuleEmployeeEntity { EmployeeId = id }).ToList()
            };
            var (previous, later) = await ReplaceRuleAsync(db, rule, now, ct);
            Dictionary<string, object?>? old = previous is null && later.Count == 0
                ? null
                : WithReplaced(
                    previous is null ? [] : Describe(previous, oldName ?? name),
                    later.Select(r => (object)Describe(r, oldName ?? name)).ToList());

            AddAudit(db, auth, companyId, isNew ? "CREATE" : "UPDATE", "payroll_item_rules", type.ItemTypeId, old, Describe(rule, name), now);
            return ServiceResult<ItemSaved>.Ok(new ItemSaved(type.ItemTypeId, start), auth);
        }, ct);
    }

    public Task<ServiceResult<ItemSaved>> SaveContributionAsync(
        string? sessionToken,
        long companyId,
        SaveContributionRequest request,
        DateOnly? expectedStart = null,
        CancellationToken ct = default)
    {
        string name = (request.Name ?? string.Empty).Trim();
        List<long> employeeIds = request.Eligibility == "SELECTED" ? request.EmployeeIds.Distinct().ToList() : [];
        string? invalid =
            name.Length is 0 or > 80 ? "Name is required and must be 80 characters or fewer."
            : ContributionTypes.Any(t => DeductionTypes.Label(t).Equals(name, StringComparison.OrdinalIgnoreCase)) ? $"'{name}' already exists in this company."
            : !Frequencies.Contains(request.Frequency) || !Eligibilities.Contains(request.Eligibility) ? "Choose a valid schedule and eligibility."
            : request.Eligibility == "SELECTED" && employeeIds.Count == 0 ? "Select at least one employee."
            : request.ItemTypeId is not null ? null
            : request.FirstRate is not { } rate ? "Enter the employee and employer shares."
            : rate.EmployeeShare == 0m && rate.EmployerShare == 0m ? "Enter an employee or employer share greater than zero."
            : CheckRates([rate]);

        return ChangeRulesAsync<ItemSaved>(sessionToken, companyId, invalid, async (db, auth, _, starts, now) =>
        {
            DateOnly start = starts.Cutoff;
            if (expectedStart is { } shown && shown != start)
            {
                return StartMoved<ItemSaved>(start);
            }
            if (!await AllWorkHereAsync(db, companyId, employeeIds, ct))
            {
                return Invalid<ItemSaved>(NotInCompany);
            }

            PayrollItemTypeEntity? type = null;
            if (request.ItemTypeId is { } id)
            {
                type = await db.PayrollItemTypes.FirstOrDefaultAsync(t => t.ItemTypeId == id && t.CompanyId == companyId, ct);
                if (type is null || !await IsCompanyContributionAsync(db, companyId, type.ItemCode, ct))
                {
                    return ServiceResult<ItemSaved>.Fail(ServiceErrorCode.NotFound, "This contribution was not found in the active company.");
                }
            }
            if (await IsNameUsedAsync(db, companyId, name, type?.ItemTypeId ?? 0, ct))
            {
                return ServiceResult<ItemSaved>.Fail(ServiceErrorCode.Conflict, $"'{name}' already exists in this company.");
            }

            bool isNew = type is null;
            string? oldName = type?.ItemName;
            PayrollItemTypeEntity? employerType = null;
            if (type is null)
            {
                type = new PayrollItemTypeEntity
                {
                    CompanyId = companyId,
                    ItemCode = $"C{companyId}_{Guid.NewGuid():N}",
                    Category = "DEDUCTION",
                    Frequency = request.Frequency,
                    CreatedAt = now
                };
                // Payroll saves the employer's share as its own line, and that line must belong to this company too.
                employerType = new PayrollItemTypeEntity
                {
                    CompanyId = companyId,
                    ItemCode = PayrollItemCodes.EmployerShareOf(type.ItemCode),
                    Category = "EMPLOYER_CONTRIBUTION",
                    CreatedAt = now
                };
                db.PayrollItemTypes.AddRange(type, employerType);
                db.ContributionRates.Add(new ContributionRateEntity
                {
                    CompanyId = companyId,
                    ContributionType = type.ItemCode,
                    SalaryFrom = 0m,
                    RateType = request.FirstRate!.RateType,
                    EmployeeShare = request.FirstRate.EmployeeShare,
                    EmployerShare = request.FirstRate.EmployerShare,
                    EffectiveFrom = start,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
            else
            {
                string employerCode = PayrollItemCodes.EmployerShareOf(type.ItemCode);
                employerType = await db.PayrollItemTypes.FirstOrDefaultAsync(t => t.ItemCode == employerCode && t.CompanyId == companyId, ct);
            }
            type.ItemName = name;
            type.UpdatedAt = now;
            if (employerType is not null)
            {
                employerType.ItemName = $"{name} (employer)";
                employerType.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);

            PayrollItemRuleEntity NewRule(string frequency, DateOnly from, DateOnly? to) => new()
            {
                CompanyId = companyId,
                ItemTypeId = type.ItemTypeId,
                Frequency = frequency,
                CalcMethod = CompanyItemRule.RateTable,
                Eligibility = request.Eligibility,
                IsTaxable = !request.IsBeforeTax,
                EffectiveFrom = from,
                EffectiveTo = to,
                CreatedAt = now,
                UpdatedAt = now,
                Employees = employeeIds.Select(e => new PayrollItemRuleEmployeeEntity { EmployeeId = e }).ToList()
            };

            // A schedule change already dated for a later month stays; only who pays and the tax treatment change here.
            List<PayrollItemRuleEntity> versions = await db.PayrollItemRules
                .AsNoTracking()
                .Where(r => r.CompanyId == companyId && r.ItemTypeId == type.ItemTypeId)
                .OrderBy(r => r.EffectiveFrom)
                .ToListAsync(ct);
            List<PayrollItemRuleEntity> upcoming = versions.Where(r => r.EffectiveFrom > start).ToList();
            PayrollItemRuleEntity rule = NewRule(
                versions.LastOrDefault(r => r.EffectiveFrom <= start)?.Frequency ?? upcoming.FirstOrDefault()?.Frequency ?? request.Frequency,
                start,
                upcoming.Count > 0 ? upcoming[0].EffectiveFrom.AddDays(-1) : null);
            var (previous, _) = await ReplaceRuleAsync(db, rule, now, ct);
            db.PayrollItemRules.AddRange(upcoming.Select(r => NewRule(r.Frequency, r.EffectiveFrom, r.EffectiveTo)));

            Dictionary<string, object?> after = Describe(rule, name);
            if (isNew)
            {
                after["rows"] = new[] { request.FirstRate };
            }
            AddAudit(db, auth, companyId, isNew ? "CREATE" : "UPDATE", "payroll_item_rules", type.ItemTypeId,
                previous is null ? null : Describe(previous, oldName ?? name), after, now);
            return ServiceResult<ItemSaved>.Ok(new ItemSaved(type.ItemTypeId, start), auth);
        }, ct);
    }

    private const string NotInCompany = "One or more selected employees do not belong to this company.";

    private static async Task<bool> AllWorkHereAsync(PayrollDbContext db, long companyId, List<long> employeeIds, CancellationToken ct) =>
        employeeIds.Count == 0 || employeeIds.Count == await db.Employees.CountAsync(
            e => employeeIds.Contains(e.EmployeeId)
                && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId)
                && e.Role == AuthRepository.RoleEmployee,
            ct);

    private static Task<bool> IsNameUsedAsync(PayrollDbContext db, long companyId, string name, long exceptTypeId, CancellationToken ct) =>
        db.PayrollItemTypes.AnyAsync(
            t => t.ItemTypeId != exceptTypeId
                && (t.CompanyId == companyId || t.CompanyId == null)
                && t.ItemName.ToLower() == name.ToLower(),
            ct);

    private static Task<bool> IsCompanyContributionAsync(PayrollDbContext db, long companyId, string code, CancellationToken ct) =>
        db.PayrollItemRules.AnyAsync(
            r => r.CompanyId == companyId
                && r.ItemType.CompanyId == companyId
                && r.ItemType.ItemCode == code
                && r.CalcMethod == CompanyItemRule.RateTable,
            ct);

    public async Task<ServiceResult<bool>> StopItemAsync(
        string? sessionToken,
        long companyId,
        long itemTypeId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        PayrollItemTypeEntity? type = await db.PayrollItemTypes
            .FirstOrDefaultAsync(t => t.ItemTypeId == itemTypeId && t.CompanyId == companyId, ct);
        if (type is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "This category was not found in the active company.");
        }

        // The current cutoff keeps the item; it stops from the next one.
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        DateOnly lastDay = PaySchedule.ForDate(Today, history).End;
        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<PayrollItemRuleEntity> rules = await db.PayrollItemRules
            .Where(r => r.CompanyId == companyId && r.ItemTypeId == itemTypeId)
            .ToListAsync(ct);
        db.PayrollItemRules.RemoveRange(rules.Where(r => r.EffectiveFrom > lastDay));
        foreach (PayrollItemRuleEntity rule in rules.Where(r => r.EffectiveFrom <= lastDay && (r.EffectiveTo is null || r.EffectiveTo > lastDay)))
        {
            rule.EffectiveTo = lastDay;
            rule.UpdatedAt = now;
        }
        if (rules.All(r => r.EffectiveFrom > lastDay))
        {
            // It never took effect, so nothing in the past needs it and the name can be used again.
            db.PayrollItemTypes.Remove(type);
            string employerCode = PayrollItemCodes.EmployerShareOf(type.ItemCode);
            db.PayrollItemTypes.RemoveRange(await db.PayrollItemTypes
                .Where(t => t.CompanyId == companyId && t.ItemCode == employerCode).ToListAsync(ct));
            db.ContributionRates.RemoveRange(await db.ContributionRates
                .Where(r => r.CompanyId == companyId && r.ContributionType == type.ItemCode).ToListAsync(ct));
        }

        AddAudit(
            db,
            auth,
            companyId,
            "DEACTIVATE",
            "payroll_item_rules",
            itemTypeId,
            null,
            new Dictionary<string, object?> { ["name"] = type.ItemName, ["last_day"] = lastDay },
            now);
        await db.SaveChangesAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
    }

    public Task<ServiceResult<DateOnly>> SaveContributionFrequencyAsync(
        string? sessionToken,
        long companyId,
        string itemCode,
        string frequency,
        DateOnly? expectedStart = null,
        CancellationToken ct = default)
    {
        // Tax on the first cutoff only is not offered: the month's pay is not known yet.
        string? invalid = itemCode == PayrollItemCodes.Tax
            ? frequency is "EVERY_PERIOD" or "SECOND_CUTOFF" ? null : "Withholding tax can be deducted every payroll or on the second cutoff only."
            : Frequencies.Contains(frequency) ? null
            : "Choose a valid contribution and schedule.";
        bool builtIn = ScheduledDeductions.Contains(itemCode);
        return ChangeRulesAsync<DateOnly>(sessionToken, companyId, invalid, async (db, auth, _, starts, now) =>
        {
            // On the 1st of a month, so a month is never deducted twice or skipped.
            DateOnly start = starts.Month;
            if (expectedStart is { } shown && shown != start)
            {
                return StartMoved<DateOnly>(start);
            }

            PayrollItemTypeEntity? type = await db.PayrollItemTypes
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.ItemCode == itemCode && t.CompanyId == (builtIn ? null : companyId), ct);
            // A company contribution also keeps who pays it and its tax treatment in the rule, so those are carried over.
            PayrollItemRuleEntity? own = builtIn || type is null ? null : await db.PayrollItemRules
                .AsNoTracking()
                .Include(r => r.Employees)
                .Where(r => r.CompanyId == companyId && r.ItemTypeId == type.ItemTypeId && r.CalcMethod == CompanyItemRule.RateTable)
                .OrderByDescending(r => r.EffectiveFrom)
                .FirstOrDefaultAsync(ct);
            if (type is null || (!builtIn && own is null))
            {
                return ServiceResult<DateOnly>.Fail(ServiceErrorCode.NotFound, "This contribution was not found in the active company.");
            }
            if (own?.EffectiveTo is not null)
            {
                return Invalid<DateOnly>($"{type.ItemName} was stopped. Edit it to start it again first.");
            }

            var rule = new PayrollItemRuleEntity
            {
                CompanyId = companyId,
                ItemTypeId = type.ItemTypeId,
                Frequency = frequency,
                CalcMethod = own?.CalcMethod ?? "FIXED",
                Eligibility = own?.Eligibility ?? "ALL",
                IsTaxable = own?.IsTaxable ?? true,
                Employees = own?.Employees.Select(e => new PayrollItemRuleEmployeeEntity { EmployeeId = e.EmployeeId }).ToList() ?? [],
                EffectiveFrom = start,
                CreatedAt = now,
                UpdatedAt = now
            };
            var (previous, later) = await ReplaceRuleAsync(db, rule, now, ct);
            AddAudit(
                db,
                auth,
                companyId,
                "UPDATE",
                "payroll_item_rules",
                type.ItemTypeId,
                WithReplaced(
                    new Dictionary<string, object?> { ["name"] = type.ItemName, ["frequency"] = previous?.Frequency ?? type.Frequency },
                    later.Select(r => (object)new { frequency = r.Frequency, effective_from = r.EffectiveFrom }).ToList()),
                WithEffectiveDate(new Dictionary<string, object?> { ["name"] = type.ItemName, ["frequency"] = frequency }, start),
                now);
            return ServiceResult<DateOnly>.Ok(start, auth);
        }, ct);
    }

    public async Task<ServiceResult<GovernmentRatesDto>> GetGovernmentRatesAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<GovernmentRatesDto>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        List<ContributionRateEntity> rates = await ContributionRatesFor(db, companyId).AsNoTracking().ToListAsync(ct);
        List<TaxBracketEntity> brackets = await TaxBracketsFor(db, companyId).AsNoTracking().ToListAsync(ct);
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);

        return ServiceResult<GovernmentRatesDto>.Ok(
            new GovernmentRatesDto(
                await RuleStarts.LoadAsync(db, companyId, history, Today, ct),
                rates.GroupBy(r => (r.ContributionType, r.EffectiveFrom, IsDefault: r.CompanyId is null))
                    .OrderByDescending(g => g.Key.EffectiveFrom)
                    .Select(g => new ContributionRateVersion(
                        g.Key.ContributionType,
                        g.Key.EffectiveFrom,
                        g.Key.IsDefault,
                        g.OrderBy(r => r.SalaryFrom)
                            .Select(r => new ContributionRateInput(r.SalaryFrom, r.RateType, r.EmployeeShare, r.EmployerShare))
                            .ToList()))
                    .ToList(),
                brackets.GroupBy(b => (b.EffectiveFrom, IsDefault: b.CompanyId is null))
                    .OrderByDescending(g => g.Key.EffectiveFrom)
                    .Select(g => new TaxBracketVersion(
                        g.Key.EffectiveFrom,
                        g.Key.IsDefault,
                        g.OrderBy(b => b.BracketFrom).Select(b => new TaxBracketInput(b.BracketFrom, b.BaseTax, b.Rate)).ToList()))
                    .ToList()),
            auth);
    }

    public Task<ServiceResult<DateOnly>> SaveContributionRatesAsync(
        string? sessionToken,
        long companyId,
        string type,
        IReadOnlyList<ContributionRateInput> rows,
        DateOnly? expectedStart = null,
        CancellationToken ct = default)
    {
        string? invalid =
            string.IsNullOrWhiteSpace(type) ? "Choose a contribution." : CheckRates(rows);

        return ChangeRulesAsync<DateOnly>(sessionToken, companyId, invalid, async (db, auth, _, starts, now) =>
        {
            DateOnly start = starts.Cutoff;
            if (expectedStart is { } shown && shown != start)
            {
                return StartMoved<DateOnly>(start);
            }

            string label = DeductionTypes.Label(type);
            if (!ContributionTypes.Contains(type))
            {
                if (!await IsCompanyContributionAsync(db, companyId, type, ct))
                {
                    return ServiceResult<DateOnly>.Fail(ServiceErrorCode.NotFound, "This contribution was not found in the active company.");
                }
                label = await db.PayrollItemTypes.Where(t => t.ItemCode == type).Select(t => t.ItemName).SingleAsync(ct);
            }

            List<ContributionRateEntity> all = await ContributionRatesFor(db, companyId).Where(r => r.ContributionType == type).ToListAsync(ct);
            List<ContributionRateEntity> existing = all.Where(r => r.CompanyId == companyId).ToList();
            static List<ContributionRateInput> Inputs(IEnumerable<ContributionRateEntity> source) => source
                .OrderBy(r => r.SalaryFrom)
                .Select(r => new ContributionRateInput(r.SalaryFrom, r.RateType, r.EmployeeShare, r.EmployerShare))
                .ToList();
            List<ContributionRateInput> old = Inputs(RatesOn(all, start));
            List<object> later = existing.Where(r => r.EffectiveFrom > start)
                .GroupBy(r => r.EffectiveFrom)
                .Select(g => (object)new { effective_from = g.Key, rows = Inputs(g) })
                .ToList();

            db.ContributionRates.RemoveRange(existing.Where(r => r.EffectiveFrom >= start));
            foreach (ContributionRateEntity row in existing.Where(r => r.EffectiveFrom < start && (r.EffectiveTo is null || r.EffectiveTo >= start)))
            {
                row.EffectiveTo = start.AddDays(-1);
                row.UpdatedAt = now;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                db.ContributionRates.Add(new ContributionRateEntity
                {
                    CompanyId = companyId,
                    ContributionType = type,
                    SalaryFrom = rows[i].SalaryFrom,
                    SalaryTo = i + 1 < rows.Count ? rows[i + 1].SalaryFrom - 0.01m : null,
                    RateType = rows[i].RateType,
                    EmployeeShare = rows[i].EmployeeShare,
                    EmployerShare = rows[i].EmployerShare,
                    EffectiveFrom = start,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }

            AddAudit(db, auth, companyId, "UPDATE", "contribution_rates", null,
                WithReplaced(new Dictionary<string, object?> { ["type"] = label, ["rows"] = old }, later),
                WithEffectiveDate(new Dictionary<string, object?> { ["type"] = label, ["rows"] = rows }, start),
                now);
            return ServiceResult<DateOnly>.Ok(start, auth);
        }, ct);
    }

    public Task<ServiceResult<DateOnly>> SaveTaxBracketsAsync(
        string? sessionToken,
        long companyId,
        IReadOnlyList<TaxBracketInput> rows,
        DateOnly? expectedStart = null,
        CancellationToken ct = default)
    {
        string? invalid =
            CheckRowStarts(rows.Select(r => r.BracketFrom).ToList()) is { } error ? error
            : rows.Any(r => r.BaseTax < 0m || r.Rate is < 0m or > 1m) ? "Base tax cannot be negative and the rate must be from 0% to 100%."
            : null;

        return ChangeRulesAsync<DateOnly>(sessionToken, companyId, invalid, async (db, auth, _, starts, now) =>
        {
            DateOnly start = starts.Cutoff;
            if (expectedStart is { } shown && shown != start)
            {
                return StartMoved<DateOnly>(start);
            }

            List<TaxBracketEntity> all = await TaxBracketsFor(db, companyId).ToListAsync(ct);
            List<TaxBracketEntity> existing = all.Where(b => b.CompanyId == companyId).ToList();
            static List<TaxBracketInput> Inputs(IEnumerable<TaxBracketEntity> source) => source
                .OrderBy(b => b.BracketFrom)
                .Select(b => new TaxBracketInput(b.BracketFrom, b.BaseTax, b.Rate))
                .ToList();
            List<TaxBracketInput> old = Inputs(BracketsOn(all, start));
            List<object> later = existing.Where(b => b.EffectiveFrom > start)
                .GroupBy(b => b.EffectiveFrom)
                .Select(g => (object)new { effective_from = g.Key, rows = Inputs(g) })
                .ToList();

            db.TaxBrackets.RemoveRange(existing.Where(b => b.EffectiveFrom >= start));
            foreach (TaxBracketEntity row in existing.Where(b => b.EffectiveFrom < start && (b.EffectiveTo is null || b.EffectiveTo >= start)))
            {
                row.EffectiveTo = start.AddDays(-1);
                row.UpdatedAt = now;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                db.TaxBrackets.Add(new TaxBracketEntity
                {
                    CompanyId = companyId,
                    PayBasis = "SEMI_MONTHLY",
                    BracketFrom = rows[i].BracketFrom,
                    BracketTo = i + 1 < rows.Count ? rows[i + 1].BracketFrom - 0.01m : null,
                    BaseTax = rows[i].BaseTax,
                    Rate = rows[i].Rate,
                    EffectiveFrom = start,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }

            AddAudit(db, auth, companyId, "UPDATE", "tax_brackets", null,
                WithReplaced(new Dictionary<string, object?> { ["rows"] = old }, later),
                WithEffectiveDate(new Dictionary<string, object?> { ["rows"] = rows }, start),
                now);
            return ServiceResult<DateOnly>.Ok(start, auth);
        }, ct);
    }

    public async Task<ServiceResult<IReadOnlyList<HolidayDto>>> ListHolidaysAsync(
        string? sessionToken,
        long companyId,
        int year,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<HolidayDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        List<HolidayEntity> rows = await db.Holidays
            .AsNoTracking()
            .Where(h => h.CompanyId == companyId && h.HolidayDate >= from && h.HolidayDate <= to)
            .OrderBy(h => h.HolidayDate)
            .ToListAsync(ct);
        return ServiceResult<IReadOnlyList<HolidayDto>>.Ok(
            rows.Select(h => new HolidayDto(h.HolidayId, h.HolidayDate, h.HolidayName, HolidayTypeOf(h))).ToList(),
            auth);
    }

    public async Task<ServiceResult<bool>> SaveHolidayAsync(
        string? sessionToken,
        long companyId,
        DateOnly date,
        string name,
        HolidayType type,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        name = (name ?? string.Empty).Trim();
        if (name.Length is 0 or > 100)
        {
            return Invalid<bool>("Holiday name is required and must be 100 characters or fewer.");
        }

        await using var db = _contextFactory();
        if (await LockedHolidayErrorAsync(db, companyId, date, ct) is { } error)
        {
            return Invalid<bool>(error);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        HolidayEntity? row = await db.Holidays.FirstOrDefaultAsync(h => h.CompanyId == companyId && h.HolidayDate == date, ct);
        Dictionary<string, object?>? before = row is null ? null : DescribeHoliday(row);
        if (row is null)
        {
            row = new HolidayEntity { CompanyId = companyId, HolidayDate = date, CreatedAt = now };
            db.Holidays.Add(row);
        }
        row.HolidayName = name;
        row.HolidayType = type == HolidayType.Regular ? "REGULAR" : "SPECIAL";
        row.UpdatedAt = now;
        AddAudit(db, auth, companyId, before is null ? "CREATE" : "UPDATE", "holidays", null, before, DescribeHoliday(row), now);
        await db.SaveChangesAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
    }

    public async Task<ServiceResult<bool>> DeleteHolidayAsync(
        string? sessionToken,
        long companyId,
        long holidayId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        HolidayEntity? row = await db.Holidays.FirstOrDefaultAsync(h => h.HolidayId == holidayId && h.CompanyId == companyId, ct);
        if (row is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "This holiday was not found in the active company.");
        }
        if (await LockedHolidayErrorAsync(db, companyId, row.HolidayDate, ct) is { } error)
        {
            return Invalid<bool>(error);
        }

        db.Holidays.Remove(row);
        AddAudit(db, auth, companyId, "DELETE", "holidays", holidayId, DescribeHoliday(row), [], _timeProvider.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
    }

    private static async Task<string?> LockedHolidayErrorAsync(PayrollDbContext db, long companyId, DateOnly date, CancellationToken ct) =>
        (await PayrollPeriodStore.LockedRangesAsync(db, companyId, ct)).Any(l => l.Start <= date && l.End >= date)
            ? "The payroll for this date is already approved. Reopen it to change this holiday."
            : null;

    private static HolidayType HolidayTypeOf(HolidayEntity h) => h.HolidayType == "REGULAR" ? HolidayType.Regular : HolidayType.Special;

    private static Dictionary<string, object?> DescribeHoliday(HolidayEntity h) => new()
    {
        ["date"] = h.HolidayDate,
        ["name"] = h.HolidayName,
        ["type"] = h.HolidayType
    };

    public async Task<ServiceResult<IReadOnlyList<ConfigurationHistoryDto>>> GetHistoryAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<ConfigurationHistoryDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        List<ConfigurationHistoryDto> rows = await db.AuditLogs
            .AsNoTracking()
            .Where(a => a.Module == AuditModuleConfig && a.CompanyId == companyId)
            .OrderByDescending(a => a.AuditId)
            .Take(HistoryLimit)
            .Select(a => new ConfigurationHistoryDto(
                a.CreatedAt,
                a.Employee != null ? a.Employee.EmployeeName : "Deleted user",
                a.Action,
                a.TableName,
                a.OldValues,
                a.NewValues))
            .ToListAsync(ct);
        return ServiceResult<IReadOnlyList<ConfigurationHistoryDto>>.Ok(rows, auth);
    }

    public async Task<ServiceResult<IReadOnlyList<PayrollRules>>> GetPayrollRulesAsync(
        string? sessionToken,
        long companyId,
        int periodCount = 1,
        DateOnly? periodStart = null,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManagePayroll, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<PayrollRules>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        var rules = await LoadPayrollRulesAsync(db, companyId, Today, periodCount, periodStart, ct);
        return rules with { Authorization = auth };
    }

    /// <summary>
    /// The rules as the given context sees them. Approval calls this inside its own transaction, so what it saves cannot
    /// be older than what is in the database.
    /// </summary>
    internal static async Task<ServiceResult<IReadOnlyList<PayrollRules>>> LoadPayrollRulesAsync(
        PayrollDbContext db,
        long companyId,
        DateOnly today,
        int periodCount,
        DateOnly? periodStart,
        CancellationToken ct)
    {
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        if (periodStart is { } start && (start > today || PaySchedule.ForDate(start, history).Start != start))
        {
            return Invalid<IReadOnlyList<PayrollRules>>("This is not a payroll cutoff of the active company.");
        }

        List<PayrollItemRuleEntity> itemRules = await LoadRulesAsync(db, companyId, ct);
        List<ContributionRateEntity> allRates = await ContributionRatesFor(db, companyId).AsNoTracking().ToListAsync(ct);
        List<TaxBracketEntity> allBrackets = await TaxBracketsFor(db, companyId).AsNoTracking().ToListAsync(ct);

        Dictionary<DateOnly, HolidayType> holidays = await db.Holidays
            .AsNoTracking()
            .Where(h => h.CompanyId == companyId)
            .ToDictionaryAsync(h => h.HolidayDate, HolidayTypeOf, ct);
        List<EmployeeDeductionEntity> loans = await db.EmployeeDeductions
            .AsNoTracking()
            .Include(d => d.ItemType)
            .Include(d => d.FirstDeductionPeriod)
            .Include(d => d.Schedules)
                .ThenInclude(s => s.PayrollPeriod)
            .Where(d => d.Status == "ACTIVE" && d.CompanyId == companyId)
            .OrderBy(d => d.DeductionId)
            .ToListAsync(ct);
        var (settings, shared) = await LoadDeductionSettingsAsync(db, companyId, ct);

        var result = new List<PayrollRules>();
        DateOnly date = periodStart ?? today;
        for (int i = 0; i < Math.Clamp(periodCount, 1, 24); i++)
        {
            PayrollPeriod period = PaySchedule.ForDate(date, history);
            DateOnly asOf = period.Start;
            List<ContributionRateEntity> rates = RatesOn(allRates, asOf);
            List<TaxBracketEntity> brackets = BracketsOn(allBrackets, asOf);

            List<string> missing = ContributionTypes.Where(t => rates.All(r => r.ContributionType != t)).ToList();
            missing.AddRange(itemRules
                .Where(r => r.CalcMethod == CompanyItemRule.RateTable && IsEffective(r, asOf) && rates.All(x => x.ContributionType != r.ItemType.ItemCode))
                .Select(r => r.ItemType.ItemName));
            if (brackets.Count == 0)
            {
                missing.Add("withholding tax");
            }
            if (missing.Count > 0)
            {
                // Never compute pay with a silent zero deduction.
                return Invalid<IReadOnlyList<PayrollRules>>(
                    $"No {string.Join(", ", missing)} rates are set for {period.Label}. Add them in Payroll Configuration.");
            }

            List<PayrollItemRuleEntity> effective = itemRules.Where(r => IsEffective(r, asOf)).ToList();
            var rules = new PayrollRules(
                period,
                history.At(asOf),
                rates,
                brackets,
                effective
                    .Where(r => r.ItemType.CompanyId is null)
                    .ToDictionary(r => r.ItemType.ItemCode, r => r.Frequency),
                effective
                    .Where(r => r.ItemType.CompanyId == companyId)
                    .OrderBy(r => r.ItemType.ItemName, StringComparer.OrdinalIgnoreCase)
                    .Select(r => new CompanyItemRule(
                        r.ItemType.ItemCode,
                        r.ItemType.ItemName,
                        r.ItemType.Category == "EARNING",
                        r.Frequency,
                        r.CalcMethod,
                        r.Amount,
                        r.Eligibility,
                        r.IsTaxable,
                        r.Employees.Select(e => e.EmployeeId).ToHashSet()))
                    .ToList())
            {
                Holidays = holidays,
                Loans = loans.Select(d => InstallmentFor(d, period)).OfType<LoanInstallment>().ToList(),
                DeductionSettings = settings,
                SharedContributions = shared
            };
            result.Add(rules.IsTaxOnSecondCutoff
                ? rules with { OtherCutoff = await LoadOtherCutoffAsync(db, companyId, period, history, ct) }
                : rules);
            date = period.Start.AddDays(-1);
        }

        return ServiceResult<IReadOnlyList<PayrollRules>>.Ok(result);
    }

    /// <summary>This company's settings per employee, and the contributions another active company of theirs deducts as well.</summary>
    private static async Task<(
        IReadOnlyDictionary<long, IReadOnlyDictionary<string, DeductionSetting>> Settings,
        IReadOnlyDictionary<long, IReadOnlyList<string>> Shared)> LoadDeductionSettingsAsync(PayrollDbContext db, long companyId, CancellationToken ct)
    {
        var rows = await db.EmployeeDeductionSettings
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .Select(s => new { s.EmployeeId, s.DeductionType, s.Mode, s.CustomAmount })
            .ToListAsync(ct);
        var elsewhere = await EnrolledContributions(db)
            .Where(s => s.CompanyId != companyId && s.Employee.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
            .Select(s => new { s.EmployeeId, s.DeductionType })
            .Distinct()
            .ToListAsync(ct);

        Dictionary<long, IReadOnlyDictionary<string, DeductionSetting>> settings = rows
            .GroupBy(r => r.EmployeeId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyDictionary<string, DeductionSetting>)g.ToDictionary(r => r.DeductionType, r => new DeductionSetting(r.Mode, r.CustomAmount)));
        Dictionary<long, IReadOnlyList<string>> shared = elsewhere
            .Where(e => settings.TryGetValue(e.EmployeeId, out var own) && own.GetValueOrDefault(e.DeductionType) is { IsEnrolled: true })
            .GroupBy(e => e.EmployeeId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<string>)DeductionTypes.Contributions.Where(t => g.Any(e => e.DeductionType == t)).ToList());
        return (settings, shared);
    }

    /// <summary>SSS, PhilHealth, and Pag-IBIG settings that are deducted now: the company is active and the employee still works there.</summary>
    internal static IQueryable<EmployeeDeductionSettingEntity> EnrolledContributions(PayrollDbContext db) =>
        db.EmployeeDeductionSettings
            .AsNoTracking()
            .Where(s => s.DeductionType != DeductionTypes.Tax
                && s.Mode != DeductionModes.NotEnrolled
                && s.Company.IsActive
                && s.Employee.EmployeeCompanies.Any(ec => ec.CompanyId == s.CompanyId));

    private static async Task<OtherCutoff> LoadOtherCutoffAsync(
        PayrollDbContext db,
        long companyId,
        PayrollPeriod period,
        SettingHistory history,
        CancellationToken ct)
    {
        PayrollPeriod other = PaySchedule.ForDate(period.Cutoff == 2 ? period.Start.AddDays(-1) : period.End.AddDays(1), history);
        var payroll = await db.Payrolls
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId
                && p.PayrollPeriod.PeriodYear == other.Start.Year
                && p.PayrollPeriod.PeriodMonth == other.Start.Month
                && p.PayrollPeriod.Cutoff == other.Cutoff)
            .Select(p => new { p.PayrollId, p.Status })
            .FirstOrDefaultAsync(ct);
        if (payroll is not null && PayrollPeriodStore.LockedStatuses.Contains(payroll.Status))
        {
            List<CutoffTaxable> taxable = await db.PayrollDetails
                .AsNoTracking()
                .Where(d => d.PayrollId == payroll.PayrollId)
                .OrderBy(d => d.Employee.EmployeeName)
                .Select(d => new CutoffTaxable(d.EmployeeId, d.Employee.EmployeeCode, d.Employee.EmployeeName, d.TaxableIncome))
                .ToListAsync(ct);
            return new OtherCutoff(other, payroll.Status == "DISTRIBUTED" ? OtherCutoffState.Released : OtherCutoffState.Approved, taxable);
        }

        bool started = payroll is not null || await db.AttendanceRecords.AnyAsync(
            a => a.CompanyId == companyId && a.AttendanceDate >= other.Start && a.AttendanceDate <= other.End, ct);
        return new OtherCutoff(other, started ? OtherCutoffState.Open : OtherCutoffState.NothingRecorded, []);
    }

    /// <summary>Whether a cutoff's month takes all of its tax on the second cutoff.</summary>
    internal static async Task<bool> IsTaxOnSecondCutoffAsync(PayrollDbContext db, long companyId, DateOnly date, CancellationToken ct) =>
        (await db.PayrollItemRules
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.ItemType.CompanyId == null && r.ItemType.ItemCode == PayrollItemCodes.Tax)
            .ToListAsync(ct))
        .FirstOrDefault(r => IsEffective(r, date))?.Frequency == "SECOND_CUTOFF";

    /// <summary>What is due this cutoff, never more than what is left after amounts already booked in other cutoffs.</summary>
    private static LoanInstallment? InstallmentFor(EmployeeDeductionEntity loan, PayrollPeriod period)
    {
        if (loan.FirstDeductionPeriod.StartDate > period.Start)
        {
            return null;
        }

        decimal reserved = loan.Schedules
            .Where(s => s.Status == "SCHEDULED" && s.PayrollPeriod.StartDate != period.Start)
            .Sum(s => s.Amount);
        decimal amount = Math.Min(loan.InstallmentAmount, loan.Balance - reserved);
        return amount <= 0m
            ? null
            : new LoanInstallment(
                loan.DeductionId,
                loan.EmployeeId,
                loan.ItemType.ItemCode,
                string.IsNullOrWhiteSpace(loan.Remarks) ? loan.ItemType.ItemName : loan.Remarks,
                amount);
    }

    private Task<AuthorizationResult> AuthorizeCompanyAsync(string? sessionToken, long companyId, Permission permission, CancellationToken ct) =>
        _authorizationService.AuthorizeAsync(sessionToken, permission, targetCompanyId: companyId, ct: ct);

    private static ServiceResult<T> Invalid<T>(string message) =>
        ServiceResult<T>.Fail(ServiceErrorCode.ValidationError, message);

    private delegate Task<ServiceResult<T>> RuleChange<T>(
        PayrollDbContext db,
        AuthorizationResult auth,
        SettingHistory history,
        RuleStarts starts,
        DateTimeOffset now);

    /// <summary>
    /// Checks permission, works out the start dates, and saves in one serializable transaction, so a payroll approved at the
    /// same moment cannot end up inside the change.
    /// </summary>
    private async Task<ServiceResult<T>> ChangeRulesAsync<T>(
        string? sessionToken,
        long companyId,
        string? invalid,
        RuleChange<T> change,
        CancellationToken ct)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<T>.FromAuthorizationFailure(auth);
        }
        if (invalid is not null)
        {
            return Invalid<T>(invalid);
        }

        return await ConcurrentWrite.RunAsync(async () =>
        {
            await using var db = _contextFactory();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
            RuleStarts starts = await RuleStarts.LoadAsync(db, companyId, history, Today, ct);
            ServiceResult<T> result = await change(db, auth, history, starts, _timeProvider.GetUtcNow());
            if (result.IsSuccess)
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            return result;
        });
    }

    private static ServiceResult<T> StartMoved<T>(DateOnly start) =>
        ServiceResult<T>.Fail(
            ServiceErrorCode.StartDateChanged,
            $"A payroll was approved while you were editing, so this change would now start on {DateText(start)}. Nothing was saved. Check it and save again.");

    private static string DateText(DateOnly date) => date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

    private static string? CheckRates(IReadOnlyList<ContributionRateInput> rows) =>
        CheckRowStarts(rows.Select(r => r.SalaryFrom).ToList()) is { } error ? error
        : rows.Any(r => r.RateType is not ("FIXED" or "PERCENT") || r.EmployeeShare < 0m || r.EmployerShare < 0m) ? "Shares cannot be negative."
        : rows.Any(r => r.RateType == "PERCENT" && (r.EmployeeShare > 1m || r.EmployerShare > 1m)) ? "A percentage share cannot be more than 100%."
        : null;

    private static string? CheckRowStarts(IReadOnlyList<decimal> starts)
    {
        if (starts.Count == 0 || starts[0] != 0m)
        {
            return "The first row must start at 0.";
        }
        for (int i = 1; i < starts.Count; i++)
        {
            if (starts[i] <= starts[i - 1])
            {
                return $"Row {i + 1} must start higher than the row above it.";
            }
        }
        return null;
    }

    private static IQueryable<ContributionRateEntity> ContributionRatesFor(PayrollDbContext db, long companyId) =>
        db.ContributionRates.Where(r => r.CompanyId == null || r.CompanyId == companyId);

    private static IQueryable<TaxBracketEntity> TaxBracketsFor(PayrollDbContext db, long companyId) =>
        db.TaxBrackets.Where(b => b.PayBasis == "SEMI_MONTHLY" && (b.CompanyId == null || b.CompanyId == companyId));

    /// <summary>For each contribution, the company's own rows in effect on a date, or the starting rows if it has none.</summary>
    private static List<ContributionRateEntity> RatesOn(IEnumerable<ContributionRateEntity> rows, DateOnly date) =>
        rows.Where(r => r.EffectiveFrom <= date && (r.EffectiveTo is null || r.EffectiveTo >= date))
            .GroupBy(r => r.ContributionType)
            .SelectMany(g => g.Any(r => r.CompanyId is not null) ? g.Where(r => r.CompanyId is not null) : g)
            .ToList();

    private static List<TaxBracketEntity> BracketsOn(IEnumerable<TaxBracketEntity> rows, DateOnly date)
    {
        List<TaxBracketEntity> current = rows
            .Where(b => b.EffectiveFrom <= date && (b.EffectiveTo is null || b.EffectiveTo >= date))
            .ToList();
        List<TaxBracketEntity> own = current.Where(b => b.CompanyId is not null).ToList();
        return own.Count > 0 ? own : current;
    }

    private static bool IsEffective(PayrollItemRuleEntity rule, DateOnly date) =>
        rule.EffectiveFrom <= date && (rule.EffectiveTo is null || rule.EffectiveTo >= date);

    private static Task<List<PayrollItemRuleEntity>> LoadRulesAsync(PayrollDbContext db, long companyId, CancellationToken ct) =>
        db.PayrollItemRules
            .AsNoTracking()
            .Include(r => r.ItemType)
            .Include(r => r.Employees)
            .Where(r => r.CompanyId == companyId && (r.ItemType.CompanyId == null || r.ItemType.CompanyId == companyId))
            .ToListAsync(ct);

    /// <summary>Adds a new version, ending the one before it and dropping versions dated on or after its start. Returns both kinds.</summary>
    private static async Task<(PayrollItemRuleEntity? Previous, List<PayrollItemRuleEntity> Later)> ReplaceRuleAsync(
        PayrollDbContext db,
        PayrollItemRuleEntity rule,
        DateTimeOffset now,
        CancellationToken ct)
    {
        List<PayrollItemRuleEntity> existing = await db.PayrollItemRules
            .Where(r => r.CompanyId == rule.CompanyId && r.ItemTypeId == rule.ItemTypeId)
            .ToListAsync(ct);
        PayrollItemRuleEntity? previous = existing.FirstOrDefault(r => IsEffective(r, rule.EffectiveFrom));

        db.PayrollItemRules.RemoveRange(existing.Where(r => r.EffectiveFrom >= rule.EffectiveFrom));
        foreach (PayrollItemRuleEntity row in existing.Where(r => r.EffectiveFrom < rule.EffectiveFrom
            && (r.EffectiveTo is null || r.EffectiveTo >= rule.EffectiveFrom)))
        {
            row.EffectiveTo = rule.EffectiveFrom.AddDays(-1);
            row.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        db.PayrollItemRules.Add(rule);
        return (previous, existing.Where(r => r.EffectiveFrom > rule.EffectiveFrom).ToList());
    }

    private static Dictionary<string, object?> Describe(PayrollItemRuleEntity rule, string name) => new()
    {
        ["name"] = name,
        ["frequency"] = rule.Frequency,
        ["calc_method"] = rule.CalcMethod,
        ["amount"] = rule.Amount,
        ["eligibility"] = rule.Eligibility,
        ["is_taxable"] = rule.IsTaxable,
        ["effective_from"] = rule.EffectiveFrom,
        ["effective_to"] = rule.EffectiveTo
    };

    private static Dictionary<string, object?> WithEffectiveDate(Dictionary<string, object?> values, DateOnly effectiveFrom)
    {
        values["effective_from"] = effectiveFrom;
        return values;
    }

    /// <summary>Notes the versions dated later that a save removed.</summary>
    private static Dictionary<string, object?> WithReplaced(Dictionary<string, object?> values, IReadOnlyList<object> replaced)
    {
        if (replaced.Count > 0)
        {
            values["replaced_later_changes"] = replaced;
        }
        return values;
    }

    private static void AddAudit(
        PayrollDbContext db,
        AuthorizationResult auth,
        long? companyId,
        string action,
        string table,
        long? recordId,
        Dictionary<string, object?>? oldValues,
        Dictionary<string, object?> newValues,
        DateTimeOffset now) =>
        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor!.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleConfig,
            Action = action,
            TableName = table,
            RecordId = recordId,
            OldValues = oldValues is null ? null : JsonSerializer.Serialize(oldValues),
            NewValues = JsonSerializer.Serialize(newValues),
            CreatedAt = now
        });
}
