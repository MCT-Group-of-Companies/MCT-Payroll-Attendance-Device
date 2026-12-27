using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>One of an employee's four settings. A null mode means nothing is saved yet, which stops payroll approval.</summary>
public sealed record DeductionSettingDto(string Type, string? Mode, decimal? CustomAmount, DateTimeOffset? UpdatedAt);

/// <summary>ShownUpdatedAt is the UpdatedAt that was on the screen, so a change made by someone else is not overwritten.</summary>
public sealed record DeductionSettingInput(string Type, string? Mode, decimal? CustomAmount, DateTimeOffset? ShownUpdatedAt);

public interface IEmployeeDeductionSettingsService
{
    /// <summary>The four settings of one employee in one company, always in the same order.</summary>
    Task<ServiceResult<IReadOnlyList<DeductionSettingDto>>> GetAsync(
        string? sessionToken, long companyId, long employeeId, CancellationToken ct = default);

    Task<ServiceResult<IReadOnlyList<DeductionSettingDto>>> SaveAsync(
        string? sessionToken, long companyId, long employeeId, IReadOnlyList<DeductionSettingInput> settings, CancellationToken ct = default);
}

/// <summary>How the company's SSS, PhilHealth, Pag-IBIG, and tax rules apply to one employee.</summary>
public sealed class EmployeeDeductionSettingsService(
    IAuthorizationService authorization,
    Func<PayrollDbContext>? contextFactory = null,
    TimeProvider? timeProvider = null) : IEmployeeDeductionSettingsService
{
    public const decimal MinCustomAmount = 0.01m;
    public const decimal MaxCustomAmount = 10_000_000m;

    private const string TableName = "employee_deduction_settings";

    private readonly Func<PayrollDbContext> _contextFactory = contextFactory ?? DbContextFactory.Create;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<ServiceResult<IReadOnlyList<DeductionSettingDto>>> GetAsync(
        string? sessionToken,
        long companyId,
        long employeeId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, employeeId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<DeductionSettingDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        return await FindCodeAsync(db, companyId, employeeId, ct) is null
            ? NotFound()
            : ServiceResult<IReadOnlyList<DeductionSettingDto>>.Ok(await LoadAsync(db, companyId, employeeId, ct), auth);
    }

    public async Task<ServiceResult<IReadOnlyList<DeductionSettingDto>>> SaveAsync(
        string? sessionToken,
        long companyId,
        long employeeId,
        IReadOnlyList<DeductionSettingInput> settings,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, employeeId, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<DeductionSettingDto>>.FromAuthorizationFailure(auth);
        }
        if (!settings.Select(s => s.Type).Order().SequenceEqual(DeductionTypes.All.Order()))
        {
            return Invalid("Send one setting for each of SSS, PhilHealth, Pag-IBIG, and withholding tax.");
        }
        foreach (DeductionSettingInput setting in settings)
        {
            if (Check(setting.Type, setting.Mode, setting.CustomAmount) is { } error)
            {
                return Invalid($"{DeductionTypes.Label(setting.Type)}: {error}");
            }
        }

        // Serializable, so two companies enrolling the same person at the same moment cannot both succeed.
        return await ConcurrentWrite.RunAsync(async () =>
        {
            await using var db = _contextFactory();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            string? employeeCode = await FindCodeAsync(db, companyId, employeeId, ct);
            if (employeeCode is null)
            {
                return NotFound();
            }

            List<EmployeeDeductionSettingEntity> rows = await db.EmployeeDeductionSettings
                .Where(s => s.EmployeeId == employeeId && s.CompanyId == companyId)
                .ToListAsync(ct);
            List<string> elsewhere = await PayrollConfigurationService.EnrolledContributions(db)
                .Where(s => s.EmployeeId == employeeId && s.CompanyId != companyId)
                .Select(s => s.DeductionType)
                .ToListAsync(ct);

            DateTimeOffset now = _timeProvider.GetUtcNow();
            var before = new Dictionary<string, DeductionSetting>();
            var after = new Dictionary<string, DeductionSetting>();
            foreach (DeductionSettingInput input in settings)
            {
                EmployeeDeductionSettingEntity? row = rows.FirstOrDefault(r => r.DeductionType == input.Type);
                if (row?.UpdatedAt != input.ShownUpdatedAt)
                {
                    return ServiceResult<IReadOnlyList<DeductionSettingDto>>.Fail(ServiceErrorCode.Conflict, ConcurrentWrite.Message);
                }

                DeductionSetting? old = row is null ? null : new DeductionSetting(row.Mode, row.CustomAmount);
                var next = new DeductionSetting(input.Mode!, input.Mode == DeductionModes.Custom ? input.CustomAmount : null);
                if (old == next)
                {
                    continue;
                }

                // Checked only when turning one on, so someone already in two companies can still change other settings.
                if (next.IsEnrolled && old is not { IsEnrolled: true } && elsewhere.Contains(input.Type))
                {
                    return Invalid($"{DeductionTypes.Label(input.Type)}: This is already deducted by another company.");
                }

                if (row is null)
                {
                    row = new EmployeeDeductionSettingEntity
                    {
                        EmployeeId = employeeId,
                        CompanyId = companyId,
                        DeductionType = input.Type,
                        CreatedAt = now
                    };
                    db.EmployeeDeductionSettings.Add(row);
                }
                else
                {
                    before[input.Type] = old!;
                }
                row.Mode = next.Mode;
                row.CustomAmount = next.CustomAmount;
                row.UpdatedBy = auth.Actor!.EmployeeId;
                row.UpdatedAt = now;
                after[input.Type] = next;
            }

            if (after.Count > 0)
            {
                db.AuditLogs.Add(Audit(auth.Actor!.EmployeeId, companyId, employeeId, employeeCode, "UPDATE", before, after, now));
                await db.SaveChangesAsync(ct);
            }

            // Read back, because the database can set its own time on a changed row.
            IReadOnlyList<DeductionSettingDto> saved = await LoadAsync(db, companyId, employeeId, ct);
            await tx.CommitAsync(ct);
            return ServiceResult<IReadOnlyList<DeductionSettingDto>>.Ok(saved, auth);
        });
    }

    /// <summary>What is wrong with one setting, or null. The screen shows this beside the field.</summary>
    public static string? Check(string type, string? mode, decimal? customAmount)
    {
        if (mode is null || !DeductionModes.All.Contains(mode))
        {
            return "Choose how this is deducted.";
        }
        if (mode != DeductionModes.Custom)
        {
            return null;
        }
        return customAmount is >= MinCustomAmount and <= MaxCustomAmount && decimal.Round(customAmount.Value, 2) == customAmount
            ? null
            : $"Enter an amount from 0.01 to 10,000,000.00. To stop it, choose {DeductionModes.Label(type, DeductionModes.NotEnrolled)}.";
    }

    internal static AuditLogEntity Audit(
        long? actorEmployeeId,
        long? companyId,
        long employeeId,
        string employeeCode,
        string action,
        IReadOnlyDictionary<string, DeductionSetting> before,
        IReadOnlyDictionary<string, DeductionSetting> after,
        DateTimeOffset now,
        string? reason = null)
    {
        static Dictionary<string, object?> Values(IReadOnlyDictionary<string, DeductionSetting> settings) =>
            settings.ToDictionary(s => s.Key.ToLowerInvariant(), s => (object?)new { mode = s.Value.Mode, custom_amount = s.Value.CustomAmount });
        Dictionary<string, object?> current = Values(after);
        current["employee_code"] = employeeCode;
        if (reason is not null)
        {
            current["reason"] = reason;
        }
        return new AuditLogEntity
        {
            EmployeeId = actorEmployeeId,
            CompanyId = companyId,
            Module = LoanService.AuditModuleDeduction,
            Action = action,
            TableName = TableName,
            RecordId = employeeId,
            OldValues = before.Count == 0 ? null : JsonSerializer.Serialize(Values(before)),
            NewValues = JsonSerializer.Serialize(current),
            CreatedAt = now
        };
    }

    private static async Task<IReadOnlyList<DeductionSettingDto>> LoadAsync(PayrollDbContext db, long companyId, long employeeId, CancellationToken ct)
    {
        List<EmployeeDeductionSettingEntity> rows = await db.EmployeeDeductionSettings
            .AsNoTracking()
            .Where(s => s.EmployeeId == employeeId && s.CompanyId == companyId)
            .ToListAsync(ct);
        return DeductionTypes.All
            .Select(type => rows.FirstOrDefault(r => r.DeductionType == type) is { } row
                ? new DeductionSettingDto(type, row.Mode, row.CustomAmount, row.UpdatedAt)
                : new DeductionSettingDto(type, null, null, null))
            .ToList();
    }

    /// <summary>The code of a payroll employee of this company. Login accounts are not paid, so they have no settings.</summary>
    private static Task<string?> FindCodeAsync(PayrollDbContext db, long companyId, long employeeId, CancellationToken ct) =>
        db.Employees
            .AsNoTracking()
            .Where(e => e.EmployeeId == employeeId
                && e.Role == AuthRepository.RoleEmployee
                && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
            .Select(e => (string?)e.EmployeeCode)
            .FirstOrDefaultAsync(ct);

    private Task<AuthorizationResult> AuthorizeAsync(string? sessionToken, long companyId, long employeeId, CancellationToken ct) =>
        authorization.AuthorizeAsync(
            sessionToken, Permission.ManageDeductions, targetCompanyId: companyId, targetRecordId: employeeId, ct: ct);

    private static ServiceResult<IReadOnlyList<DeductionSettingDto>> NotFound() =>
        ServiceResult<IReadOnlyList<DeductionSettingDto>>.Fail(ServiceErrorCode.NotFound, "This employee was not found in the active company.");

    private static ServiceResult<IReadOnlyList<DeductionSettingDto>> Invalid(string message) =>
        ServiceResult<IReadOnlyList<DeductionSettingDto>>.Fail(ServiceErrorCode.ValidationError, message);
}
