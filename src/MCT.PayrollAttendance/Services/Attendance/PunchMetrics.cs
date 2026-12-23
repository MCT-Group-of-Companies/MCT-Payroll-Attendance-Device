using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services.Attendance;

/// <summary>What one day's punches mean against the company's shift. Late and undertime are exact; payroll applies the grace period.</summary>
public sealed record PunchMetrics(
    string Status,
    decimal DaysWorked,
    int LateMinutes,
    int UndertimeMinutes,
    int OvertimeMinutes,
    int NightMinutes)
{
    private const int Day = 24 * 60;
    private const int LongestShift = 18 * 60;

    public static PunchMetrics Absent { get; } = new("ABSENT", 0m, 0, 0, 0, 0);

    /// <summary>A punch is missing or impossible, so the day needs a person to correct it.</summary>
    public static PunchMetrics Unconfirmed { get; } = new("UNCONFIRMED", 0m, 0, 0, 0, 0);

    public static PunchMetrics Compute(TimeOnly? amIn, TimeOnly? amOut, TimeOnly? pmIn, TimeOnly? pmOut, SettingsSnapshot settings)
    {
        if (amIn is null && amOut is null && pmIn is null && pmOut is null)
        {
            return Absent;
        }

        int start = (int)settings[PayrollSettingCatalog.ShiftStart];
        int end = After(start, (int)settings[PayrollSettingCatalog.ShiftEnd]);
        int breakStart = After(start, (int)settings[PayrollSettingCatalog.BreakStart]);
        int breakEnd = breakStart + (int)settings[PayrollSettingCatalog.BreakMinutes];
        if (breakEnd >= end)
        {
            breakStart = breakEnd = (start + end) / 2;
        }

        // The first punch belongs to the shift start nearest to it; each later punch comes after the one before.
        var punches = new int?[4];
        int? previous = null;
        TimeOnly?[] raw = [amIn, amOut, pmIn, pmOut];
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] is not { } time)
            {
                continue;
            }
            int minute = time.Hour * 60 + time.Minute;
            if (previous is null)
            {
                minute += minute < start - Day / 2 ? Day : start < Day / 4 && minute > start + Day / 2 ? -Day : 0;
            }
            else if (minute < previous)
            {
                minute += Day * ((previous.Value - minute + Day - 1) / Day);
            }
            punches[i] = previous = minute;
        }

        List<(int In, int Out)> spans = punches switch
        {
            [{ } a, { } b, { } c, { } d] => [(a, b), (c, d)],
            [{ } a, { } b, null, null] => [(a, b)],
            [null, null, { } c, { } d] => [(c, d)],
            [{ } a, _, _, { } d] => [(a, d)],
            _ => []
        };
        if (spans.Count == 0 || spans[^1].Out - spans[0].In is <= 0 or > LongestShift)
        {
            return Unconfirmed;
        }

        int Worked(int from, int to) => spans.Sum(s =>
            Overlap(s.In, s.Out, from, to) - Overlap(Math.Max(s.In, from), Math.Min(s.Out, to), breakStart, breakEnd));

        int firstIn = spans[0].In;
        int lastOut = spans[^1].Out;
        int scheduled = end - start - (breakEnd - breakStart);
        int regular = Worked(start, end);
        int overtime = Math.Max(0, lastOut - Math.Max(end, firstIn));

        int nightStart = (int)settings[PayrollSettingCatalog.NightStart];
        int nightEnd = After(nightStart, (int)settings[PayrollSettingCatalog.NightEnd]);
        int night = new[] { -Day, 0, Day }.Sum(offset =>
            Worked(Math.Max(nightStart + offset, start), Math.Max(nightEnd + offset, start)));

        if (Worked(start, breakStart) == 0 || Worked(breakEnd, end) == 0)
        {
            // Only half the shift was attended: pay exactly the share worked, with no separate late or undertime.
            decimal share = Math.Round(regular / (decimal)scheduled, 2, MidpointRounding.AwayFromZero);
            return new PunchMetrics("HALF_DAY", Math.Clamp(share, 0m, 1m), 0, 0, overtime, night);
        }

        int late = Math.Max(0, firstIn - start);
        return new PunchMetrics("PRESENT", 1m, late, Math.Max(0, scheduled - regular - late), overtime, night);
    }

    private static int After(int start, int minute) => minute <= start ? minute + Day : minute;

    private static int Overlap(int from, int to, int start, int end) => Math.Max(0, Math.Min(to, end) - Math.Max(from, start));
}
