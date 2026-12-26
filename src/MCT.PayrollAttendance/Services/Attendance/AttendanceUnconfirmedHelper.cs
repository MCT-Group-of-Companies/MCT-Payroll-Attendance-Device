using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services.Attendance;

/// <summary>
/// Shared helper for computing working days and unconfirmed attendance days from employees.working_days,
/// company holidays, and employees.date_hired without inserting placeholder rows.
/// </summary>
internal static class AttendanceUnconfirmedHelper
{
    public static bool IsRestDay(string? workingDays, DateOnly date) =>
        !string.IsNullOrEmpty(workingDays)
        && workingDays.Length == 7
        && workingDays[(int)date.DayOfWeek] != '1';

    public static List<DateOnly> GetScheduledWorkingDays(
        DateOnly periodStart,
        DateOnly periodEnd,
        string? workingDays,
        DateOnly dateHired,
        IReadOnlySet<DateOnly> holidays)
    {
        var days = new List<DateOnly>();
        for (DateOnly d = periodStart; d <= periodEnd; d = d.AddDays(1))
        {
            if (d < dateHired)
            {
                continue;
            }
            if (IsRestDay(workingDays, d))
            {
                continue;
            }
            if (holidays.Contains(d))
            {
                continue;
            }
            days.Add(d);
        }
        return days;
    }

    /// <summary>
    /// Counts total unconfirmed attendance days for an active company payroll period inside an active DbContext/transaction:
    /// existing UNCONFIRMED attendance rows plus dynamically missing scheduled working days for ACTIVE EMPLOYEE records.
    /// </summary>
    public static async Task<int> CountUnconfirmedAttendanceAsync(
        PayrollDbContext db,
        long companyId,
        PayrollPeriod period,
        CancellationToken ct)
    {
        HashSet<DateOnly> holidays = (await db.Holidays
            .AsNoTracking()
            .Where(h => h.CompanyId == companyId && h.HolidayDate >= period.Start && h.HolidayDate <= period.End)
            .Select(h => h.HolidayDate)
            .ToListAsync(ct))
            .ToHashSet();

        var activeEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => e.Role == AuthRepository.RoleEmployee
                && e.Status == "ACTIVE"
                && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
            .Select(e => new { e.EmployeeId, e.WorkingDays, e.DateHired })
            .ToListAsync(ct);

        var recorded = await db.AttendanceRecords
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId
                && a.AttendanceDate >= period.Start
                && a.AttendanceDate <= period.End)
            .Select(a => new { a.EmployeeId, a.AttendanceDate, a.AttendanceStatus })
            .ToListAsync(ct);

        int explicitUnconfirmed = recorded.Count(a =>
            string.Equals(a.AttendanceStatus, PunchMetrics.Unconfirmed.Status, StringComparison.OrdinalIgnoreCase));

        var recordedKeys = recorded
            .Select(a => (a.EmployeeId, a.AttendanceDate))
            .ToHashSet();

        int virtualUnconfirmed = 0;
        foreach (var emp in activeEmployees)
        {
            foreach (DateOnly day in GetScheduledWorkingDays(period.Start, period.End, emp.WorkingDays, emp.DateHired, holidays))
            {
                if (!recordedKeys.Contains((emp.EmployeeId, day)))
                {
                    virtualUnconfirmed++;
                }
            }
        }

        return explicitUnconfirmed + virtualUnconfirmed;
    }
}
