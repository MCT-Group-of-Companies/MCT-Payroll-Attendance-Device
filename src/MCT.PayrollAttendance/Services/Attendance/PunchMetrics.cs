using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services.Attendance;

/// <summary>What one day's punches mean against the employee's shift. Late and undertime are exact; payroll applies the grace period.</summary>
public sealed record PunchMetrics(
    string Status,
    decimal DaysWorked,
    int LateMinutes,
    int UndertimeMinutes,
    int OvertimeMinutes,
    int NightMinutes)
{
    private const int Day = ShiftTimes.Day;

    public static PunchMetrics Absent { get; } = new("ABSENT", 0m, 0, 0, 0, 0);

    /// <summary>A punch is missing or impossible, so the day needs a person to correct it.</summary>
    public static PunchMetrics Unconfirmed { get; } = new("UNCONFIRMED", 0m, 0, 0, 0, 0);

    /// <summary>The settings are only used for the hours that earn night differential.</summary>
    public static PunchMetrics Compute(
        TimeOnly? amIn,
        TimeOnly? amOut,
        TimeOnly? pmIn,
        TimeOnly? pmOut,
        ShiftTimes shift,
        SettingsSnapshot settings) =>
        Compute(amIn, amOut, pmIn, pmOut, null, null, shift, settings);

    /// <summary>
    /// Computes daily metrics for AM/PM punches plus optional dedicated OT In/Out punches.
    /// Post-shift overtime and dedicated overtime are combined by interval union so overlap is never double counted.
    /// </summary>
    public static PunchMetrics Compute(
        TimeOnly? amIn,
        TimeOnly? amOut,
        TimeOnly? pmIn,
        TimeOnly? pmOut,
        TimeOnly? otIn,
        TimeOnly? otOut,
        ShiftTimes shift,
        SettingsSnapshot settings)
    {
        bool hasRegular = amIn is not null || amOut is not null || pmIn is not null || pmOut is not null;
        bool hasOtIn = otIn is not null;
        bool hasOtOut = otOut is not null;

        if (!hasRegular && !hasOtIn && !hasOtOut)
        {
            return Absent;
        }

        // Unpaired dedicated overtime punch is incomplete and requires review.
        if (hasOtIn != hasOtOut)
        {
            return Unconfirmed;
        }

        int nightStart = (int)settings[PayrollSettingCatalog.NightStart];
        int nightEnd = After(nightStart, (int)settings[PayrollSettingCatalog.NightEnd]);

        // Overtime-only record (no AM/PM punches, valid paired OT In/Out).
        if (!hasRegular)
        {
            int otOnlyStart = otIn!.Value.Hour * 60 + otIn.Value.Minute;
            int otOnlyEnd = otOut!.Value.Hour * 60 + otOut.Value.Minute;
            if (otOnlyEnd <= otOnlyStart)
            {
                otOnlyEnd += Day;
            }

            int otOnlyDuration = otOnlyEnd - otOnlyStart;
            if (otOnlyDuration is <= 0 or > ShiftTimes.LongestShift)
            {
                return Unconfirmed;
            }

            int otOnlyNight = ComputeNightMinutes([(otOnlyStart, otOnlyEnd)], nightStart, nightEnd);
            return new PunchMetrics("OVERTIME_ONLY", 0m, 0, 0, otOnlyDuration, otOnlyNight);
        }

        int start = shift.Start;
        int end = After(start, shift.End);
        int breakStart = After(start, shift.BreakStart);
        int breakEnd = breakStart + shift.BreakMinutes;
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
        if (spans.Count == 0 || spans[^1].Out - spans[0].In is <= 0 or > ShiftTimes.LongestShift)
        {
            return Unconfirmed;
        }

        int firstIn = spans[0].In;
        int lastOut = spans[^1].Out;

        (int In, int Out)? dedicatedOt = null;
        if (hasOtIn && hasOtOut)
        {
            int otStart = otIn!.Value.Hour * 60 + otIn.Value.Minute;
            if (otStart < firstIn - Day / 4)
            {
                otStart += Day;
            }
            else if (firstIn < Day / 4 && otStart > firstIn + Day / 2)
            {
                otStart -= Day;
            }

            int otEnd = otOut!.Value.Hour * 60 + otOut.Value.Minute;
            while (otEnd <= otStart)
            {
                otEnd += Day;
            }

            int otDuration = otEnd - otStart;
            if (otDuration is <= 0 or > ShiftTimes.LongestShift)
            {
                return Unconfirmed;
            }

            dedicatedOt = (otStart, otEnd);
        }

        int Worked(int from, int to) => spans.Sum(s =>
            Overlap(s.In, s.Out, from, to) - Overlap(Math.Max(s.In, from), Math.Min(s.Out, to), breakStart, breakEnd));

        int scheduled = end - start - (breakEnd - breakStart);
        int regular = Worked(start, end);

        var otIntervals = new List<(int In, int Out)>();
        int postShiftStart = Math.Max(end, firstIn);
        if (lastOut > postShiftStart)
        {
            otIntervals.Add((postShiftStart, lastOut));
        }
        if (dedicatedOt is { } ded)
        {
            otIntervals.Add(ded);
        }

        int overtime = MergeIntervals(otIntervals).Sum(i => i.Out - i.In);

        // Combine regular worked segments (post shift start, excluding unpaid break) with dedicated OT for night diff.
        var nightWorkSegments = new List<(int In, int Out)>();
        foreach (var (sIn, sOut) in spans)
        {
            int clampedIn = Math.Max(sIn, start);
            if (sOut <= clampedIn)
            {
                continue;
            }

            if (breakEnd > breakStart && clampedIn < breakEnd && sOut > breakStart)
            {
                if (clampedIn < breakStart)
                {
                    nightWorkSegments.Add((clampedIn, breakStart));
                }
                if (sOut > breakEnd)
                {
                    nightWorkSegments.Add((breakEnd, sOut));
                }
            }
            else
            {
                nightWorkSegments.Add((clampedIn, sOut));
            }
        }
        if (dedicatedOt is { } dedNight)
        {
            nightWorkSegments.Add(dedNight);
        }

        int night = ComputeNightMinutes(MergeIntervals(nightWorkSegments), nightStart, nightEnd);

        if (Worked(start, breakStart) == 0 || Worked(breakEnd, end) == 0)
        {
            // Only half the shift was attended: pay exactly the share worked, with no separate late or undertime.
            decimal share = Math.Round(regular / (decimal)scheduled, 2, MidpointRounding.AwayFromZero);
            return new PunchMetrics("HALF_DAY", Math.Clamp(share, 0m, 1m), 0, 0, overtime, night);
        }

        int late = Math.Max(0, firstIn - start);
        return new PunchMetrics("PRESENT", 1m, late, Math.Max(0, scheduled - regular - late), overtime, night);
    }

    public static decimal Hours(int minutes) => Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero);

    public void ApplyTo(AttendanceEntity day)
    {
        day.AttendanceStatus = Status;
        day.DaysWorked = DaysWorked;
        day.LateMinutes = LateMinutes;
        day.UndertimeHours = Hours(UndertimeMinutes);
        day.OvertimeHours = Hours(OvertimeMinutes);
        day.NightMinutes = NightMinutes;
    }

    private static int ComputeNightMinutes(List<(int In, int Out)> mergedSegments, int nightStart, int nightEnd)
    {
        if (mergedSegments.Count == 0)
        {
            return 0;
        }

        int total = 0;
        foreach (int offset in new[] { -Day, 0, Day })
        {
            int wStart = nightStart + offset;
            int wEnd = nightEnd + offset;
            foreach (var (sIn, sOut) in mergedSegments)
            {
                total += Overlap(sIn, sOut, wStart, wEnd);
            }
        }
        return total;
    }

    private static List<(int In, int Out)> MergeIntervals(List<(int In, int Out)> intervals)
    {
        if (intervals.Count <= 1)
        {
            return intervals;
        }

        var ordered = intervals.OrderBy(i => i.In).ThenBy(i => i.Out).ToList();
        var merged = new List<(int In, int Out)> { ordered[0] };
        for (int i = 1; i < ordered.Count; i++)
        {
            var last = merged[^1];
            var next = ordered[i];
            if (next.In <= last.Out)
            {
                merged[^1] = (last.In, Math.Max(last.Out, next.Out));
            }
            else
            {
                merged.Add(next);
            }
        }
        return merged;
    }

    private static int After(int start, int minute) => minute <= start ? minute + Day : minute;

    private static int Overlap(int from, int to, int start, int end) => Math.Max(0, Math.Min(to, end) - Math.Max(from, start));
}
