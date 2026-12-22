using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Data.Repositories;

/// <summary>
/// Repository for daily attendance records stored in PostgreSQL.
/// </summary>
public sealed class AttendanceRepository
{
    private readonly Func<PayrollDbContext> _contextFactory;

    public AttendanceRepository(Func<PayrollDbContext>? contextFactory = null)
    {
        _contextFactory = contextFactory ?? DbContextFactory.Create;
    }

    public async Task<IReadOnlyList<AttendanceRecord>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var rows = await db.AttendanceRecords
            .AsNoTracking()
            .Include(a => a.Employee)
            .Include(a => a.Company)
            .OrderByDescending(a => a.AttendanceDate)
            .ThenBy(a => a.Employee.EmployeeName)
            .ToListAsync(ct);

        return rows.Select(MapToRecord).ToList();
    }

    public async Task<IReadOnlyList<AttendanceRecord>> GetByEmployeeCodeAsync(
        string employeeCode,
        CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var rows = await db.AttendanceRecords
            .AsNoTracking()
            .Include(a => a.Employee)
            .Include(a => a.Company)
            .Where(a => a.Employee.EmployeeCode == employeeCode)
            .OrderByDescending(a => a.AttendanceDate)
            .ToListAsync(ct);

        return rows.Select(MapToRecord).ToList();
    }

    public async Task UpsertBatchAsync(
        IEnumerable<AttendanceRecord> records,
        long recordedByEmployeeId,
        CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var employeesByCode = await db.Employees
            .ToDictionaryAsync(e => e.EmployeeCode, StringComparer.OrdinalIgnoreCase, ct);

        foreach (var rec in records)
        {
            if (!employeesByCode.TryGetValue(rec.EmployeeId, out var emp))
            {
                continue;
            }

            var date = DateOnly.FromDateTime(rec.Date);
            var existing = await db.AttendanceRecords
                .FirstOrDefaultAsync(a => a.EmployeeId == emp.EmployeeId && a.AttendanceDate == date, ct);

            string dbStatus = MapToDbStatus(rec.Status, rec.WorkedHours);
            decimal daysWorked = dbStatus switch
            {
                "PRESENT" => 1.00m,
                "HALF_DAY" => 0.50m,
                _ => 0.00m
            };

            if (existing is null)
            {
                if (!emp.CompanyId.HasValue)
                {
                    continue;
                }

                db.AttendanceRecords.Add(new AttendanceEntity
                {
                    EmployeeId = emp.EmployeeId,
                    CompanyId = emp.CompanyId.Value,
                    AttendanceDate = date,
                    AttendanceStatus = dbStatus,
                    IsProjected = false,
                    DaysWorked = daysWorked,
                    OvertimeHours = Math.Round((decimal)rec.OvertimeMinutes / 60m, 2),
                    UndertimeHours = 0m,
                    LateMinutes = Math.Max(0, rec.LateMinutes),
                    Remarks = rec.Location,
                    RecordedBy = recordedByEmployeeId
                });
            }
            else
            {
                existing.AttendanceStatus = dbStatus;
                existing.DaysWorked = daysWorked;
                existing.OvertimeHours = Math.Round((decimal)rec.OvertimeMinutes / 60m, 2);
                existing.LateMinutes = Math.Max(0, rec.LateMinutes);
                existing.Remarks = rec.Location;
                existing.RecordedBy = recordedByEmployeeId;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static string MapToDbStatus(string uiStatus, double workedHours) =>
        uiStatus.Trim().ToUpperInvariant() switch
        {
            "ABSENT" => "ABSENT",
            "HALF DAY" or "HALF_DAY" => "HALF_DAY",
            "UNCONFIRMED" => "UNCONFIRMED",
            _ => workedHours is > 0 and < 5 ? "HALF_DAY" : "PRESENT"
        };

    private static AttendanceRecord MapToRecord(AttendanceEntity a)
    {
        var parts = a.Employee.EmployeeName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string initials = parts.Length switch
        {
            0 => "??",
            1 => parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant(),
            _ => $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}"
        };

        string status = a.AttendanceStatus switch
        {
            "ABSENT" => "Absent",
            "HALF_DAY" => "Half Day",
            "UNCONFIRMED" => "Unconfirmed",
            _ when a.LateMinutes > 0 => "Late",
            _ => "On Time"
        };

        return new AttendanceRecord(
            EmployeeId: a.Employee.EmployeeCode,
            Initials: initials,
            EmployeeName: a.Employee.EmployeeName,
            Role: a.Employee.Department ?? "Staff",
            Company: a.Company.CompanyName,
            Date: a.AttendanceDate.ToDateTime(TimeOnly.MinValue),
            AmIn: null,
            AmOut: null,
            PmIn: null,
            PmOut: null,
            OvertimeMinutes: (int)Math.Round(a.OvertimeHours * 60m),
            LateMinutes: a.LateMinutes,
            WorkedHours: (double)(a.DaysWorked * 8m),
            Location: a.Remarks ?? "Main Office",
            Status: status,
            Source: a.ImportId.HasValue ? "Biometrics CSV" : "Database");
    }
}
