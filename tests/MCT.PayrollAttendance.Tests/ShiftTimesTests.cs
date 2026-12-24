using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Services.Attendance;

namespace MCT.PayrollAttendance.Tests;

public class ShiftTimesTests
{
    [Theory]
    [InlineData(480, 1020, 720, 60, 480, false)]
    [InlineData(1320, 360, 120, 60, 420, true)]
    [InlineData(1320, 360, 0, 0, 480, true)]
    [InlineData(0, 480, 240, 30, 450, false)]
    [InlineData(960, 0, 1200, 60, 420, true)]
    public void WorkingMinutes_AreTheShiftLessItsBreak(int start, int end, int breakStart, int breakMinutes, int working, bool nextDay)
    {
        var times = new ShiftTimes(start, end, breakStart, breakMinutes);
        Assert.Null(times.Problem());
        Assert.Equal((working, nextDay), (times.WorkingMinutes, times.EndsNextDay));
    }

    [Theory]
    [InlineData(480, 480, 720, 0, "same time")]
    [InlineData(480, 180, 720, 60, "18 hours")]
    [InlineData(480, 1020, 1020, 60, "break")]
    [InlineData(480, 1020, 990, 60, "break")]
    [InlineData(480, 1020, 480, 60, "break")]
    [InlineData(480, 1020, 720, 181, "break")]
    [InlineData(480, 1020, 720, -1, "break")]
    [InlineData(480, 530, 720, 0, "")]
    [InlineData(480, 1440, 720, 0, "12:00 AM")]
    public void Problem_ExplainsTimesThatCannotBeUsed(int start, int end, int breakStart, int breakMinutes, string text) =>
        Assert.Contains(text, new ShiftTimes(start, end, breakStart, breakMinutes).Problem());

    [Fact]
    public void NewCompanies_StartWithADayShift()
    {
        ShiftEntity first = ShiftEntity.First(default);
        Assert.Equal(("Shift 1", true), (first.ShiftName, first.IsDefault));
        Assert.Equal(("8:00 AM to 5:00 PM", 480), (ShiftTimes.Standard.Hours, ShiftTimes.Standard.WorkingMinutes));
    }
}
