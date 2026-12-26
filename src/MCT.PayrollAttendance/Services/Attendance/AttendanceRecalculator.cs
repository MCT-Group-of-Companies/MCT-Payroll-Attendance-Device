using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services.Attendance;

/// <summary>What a shift change did to days already recorded.</summary>
public sealed record RecalculationResult(int DaysChanged, int DaysUnconfirmed)
{
    public static RecalculationResult None { get; } = new(0, 0);

    /// <summary>For the message after saving. Empty when no recorded day was affected.</summary>
    public string Summary =>
        (DaysChanged > 0 ? $"\n\nAttendance worked out again for {Days(DaysChanged)} in payrolls that are not approved." : string.Empty)
        + (DaysUnconfirmed > 0 ? $"\n\n{Days(DaysUnconfirmed)} still need{(DaysUnconfirmed == 1 ? "s" : string.Empty)} correcting on the Attendance page." : string.Empty);

    private static string Days(int count) => count == 1 ? "1 day" : $"{count} days";
}

/// <summary>Works out recorded days again after a shift or an assignment changes. Days in approved payrolls are never touched.</summary>
public static class AttendanceRecalculator
{
    /// <summary>Call inside the transaction that changes the shift.</summary>
    public static async Task<RecalculationResult> RunAsync(
        PayrollDbContext db,
        long companyId,
        ShiftEntity shift,
        IReadOnlyCollection<long> employeeIds,
        long actorId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (employeeIds.Count == 0)
        {
            return RecalculationResult.None;
        }

        var locked = await PayrollPeriodStore.LockedRangesAsync(db, companyId, ct);
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        List<AttendanceEntity> days = (await db.AttendanceRecords
                .Include(a => a.Employee)
                .Where(a => a.CompanyId == companyId && employeeIds.Contains(a.EmployeeId))
                .ToListAsync(ct))
            .Where(a => !locked.Any(l => l.Start <= a.AttendanceDate && l.End >= a.AttendanceDate))
            .ToList();
        if (days.Count == 0)
        {
            return RecalculationResult.None;
        }

        ShiftTimes times = ShiftTimes.Of(shift);
        foreach (AttendanceEntity day in days)
        {
            day.ScheduledMinutes = times.WorkingMinutes;

            // A projected or typed day has no punches to work from, and an unconfirmed one needs a person to correct it.
            bool hasPunches = day.AmIn is not null || day.AmOut is not null || day.PmIn is not null || day.PmOut is not null
                || day.OtIn is not null || day.OtOut is not null;
            if (hasPunches && !day.IsProjected && day.AttendanceStatus != PunchMetrics.Unconfirmed.Status)
            {
                PunchMetrics
                    .Compute(day.AmIn, day.AmOut, day.PmIn, day.PmOut, day.OtIn, day.OtOut, times, PaySchedule.SettingsFor(day.AttendanceDate, history))
                    .ApplyTo(day);
            }
        }

        db.ChangeTracker.DetectChanges();
        List<AttendanceEntity> changed = days.Where(d => db.Entry(d).State == EntityState.Modified).ToList();
        foreach (AttendanceEntity day in changed)
        {
            day.UpdatedAt = now;
        }

        var result = new RecalculationResult(changed.Count, days.Count(d => d.AttendanceStatus == PunchMetrics.Unconfirmed.Status));
        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = actorId,
            CompanyId = companyId,
            Module = AttendanceImportService.AuditModuleAttendance,
            Action = "RECALCULATE",
            TableName = "attendance",
            RecordId = shift.ShiftId,
            NewValues = JsonSerializer.Serialize(new
            {
                shift = shift.ShiftName,
                hours = times.Hours,
                employees = days.Select(d => d.Employee.EmployeeCode).Distinct().Order().ToList(),
                days_changed = result.DaysChanged,
                days_unconfirmed = result.DaysUnconfirmed
            }),
            CreatedAt = now
        });
        return result;
    }
}
