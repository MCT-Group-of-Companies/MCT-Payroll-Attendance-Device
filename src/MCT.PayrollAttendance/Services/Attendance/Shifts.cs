using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Services.Attendance;

/// <summary>One shift's times in minutes after midnight. An end that is not later than the start is the next day.</summary>
public readonly record struct ShiftTimes(int Start, int End, int BreakStart, int BreakMinutes)
{
    public const int Day = 24 * 60;
    public const int LongestShift = 18 * 60;
    public const int ShortestWork = 60;
    public const int LongestBreak = 180;

    /// <summary>What a new company starts with.</summary>
    public static ShiftTimes Standard { get; } = Of(ShiftEntity.First(default));

    public static ShiftTimes Of(ShiftEntity shift) => new(shift.StartMinute, shift.EndMinute, shift.BreakStartMinute, shift.BreakMinutes);

    public bool EndsNextDay => End <= Start;

    /// <summary>Pay for the day covers these minutes: the whole shift less the break.</summary>
    public int WorkingMinutes => FullMinutes - BreakMinutes;

    public string Hours => $"{TimeText(Start)} to {TimeText(End)}";

    private int FullMinutes => After(Start, End);

    /// <summary>What is wrong with these times, or null when they can be used.</summary>
    public string? Problem()
    {
        if (new[] { Start, End, BreakStart }.Any(m => m is < 0 or >= Day))
        {
            return "Enter times from 12:00 AM to 11:59 PM.";
        }
        if (Start == End)
        {
            return "The shift cannot start and end at the same time.";
        }
        if (FullMinutes > LongestShift)
        {
            return "A shift can be at most 18 hours long.";
        }
        if (BreakMinutes is < 0 or > LongestBreak)
        {
            return "The break must be from 0 to 180 minutes.";
        }
        int breakAt = After(Start, BreakStart);
        if (BreakMinutes > 0 && (breakAt == 0 || breakAt + BreakMinutes >= FullMinutes))
        {
            return "The break must start and end inside the shift.";
        }
        return WorkingMinutes < ShortestWork ? "A shift needs at least 1 working hour." : null;
    }

    public static string TimeText(int minute) => AttendanceRecord.FormatTime(TimeSpan.FromMinutes(minute));

    private static int After(int start, int minute) => (minute - start + Day) % Day;
}

/// <summary>One company's shifts, for finding the one an employee works.</summary>
public sealed class CompanyShifts
{
    private readonly long _companyId;
    private readonly List<ShiftEntity> _shifts;

    private CompanyShifts(long companyId, List<ShiftEntity> shifts) => (_companyId, _shifts) = (companyId, shifts);

    public static async Task<CompanyShifts> LoadAsync(PayrollDbContext db, long companyId, CancellationToken ct) =>
        new(companyId, await db.Shifts.AsNoTracking().Where(s => s.CompanyId == companyId).ToListAsync(ct));

    public ShiftEntity Default =>
        DefaultOrNull
        ?? throw new InvalidOperationException($"Company {_companyId} has no default shift. Run the latest database update.");

    public ShiftEntity? DefaultOrNull => _shifts.FirstOrDefault(s => s.IsDefault);

    public ShiftEntity? Find(long? shiftId) => _shifts.FirstOrDefault(s => s.ShiftId == shiftId);

    /// <summary>The employee's shift, or the company's default when none is set.</summary>
    public ShiftEntity For(long? shiftId) => Find(shiftId) ?? Default;

    /// <summary>Same as <see cref="For"/>, returning null when the company has no shifts seeded yet.</summary>
    public ShiftEntity? ForOrNull(long? shiftId) => Find(shiftId) ?? DefaultOrNull;
}
