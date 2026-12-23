using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Tests;

/// <summary>Holiday, rest day, night, and clock-time rules. Dec 16-31, 2026; 1,000 a day is 125 an hour.</summary>
public sealed class PremiumPayTests : PayrollTestBase
{
    private static readonly DateOnly Christmas = new(2026, 12, 25); // Friday
    private const int Saturday = 19;

    private static PayrollResult Pay(
        string salaryType,
        AttendanceRecord[] days,
        (DateOnly Date, HolidayType Type)? holiday = null,
        params (string Key, decimal Value)[] settings) =>
        PayrollCalculator.Compute(
            Employee(salaryType, salaryType == "DAILY" ? 1000m : 22000m) with { WorkingDays = [false, true, true, true, true, true, false] },
            days,
            Rules() with
            {
                Settings = new SettingsSnapshot(settings.ToDictionary(s => s.Key, s => s.Value)),
                Holidays = holiday is { } h ? new Dictionary<DateOnly, HolidayType> { [h.Date] = h.Type } : new Dictionary<DateOnly, HolidayType>()
            });

    [Theory]
    [InlineData("MONTHLY")]
    [InlineData("DAILY")]
    public void HolidayWorked_IsNormalPayUntilTheCompanyChangesIt(string salaryType)
    {
        AttendanceRecord[] days = [Day(25)];
        Assert.Equal(0m, Pay(salaryType, days, (Christmas, HolidayType.Regular)).HolidayPay);
        Assert.Equal(0m, Pay(salaryType, days, (Christmas, HolidayType.Special)).HolidayPay);
        Assert.Equal(1000m, Pay(salaryType, days, (Christmas, HolidayType.Regular), (PayrollSettingCatalog.RegularHolidayMultiplier, 2m)).HolidayPay);
        Assert.Equal(300m, Pay(salaryType, days, (Christmas, HolidayType.Special), (PayrollSettingCatalog.SpecialHolidayMultiplier, 1.3m)).HolidayPay);
    }

    [Fact]
    public void HolidayNotWorked_IsNeverAnAbsenceAndPaysDailyStaffForRegularHolidays()
    {
        AttendanceRecord[] days = [Day(16), Day(25, worked: 0m)];
        Assert.Equal(0m, Pay("MONTHLY", days, (Christmas, HolidayType.Special)).AttendanceDeduction);
        Assert.Equal(1000m, Pay("DAILY", days, (Christmas, HolidayType.Regular)).HolidayPay);
        Assert.Equal(0m, Pay("DAILY", days, (Christmas, HolidayType.Special)).HolidayPay);
        Assert.Equal(0m, Pay("DAILY", [], (Christmas, HolidayType.Regular)).GrossPay);
    }

    [Theory]
    [InlineData("MONTHLY", 11000)]
    [InlineData("DAILY", 0)]
    public void RestDayWorked_AddsPremiumPayAndPremiumOvertime(string salaryType, decimal basic)
    {
        PayrollResult pay = Pay(salaryType, [Day(Saturday, overtime: 60)]);
        Assert.Equal(basic, pay.BasicPay);
        Assert.Equal(1300m, pay.RestDayPay);
        Assert.Equal(211.25m, pay.OvertimePay); // 125 x 1.3 x 1.3
        Assert.Equal(0m, Pay(salaryType, [Day(Saturday, worked: 0m)]).AttendanceDeduction);
    }

    [Fact]
    public void HolidayOnRestDay_UsesItsOwnRate()
    {
        var date = new DateOnly(2026, 12, Saturday);
        Assert.Equal(2600m, Pay("MONTHLY", [Day(Saturday)], (date, HolidayType.Regular),
            (PayrollSettingCatalog.RegularHolidayRestDayMultiplier, 2.6m)).RestDayPay);
    }

    [Fact]
    public void NightHours_AddTheNightDifferential()
    {
        Assert.Equal(25m, Pay("MONTHLY", [Day(16) with { NightMinutes = 120 }]).NightDifferential);
        Assert.Equal(0m, Pay("MONTHLY", [Day(16) with { NightMinutes = 120 }], null, (PayrollSettingCatalog.NightDifferentialRate, 0m)).NightDifferential);
    }

    private static PunchMetrics Punch(string? amIn, string? amOut, string? pmIn, string? pmOut, SettingsSnapshot? settings = null)
    {
        static TimeOnly? T(string? text) => text is null ? null : TimeOnly.Parse(text);
        return PunchMetrics.Compute(T(amIn), T(amOut), T(pmIn), T(pmOut), settings ?? SettingsSnapshot.Defaults);
    }

    [Fact]
    public void Punches_BecomeLateUndertimeOvertimeHalfDayAbsentOrUnconfirmed()
    {
        Assert.Equal(new PunchMetrics("PRESENT", 1m, 20, 0, 60, 0), Punch("08:20", "12:00", "13:00", "18:00"));
        Assert.Equal(new PunchMetrics("PRESENT", 1m, 0, 90, 0, 0), Punch("08:00", null, null, "15:30"));
        Assert.Equal(new PunchMetrics("HALF_DAY", 0.5m, 0, 0, 0, 0), Punch("08:00", "12:00", null, null));
        Assert.Equal(PunchMetrics.Absent, Punch(null, null, null, null));
        Assert.Equal(PunchMetrics.Unconfirmed, Punch("08:00", null, null, null));
        Assert.Equal(PunchMetrics.Unconfirmed, Punch(null, null, null, "17:00"));
    }

    [Fact]
    public void Punches_OvernightShift_CountsNightHoursWithoutTheBreak()
    {
        var night = new SettingsSnapshot(new Dictionary<string, decimal>
        {
            [PayrollSettingCatalog.ShiftStart] = 22 * 60,
            [PayrollSettingCatalog.ShiftEnd] = 7 * 60,
            [PayrollSettingCatalog.BreakStart] = 2 * 60
        });
        Assert.Equal(new PunchMetrics("PRESENT", 1m, 0, 0, 0, 420), Punch("22:00", null, null, "07:00", night));
        Assert.Equal(new PunchMetrics("PRESENT", 1m, 10, 0, 30, 410), Punch("22:10", null, null, "07:30", night));
    }
}
