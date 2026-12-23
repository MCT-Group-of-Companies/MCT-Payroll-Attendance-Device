using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Payroll;

public sealed record SettingDto(
    SettingDefinition Definition,
    decimal Value,
    decimal? UpcomingValue,
    DateOnly? UpcomingFrom);

public sealed record CompanySettingsDto(
    DateOnly EarliestEffectiveDate,
    IReadOnlyList<SettingDto> Settings);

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

public sealed record ContributionFrequencyDto(string Code, string Name, string Frequency);

public sealed record CompanyItemsDto(
    DateOnly EarliestEffectiveDate,
    IReadOnlyList<PayrollItemDto> Items,
    IReadOnlyList<ContributionFrequencyDto> ContributionFrequencies);

public sealed record SaveItemRequest(
    long? ItemTypeId,
    string Name,
    bool IsEarning,
    string Frequency,
    string CalcMethod,
    decimal Amount,
    string Eligibility,
    bool IsTaxable,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    IReadOnlyList<long> EmployeeIds);

public sealed record ContributionRateInput(decimal SalaryFrom, string RateType, decimal EmployeeShare, decimal EmployerShare);

public sealed record TaxBracketInput(decimal BracketFrom, decimal BaseTax, decimal Rate);

/// <summary>IsDefault marks the starting rates, which a company uses until its own version takes effect.</summary>
public sealed record ContributionRateVersion(string Type, DateOnly EffectiveFrom, bool IsDefault, IReadOnlyList<ContributionRateInput> Rows);

public sealed record TaxBracketVersion(DateOnly EffectiveFrom, bool IsDefault, IReadOnlyList<TaxBracketInput> Rows);

public sealed record GovernmentRatesDto(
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

public interface IPayrollConfigurationService
{
    Task<ServiceResult<CompanySettingsDto>> GetSettingsAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    Task<ServiceResult<bool>> SaveSettingsAsync(
        string? sessionToken,
        long companyId,
        SettingSection section,
        IReadOnlyDictionary<string, decimal> values,
        DateOnly effectiveFrom,
        CancellationToken ct = default);

    Task<ServiceResult<CompanyItemsDto>> ListItemsAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    Task<ServiceResult<long>> SaveItemAsync(string? sessionToken, long companyId, SaveItemRequest request, CancellationToken ct = default);

    Task<ServiceResult<bool>> StopItemAsync(string? sessionToken, long companyId, long itemTypeId, CancellationToken ct = default);

    Task<ServiceResult<bool>> SaveContributionFrequencyAsync(
        string? sessionToken,
        long companyId,
        string itemCode,
        string frequency,
        DateOnly effectiveFrom,
        CancellationToken ct = default);

    /// <summary>
    /// Contribution and tax rates for one company: its own versions plus the starting rates it falls back to.
    /// Saving only ever affects the given company; the starting rates are never modified.
    /// </summary>
    Task<ServiceResult<GovernmentRatesDto>> GetGovernmentRatesAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    Task<ServiceResult<bool>> SaveContributionRatesAsync(
        string? sessionToken,
        long companyId,
        string type,
        DateOnly effectiveFrom,
        IReadOnlyList<ContributionRateInput> rows,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> SaveTaxBracketsAsync(
        string? sessionToken,
        long companyId,
        DateOnly effectiveFrom,
        IReadOnlyList<TaxBracketInput> rows,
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
    private static readonly string[] Eligibilities = ["ALL", "MONTHLY", "DAILY", "SELECTED"];
    private static readonly string[] ContributionTypes = ["SSS", "PHILHEALTH", "PAGIBIG"];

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
        SettingsSnapshot current = history.At(Today);
        List<PayrollSettingEntity> upcoming = await db.PayrollSettings
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.EffectiveFrom > Today)
            .OrderBy(s => s.EffectiveFrom)
            .ToListAsync(ct);

        var settings = PayrollSettingCatalog.All.Select(def =>
        {
            PayrollSettingEntity? next = upcoming.FirstOrDefault(u => u.SettingKey == def.Key);
            return new SettingDto(
                def,
                current[def.Key],
                next is null ? null : history.At(next.EffectiveFrom)[def.Key],
                next?.EffectiveFrom);
        }).ToList();

        return ServiceResult<CompanySettingsDto>.Ok(
            new CompanySettingsDto(PaySchedule.ForDate(Today, history).Start, settings),
            auth);
    }

    public async Task<ServiceResult<bool>> SaveSettingsAsync(
        string? sessionToken,
        long companyId,
        SettingSection section,
        IReadOnlyDictionary<string, decimal> values,
        DateOnly effectiveFrom,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        foreach (var (key, value) in values)
        {
            SettingDefinition? def = PayrollSettingCatalog.All.FirstOrDefault(d => d.Key == key && d.Section == section);
            if (def is null)
            {
                return Invalid<bool>($"Unknown setting '{key}'.");
            }
            if (value < def.Min || value > def.Max || (def.WholeNumber && value != Math.Truncate(value)))
            {
                string kind = def.WholeNumber ? "a whole number" : "a number";
                return Invalid<bool>($"{def.Label} must be {kind} from {def.Min:0.##} to {def.Max:0.##}.");
            }
        }

        if (section == SettingSection.Schedule && effectiveFrom.Day != 1)
        {
            return Invalid<bool>("Schedule changes must start on the 1st of a month, so a cutoff is never split.");
        }

        await using var db = _contextFactory();
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        if (CheckEffectiveDate(effectiveFrom, history) is { } dateError)
        {
            return Invalid<bool>(dateError);
        }

        if (section == SettingSection.Schedule
            && (await PayrollPeriodStore.LockedRangesAsync(db, companyId, ct)).Any(l => l.End >= effectiveFrom))
        {
            return Invalid<bool>("A payroll on or after this date is already approved. Choose a later month.");
        }

        SettingsSnapshot before = history.At(effectiveFrom);
        List<KeyValuePair<string, decimal>> changes = values.Where(v => before[v.Key] != v.Value).ToList();
        if (changes.Count == 0)
        {
            return ServiceResult<bool>.Ok(false, auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<string> changedKeys = changes.Select(c => c.Key).ToList();
        List<PayrollSettingEntity> rows = await db.PayrollSettings
            .Where(s => s.CompanyId == companyId && changedKeys.Contains(s.SettingKey))
            .ToListAsync(ct);

        foreach (var (key, value) in changes)
        {
            List<PayrollSettingEntity> chain = rows.Where(r => r.SettingKey == key).ToList();
            PayrollSettingEntity? row = chain.FirstOrDefault(r => r.EffectiveFrom == effectiveFrom);
            if (row is null)
            {
                row = new PayrollSettingEntity
                {
                    CompanyId = companyId,
                    SettingKey = key,
                    Description = PayrollSettingCatalog.Get(key).Label,
                    EffectiveFrom = effectiveFrom,
                    CreatedAt = now
                };
                chain.Add(row);
                db.PayrollSettings.Add(row);
            }
            row.SettingValue = value.ToString(CultureInfo.InvariantCulture);

            chain.Sort((a, b) => a.EffectiveFrom.CompareTo(b.EffectiveFrom));
            for (int i = 0; i < chain.Count; i++)
            {
                chain[i].EffectiveTo = i + 1 < chain.Count ? chain[i + 1].EffectiveFrom.AddDays(-1) : null;
                chain[i].UpdatedAt = now;
            }
        }

        AddAudit(
            db,
            auth,
            companyId,
            "UPDATE",
            "payroll_settings",
            null,
            changes.ToDictionary(c => c.Key, c => (object?)before[c.Key]),
            WithEffectiveDate(changes.ToDictionary(c => c.Key, c => (object?)c.Value), effectiveFrom),
            now);
        await db.SaveChangesAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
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
        List<PayrollItemRuleEntity> rules = await LoadRulesAsync(db, companyId, ct);

        List<PayrollItemDto> items = rules
            .Where(r => r.ItemType.CompanyId == companyId)
            .GroupBy(r => r.ItemTypeId)
            .Select(g =>
            {
                PayrollItemRuleEntity rule = g.FirstOrDefault(r => IsEffective(r, Today))
                    ?? g.Where(r => r.EffectiveFrom > Today).MinBy(r => r.EffectiveFrom)
                    ?? g.MaxBy(r => r.EffectiveFrom)!;
                bool hasUpcoming = g.Any(r => r.EffectiveFrom > Today && r != rule);
                string status = rule.EffectiveFrom > Today ? "Scheduled"
                    : !IsEffective(rule, Today) ? "Ended"
                    : hasUpcoming ? "Change scheduled"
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
            .Where(t => t.CompanyId == null && PayrollItemCodes.Contributions.Contains(t.ItemCode))
            .ToListAsync(ct);
        List<ContributionFrequencyDto> frequencies = PayrollItemCodes.Contributions
            .Select(code => contributionTypes.FirstOrDefault(t => t.ItemCode == code))
            .OfType<PayrollItemTypeEntity>()
            .Select(t => new ContributionFrequencyDto(
                t.ItemCode,
                t.ItemName,
                rules.FirstOrDefault(r => r.ItemTypeId == t.ItemTypeId && IsEffective(r, Today))?.Frequency ?? t.Frequency))
            .ToList();

        return ServiceResult<CompanyItemsDto>.Ok(
            new CompanyItemsDto(PaySchedule.ForDate(Today, history).Start, items, frequencies),
            auth);
    }

    public async Task<ServiceResult<long>> SaveItemAsync(
        string? sessionToken,
        long companyId,
        SaveItemRequest request,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<long>.FromAuthorizationFailure(auth);
        }

        string name = (request.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > 100)
        {
            return Invalid<long>("Name is required and must be 100 characters or fewer.");
        }
        if (!Frequencies.Contains(request.Frequency)
            || !CalcMethods.Contains(request.CalcMethod)
            || !Eligibilities.Contains(request.Eligibility))
        {
            return Invalid<long>("Choose a valid schedule, computation, and eligibility.");
        }
        if (request.Amount <= 0m || request.Amount > 10_000_000m)
        {
            return Invalid<long>("Amount must be greater than zero.");
        }
        if (request.CalcMethod == "PERCENT_BASIC" && request.Amount > 1m)
        {
            return Invalid<long>("A percentage cannot be more than 100% of basic pay.");
        }
        if (request.EffectiveTo < request.EffectiveFrom)
        {
            return Invalid<long>("The end date cannot be before the start date.");
        }

        List<long> employeeIds = request.Eligibility == "SELECTED" ? request.EmployeeIds.Distinct().ToList() : [];
        if (request.Eligibility == "SELECTED" && employeeIds.Count == 0)
        {
            return Invalid<long>("Select at least one employee.");
        }

        await using var db = _contextFactory();
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        if (CheckEffectiveDate(request.EffectiveFrom, history) is { } dateError)
        {
            return Invalid<long>(dateError);
        }

        if (employeeIds.Count > 0)
        {
            int found = await db.Employees.CountAsync(
                e => employeeIds.Contains(e.EmployeeId)
                    && e.CompanyId == companyId
                    && e.Role == AuthRepository.RoleEmployee,
                ct);
            if (found != employeeIds.Count)
            {
                return Invalid<long>("One or more selected employees do not belong to this company.");
            }
        }

        // Only this company's own types can match, so another company's category can never be read or edited here.
        PayrollItemTypeEntity? type = null;
        if (request.ItemTypeId is { } requestedId)
        {
            type = await db.PayrollItemTypes.FirstOrDefaultAsync(t => t.ItemTypeId == requestedId && t.CompanyId == companyId, ct);
            if (type is null)
            {
                return ServiceResult<long>.Fail(ServiceErrorCode.NotFound, "This category was not found in the active company.");
            }
        }

        long currentTypeId = type?.ItemTypeId ?? 0;
        bool duplicate = await db.PayrollItemTypes.AnyAsync(
            t => t.ItemTypeId != currentTypeId
                && (t.CompanyId == companyId || t.CompanyId == null)
                && t.ItemName.ToLower() == name.ToLower(),
            ct);
        if (duplicate)
        {
            return ServiceResult<long>.Fail(ServiceErrorCode.Conflict, $"'{name}' already exists in this company.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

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
            EffectiveFrom = request.EffectiveFrom,
            EffectiveTo = request.EffectiveTo,
            CreatedAt = now,
            UpdatedAt = now,
            Employees = employeeIds.Select(id => new PayrollItemRuleEmployeeEntity { EmployeeId = id }).ToList()
        };
        PayrollItemRuleEntity? previous = await ReplaceRuleAsync(db, rule, now, ct);

        AddAudit(
            db,
            auth,
            companyId,
            isNew ? "CREATE" : "UPDATE",
            "payroll_item_rules",
            type.ItemTypeId,
            previous is null ? null : Describe(previous, oldName ?? name),
            Describe(rule, name),
            now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<long>.Ok(type.ItemTypeId, auth);
    }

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

    public async Task<ServiceResult<bool>> SaveContributionFrequencyAsync(
        string? sessionToken,
        long companyId,
        string itemCode,
        string frequency,
        DateOnly effectiveFrom,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }
        if (!PayrollItemCodes.Contributions.Contains(itemCode) || !Frequencies.Contains(frequency))
        {
            return Invalid<bool>("Choose a valid contribution and schedule.");
        }

        await using var db = _contextFactory();
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        if (CheckEffectiveDate(effectiveFrom, history) is { } dateError)
        {
            return Invalid<bool>(dateError);
        }
        if (effectiveFrom.Day != 1)
        {
            return Invalid<bool>("Contribution schedule changes must start on the 1st of a month, so a month is never deducted twice or skipped.");
        }

        PayrollItemTypeEntity? type = await db.PayrollItemTypes
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.ItemCode == itemCode && t.CompanyId == null, ct);
        if (type is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, $"Built-in payroll item {itemCode} is missing from the database.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rule = new PayrollItemRuleEntity
        {
            CompanyId = companyId,
            ItemTypeId = type.ItemTypeId,
            Frequency = frequency,
            EffectiveFrom = effectiveFrom,
            CreatedAt = now,
            UpdatedAt = now
        };
        PayrollItemRuleEntity? previous = await ReplaceRuleAsync(db, rule, now, ct);
        AddAudit(
            db,
            auth,
            companyId,
            "UPDATE",
            "payroll_item_rules",
            type.ItemTypeId,
            new Dictionary<string, object?> { ["name"] = type.ItemName, ["frequency"] = previous?.Frequency ?? type.Frequency },
            WithEffectiveDate(new Dictionary<string, object?> { ["name"] = type.ItemName, ["frequency"] = frequency }, effectiveFrom),
            now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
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

        return ServiceResult<GovernmentRatesDto>.Ok(
            new GovernmentRatesDto(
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

    public async Task<ServiceResult<bool>> SaveContributionRatesAsync(
        string? sessionToken,
        long companyId,
        string type,
        DateOnly effectiveFrom,
        IReadOnlyList<ContributionRateInput> rows,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }
        if (!ContributionTypes.Contains(type))
        {
            return Invalid<bool>("Choose SSS, PhilHealth, or Pag-IBIG.");
        }
        if (CheckGovernmentRows(effectiveFrom, rows.Select(r => r.SalaryFrom).ToList()) is { } error)
        {
            return Invalid<bool>(error);
        }
        if (rows.Any(r => r.RateType is not ("FIXED" or "PERCENT") || r.EmployeeShare < 0m || r.EmployerShare < 0m))
        {
            return Invalid<bool>("Shares cannot be negative.");
        }
        if (rows.Any(r => r.RateType == "PERCENT" && (r.EmployeeShare > 1m || r.EmployerShare > 1m)))
        {
            return Invalid<bool>("A percentage share cannot be more than 100%.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        List<ContributionRateEntity> all = await ContributionRatesFor(db, companyId).Where(r => r.ContributionType == type).ToListAsync(ct);
        List<ContributionRateEntity> existing = all.Where(r => r.CompanyId == companyId).ToList();
        List<ContributionRateInput> old = RatesOn(all, effectiveFrom)
            .OrderBy(r => r.SalaryFrom)
            .Select(r => new ContributionRateInput(r.SalaryFrom, r.RateType, r.EmployeeShare, r.EmployerShare))
            .ToList();

        db.ContributionRates.RemoveRange(existing.Where(r => r.EffectiveFrom == effectiveFrom));
        foreach (ContributionRateEntity row in existing.Where(r => r.EffectiveFrom < effectiveFrom && (r.EffectiveTo is null || r.EffectiveTo >= effectiveFrom)))
        {
            row.EffectiveTo = effectiveFrom.AddDays(-1);
            row.UpdatedAt = now;
        }
        DateOnly? effectiveTo = DayBeforeNext(existing.Select(r => r.EffectiveFrom), effectiveFrom);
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
                EffectiveFrom = effectiveFrom,
                EffectiveTo = effectiveTo,
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        AddAudit(db, auth, companyId, "UPDATE", "contribution_rates", null,
            new Dictionary<string, object?> { ["type"] = type, ["rows"] = old },
            WithEffectiveDate(new Dictionary<string, object?> { ["type"] = type, ["rows"] = rows }, effectiveFrom),
            now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
    }

    public async Task<ServiceResult<bool>> SaveTaxBracketsAsync(
        string? sessionToken,
        long companyId,
        DateOnly effectiveFrom,
        IReadOnlyList<TaxBracketInput> rows,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeCompanyAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }
        if (CheckGovernmentRows(effectiveFrom, rows.Select(r => r.BracketFrom).ToList()) is { } error)
        {
            return Invalid<bool>(error);
        }
        if (rows.Any(r => r.BaseTax < 0m || r.Rate is < 0m or > 1m))
        {
            return Invalid<bool>("Base tax cannot be negative and the rate must be from 0% to 100%.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        List<TaxBracketEntity> all = await TaxBracketsFor(db, companyId).ToListAsync(ct);
        List<TaxBracketEntity> existing = all.Where(b => b.CompanyId == companyId).ToList();
        List<TaxBracketInput> old = BracketsOn(all, effectiveFrom)
            .OrderBy(b => b.BracketFrom)
            .Select(b => new TaxBracketInput(b.BracketFrom, b.BaseTax, b.Rate))
            .ToList();

        db.TaxBrackets.RemoveRange(existing.Where(b => b.EffectiveFrom == effectiveFrom));
        foreach (TaxBracketEntity row in existing.Where(b => b.EffectiveFrom < effectiveFrom && (b.EffectiveTo is null || b.EffectiveTo >= effectiveFrom)))
        {
            row.EffectiveTo = effectiveFrom.AddDays(-1);
            row.UpdatedAt = now;
        }
        DateOnly? effectiveTo = DayBeforeNext(existing.Select(b => b.EffectiveFrom), effectiveFrom);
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
                EffectiveFrom = effectiveFrom,
                EffectiveTo = effectiveTo,
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        AddAudit(db, auth, companyId, "UPDATE", "tax_brackets", null,
            new Dictionary<string, object?> { ["rows"] = old },
            WithEffectiveDate(new Dictionary<string, object?> { ["rows"] = rows }, effectiveFrom),
            now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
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
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        if (periodStart is { } start && (start > Today || PaySchedule.ForDate(start, history).Start != start))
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
            .Where(d => d.Status == "ACTIVE" && d.Employee.CompanyId == companyId)
            .OrderBy(d => d.DeductionId)
            .ToListAsync(ct);

        var result = new List<PayrollRules>();
        DateOnly date = periodStart ?? Today;
        for (int i = 0; i < Math.Clamp(periodCount, 1, 24); i++)
        {
            PayrollPeriod period = PaySchedule.ForDate(date, history);
            DateOnly asOf = period.Start;
            List<ContributionRateEntity> rates = RatesOn(allRates, asOf);
            List<TaxBracketEntity> brackets = BracketsOn(allBrackets, asOf);

            List<string> missing = ContributionTypes.Where(t => rates.All(r => r.ContributionType != t)).ToList();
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
            result.Add(new PayrollRules(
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
                Loans = loans.Select(d => InstallmentFor(d, period)).OfType<LoanInstallment>().ToList()
            });
            date = period.Start.AddDays(-1);
        }

        return ServiceResult<IReadOnlyList<PayrollRules>>.Ok(result, auth);
    }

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

    private string? CheckEffectiveDate(DateOnly effectiveFrom, SettingHistory history)
    {
        DateOnly earliest = PaySchedule.ForDate(Today, history).Start;
        return effectiveFrom < earliest
            ? $"The effective date cannot be before {earliest:MMM d, yyyy}, the start of the current cutoff. Earlier payrolls keep their original rules."
            : null;
    }

    private string? CheckGovernmentRows(DateOnly effectiveFrom, IReadOnlyList<decimal> starts)
    {
        var monthStart = new DateOnly(Today.Year, Today.Month, 1);
        if (effectiveFrom < monthStart)
        {
            return $"The effective date cannot be before {monthStart:MMM d, yyyy}. Earlier payrolls keep their original rates.";
        }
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

    private static DateOnly? DayBeforeNext(IEnumerable<DateOnly> existingStarts, DateOnly effectiveFrom)
    {
        List<DateOnly> later = existingStarts.Where(d => d > effectiveFrom).ToList();
        return later.Count == 0 ? null : later.Min().AddDays(-1);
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

    /// <summary>Adds a new version, ending the one before it and dropping versions scheduled on or after its start.</summary>
    private static async Task<PayrollItemRuleEntity?> ReplaceRuleAsync(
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
        return previous;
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
