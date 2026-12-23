using System.Globalization;

namespace MCT.PayrollAttendance.Models;

/// <summary>
/// Represents a single employee's daily attendance record generated from biometrics CSV or default seed data.
/// </summary>
public sealed record AttendanceRecord(
    string EmployeeId,
    string Initials,
    string EmployeeName,
    string Role,
    string Company,
    DateTime Date,
    TimeSpan? AmIn,
    TimeSpan? AmOut,
    TimeSpan? PmIn,
    TimeSpan? PmOut,
    int OvertimeMinutes,
    int LateMinutes,
    double WorkedHours,
    string Location,
    string Status,
    string Source = "Biometrics CSV",
    int UndertimeMinutes = 0,
    string Remarks = "",
    decimal? DaysWorked = null,
    int NightMinutes = 0)
{
    /// <summary>A clock-in or clock-out is missing, so the day must be corrected before payroll can be approved.</summary>
    public bool IsUnconfirmed => Status.Equals("Unconfirmed", StringComparison.OrdinalIgnoreCase);

    public string FormattedDate => FormatOrdinalDate(Date);

    public string ClockWindowAm => FormatWindow(AmIn, AmOut);

    public string ClockWindowPm => FormatWindow(PmIn, PmOut);

    public string ClockWindowCombined => (AmIn, PmOut) switch
    {
        (not null, not null) => $"{FormatTime(AmIn.Value)} - {FormatTime(PmOut.Value)}",
        (not null, null) when AmOut is not null => ClockWindowAm,
        (null, not null) when PmIn is not null => ClockWindowPm,
        _ => "-"
    };

    public string OvertimeDisplay => FormatDuration(OvertimeMinutes);

    public string UndertimeDisplay => FormatDuration(UndertimeMinutes);

    public static string FormatWindow(TimeSpan? start, TimeSpan? end)
    {
        if (start is null && end is null)
        {
            return "-";
        }

        string s = start is not null ? FormatTime(start.Value) : "--";
        string e = end is not null ? FormatTime(end.Value) : "--";
        return $"{s} - {e}";
    }

    public static string FormatTime(TimeSpan time)
    {
        var dt = DateTime.Today.Add(time);
        return dt.ToString("h:mm tt", CultureInfo.InvariantCulture);
    }

    public static string FormatDuration(int totalMinutes)
    {
        if (totalMinutes <= 0)
        {
            return "-";
        }

        int hrs = totalMinutes / 60;
        int mins = totalMinutes % 60;
        if (hrs > 0 && mins > 0)
        {
            return $"{hrs}hr{(hrs > 1 ? "s" : "")} {mins} min";
        }
        if (hrs > 0)
        {
            return $"{hrs}hr{(hrs > 1 ? "s" : "")}";
        }
        return $"{mins} mins";
    }

    public static string FormatOrdinalDate(DateTime date)
    {
        int day = date.Day;
        string suffix = (day % 100) switch
        {
            11 or 12 or 13 => "th",
            _ => (day % 10) switch
            {
                1 => "st",
                2 => "nd",
                3 => "rd",
                _ => "th"
            }
        };
        return $"{day}{suffix} {date:MMMM yyyy}";
    }
}

public sealed record AttendanceSummaryStats(
    int PresentDays,
    int LateDays,
    int EarlyDays,
    int AbsentDays,
    double AvgWorkHours,
    int AvgOvertimeMinutes,
    int TotalLateMinutes,
    int TotalOvertimeMinutes,
    int TotalUndertimeMinutes = 0);

public sealed record ShiftScheduleConfig(
    TimeSpan AmStart,
    TimeSpan AmEnd,
    TimeSpan PmStart,
    TimeSpan PmEnd,
    int GracePeriodMinutes = 5)
{
    public static ShiftScheduleConfig Standard { get; } = new(
        new TimeSpan(8, 0, 0),
        new TimeSpan(12, 0, 0),
        new TimeSpan(13, 0, 0),
        new TimeSpan(17, 0, 0),
        GracePeriodMinutes: 5);
}
