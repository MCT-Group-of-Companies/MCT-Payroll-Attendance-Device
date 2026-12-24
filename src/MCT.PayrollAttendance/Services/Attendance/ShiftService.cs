using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services.Attendance;

public sealed record ShiftDto(long ShiftId, string Name, ShiftTimes Times, bool IsDefault, int EmployeeCount);

/// <summary>What the employee window needs to choose a shift. Holds no pay rules, so an Admin may read it.</summary>
public sealed record ShiftOption(long ShiftId, string Name, ShiftTimes Times, bool IsDefault);

/// <summary>A null shift id adds a new shift.</summary>
public sealed record SaveShiftRequest(long? ShiftId, string Name, ShiftTimes Times);

public sealed record ShiftSaved(long ShiftId, RecalculationResult Recalculated);

public interface IShiftService
{
    Task<ServiceResult<IReadOnlyList<ShiftDto>>> ListAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    Task<ServiceResult<IReadOnlyList<ShiftOption>>> ListOptionsAsync(string? sessionToken, long companyId, CancellationToken ct = default);

    /// <summary>Adds or changes a shift. New hours recalculate its employees' days in payrolls that are not approved.</summary>
    Task<ServiceResult<ShiftSaved>> SaveAsync(string? sessionToken, long companyId, SaveShiftRequest request, CancellationToken ct = default);

    Task<ServiceResult<bool>> SetDefaultAsync(string? sessionToken, long companyId, long shiftId, CancellationToken ct = default);

    Task<ServiceResult<bool>> RemoveAsync(string? sessionToken, long companyId, long shiftId, CancellationToken ct = default);
}

public sealed class ShiftService(
    IAuthorizationService authorization,
    Func<PayrollDbContext>? contextFactory = null,
    TimeProvider? timeProvider = null) : IShiftService
{
    private const int NamesInMessage = 5;

    private readonly Func<PayrollDbContext> _contextFactory = contextFactory ?? DbContextFactory.Create;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<ServiceResult<IReadOnlyList<ShiftDto>>> ListAsync(string? sessionToken, long companyId, CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<ShiftDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        var rows = await db.Shifts
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .Select(s => new { Shift = s, Employees = s.Employees.Count })
            .ToListAsync(ct);
        return ServiceResult<IReadOnlyList<ShiftDto>>.Ok(
            rows.OrderBy(r => r.Shift.ShiftId)
                .Select(r => new ShiftDto(r.Shift.ShiftId, r.Shift.ShiftName, ShiftTimes.Of(r.Shift), r.Shift.IsDefault, r.Employees))
                .ToList(),
            auth);
    }

    public async Task<ServiceResult<IReadOnlyList<ShiftOption>>> ListOptionsAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, Permission.ManageEmployees, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<IReadOnlyList<ShiftOption>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        List<ShiftEntity> rows = await db.Shifts.AsNoTracking().Where(s => s.CompanyId == companyId).OrderBy(s => s.ShiftId).ToListAsync(ct);
        return ServiceResult<IReadOnlyList<ShiftOption>>.Ok(
            rows.Select(s => new ShiftOption(s.ShiftId, s.ShiftName, ShiftTimes.Of(s), s.IsDefault)).ToList(),
            auth);
    }

    public Task<ServiceResult<ShiftSaved>> SaveAsync(
        string? sessionToken,
        long companyId,
        SaveShiftRequest request,
        CancellationToken ct = default) =>
        ChangeAsync(sessionToken, companyId, async (db, auth, now) =>
        {
            string name = (request.Name ?? string.Empty).Trim();
            if (name.Length is 0 or > 50)
            {
                return Invalid<ShiftSaved>("Shift name is required and must be 50 characters or fewer.");
            }
            if (request.Times.Problem() is { } problem)
            {
                return Invalid<ShiftSaved>(problem);
            }

            List<ShiftEntity> shifts = await db.Shifts.Where(s => s.CompanyId == companyId).ToListAsync(ct);
            ShiftEntity? shift = shifts.FirstOrDefault(s => s.ShiftId == request.ShiftId);
            if (request.ShiftId is not null && shift is null)
            {
                return NotFound<ShiftSaved>();
            }
            if (shifts.Any(s => s != shift && s.ShiftName.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                return ServiceResult<ShiftSaved>.Fail(ServiceErrorCode.Conflict, $"This company already has a shift named '{name}'.");
            }

            object? before = shift is null ? null : Describe(shift);
            bool hoursChanged = shift is not null && ShiftTimes.Of(shift) != request.Times;
            if (shift is not null && !hoursChanged && shift.ShiftName == name)
            {
                return ServiceResult<ShiftSaved>.Ok(new ShiftSaved(shift.ShiftId, RecalculationResult.None), auth);
            }
            if (shift is null)
            {
                shift = new ShiftEntity { CompanyId = companyId, IsDefault = shifts.Count == 0, CreatedAt = now };
                db.Shifts.Add(shift);
            }
            shift.ShiftName = name;
            (shift.StartMinute, shift.EndMinute, shift.BreakStartMinute, shift.BreakMinutes) = request.Times;
            shift.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            RecalculationResult recalculated = RecalculationResult.None;
            if (hoursChanged)
            {
                List<long> employees = await db.Employees
                    .Where(e => e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId)
                        && e.Role == AuthRepository.RoleEmployee
                        && (e.ShiftId == shift.ShiftId || (shift.IsDefault && e.ShiftId == null)))
                    .Select(e => e.EmployeeId)
                    .ToListAsync(ct);
                recalculated = await AttendanceRecalculator.RunAsync(db, companyId, shift, employees, auth.Actor!.EmployeeId, now, ct);
            }
            AddAudit(db, auth, companyId, before is null ? "CREATE" : "UPDATE", shift.ShiftId, before, Describe(shift), now);
            return ServiceResult<ShiftSaved>.Ok(new ShiftSaved(shift.ShiftId, recalculated), auth);
        }, ct);

    public Task<ServiceResult<bool>> SetDefaultAsync(string? sessionToken, long companyId, long shiftId, CancellationToken ct = default) =>
        ChangeAsync(sessionToken, companyId, async (db, auth, now) =>
        {
            List<ShiftEntity> shifts = await db.Shifts.Where(s => s.CompanyId == companyId).ToListAsync(ct);
            ShiftEntity? next = shifts.FirstOrDefault(s => s.ShiftId == shiftId);
            if (next is null)
            {
                return NotFound<bool>();
            }
            if (next.IsDefault)
            {
                return ServiceResult<bool>.Ok(true, auth);
            }

            // The database allows one default at a time, so the old one is cleared first.
            ShiftEntity? old = shifts.FirstOrDefault(s => s.IsDefault);
            if (old is not null)
            {
                old.IsDefault = false;
                old.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }
            next.IsDefault = true;
            next.UpdatedAt = now;
            AddAudit(db, auth, companyId, "UPDATE", shiftId,
                new { default_shift = old?.ShiftName }, new { default_shift = next.ShiftName }, now);
            return ServiceResult<bool>.Ok(true, auth);
        }, ct);

    public Task<ServiceResult<bool>> RemoveAsync(string? sessionToken, long companyId, long shiftId, CancellationToken ct = default) =>
        ChangeAsync(sessionToken, companyId, async (db, auth, now) =>
        {
            ShiftEntity? shift = await db.Shifts.FirstOrDefaultAsync(s => s.ShiftId == shiftId && s.CompanyId == companyId, ct);
            if (shift is null)
            {
                return NotFound<bool>();
            }
            if (shift.IsDefault)
            {
                return ServiceResult<bool>.Fail(
                    ServiceErrorCode.Conflict,
                    $"{shift.ShiftName} is the default shift. Make another shift the default first.");
            }

            List<string> names = await db.Employees
                .Where(e => e.ShiftId == shiftId)
                .OrderBy(e => e.EmployeeName)
                .Select(e => e.EmployeeName)
                .ToListAsync(ct);
            if (names.Count > 0)
            {
                string more = names.Count > NamesInMessage ? $", and {names.Count - NamesInMessage} more" : string.Empty;
                return ServiceResult<bool>.Fail(
                    ServiceErrorCode.Conflict,
                    $"{shift.ShiftName} still has employees: {string.Join(", ", names.Take(NamesInMessage))}{more}. Move them to another shift first.");
            }

            db.Shifts.Remove(shift);
            AddAudit(db, auth, companyId, "DELETE", shiftId, Describe(shift), new { }, now);
            return ServiceResult<bool>.Ok(true, auth);
        }, ct);

    /// <summary>Serializable, so a shift cannot be removed while someone else assigns it. Any failure leaves everything as it was.</summary>
    private async Task<ServiceResult<T>> ChangeAsync<T>(
        string? sessionToken,
        long companyId,
        Func<PayrollDbContext, AuthorizationResult, DateTimeOffset, Task<ServiceResult<T>>> change,
        CancellationToken ct)
    {
        AuthorizationResult auth = await AuthorizeAsync(sessionToken, companyId, Permission.ManageConfiguration, ct);
        if (!auth.IsAllowed)
        {
            return ServiceResult<T>.FromAuthorizationFailure(auth);
        }

        return await ConcurrentWrite.RunAsync(async () =>
        {
            await using var db = _contextFactory();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            ServiceResult<T> result = await change(db, auth, _timeProvider.GetUtcNow());
            if (result.IsSuccess)
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            return result;
        });
    }

    private Task<AuthorizationResult> AuthorizeAsync(string? sessionToken, long companyId, Permission permission, CancellationToken ct) =>
        authorization.AuthorizeAsync(sessionToken, permission, targetCompanyId: companyId, ct: ct);

    private static ServiceResult<T> Invalid<T>(string message) => ServiceResult<T>.Fail(ServiceErrorCode.ValidationError, message);

    private static ServiceResult<T> NotFound<T>() =>
        ServiceResult<T>.Fail(ServiceErrorCode.NotFound, "This shift was not found in the active company.");

    private static object Describe(ShiftEntity shift) => new
    {
        name = shift.ShiftName,
        shift_start = ShiftTimes.TimeText(shift.StartMinute),
        shift_end = ShiftTimes.TimeText(shift.EndMinute),
        break_start = ShiftTimes.TimeText(shift.BreakStartMinute),
        break_minutes = shift.BreakMinutes
    };

    private static void AddAudit(
        PayrollDbContext db,
        AuthorizationResult auth,
        long companyId,
        string action,
        long shiftId,
        object? oldValues,
        object newValues,
        DateTimeOffset now) =>
        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor!.EmployeeId,
            CompanyId = companyId,
            Module = PayrollConfigurationService.AuditModuleConfig,
            Action = action,
            TableName = "shifts",
            RecordId = shiftId,
            OldValues = oldValues is null ? null : JsonSerializer.Serialize(oldValues),
            NewValues = JsonSerializer.Serialize(newValues),
            CreatedAt = now
        });
}
