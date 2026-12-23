using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Tests;

public class PayrollConfigAndModulesTests
{
    [Fact]
    public void AttendanceMetrics_ComputesUndertime()
    {
        var schedule = ShiftScheduleConfig.Standard;
        var (worked, late, undertime, ot, status) = AttendanceCsvImportService.ComputeMetricsForTimes(
            new TimeSpan(8, 0, 0),
            new TimeSpan(12, 0, 0),
            new TimeSpan(13, 0, 0),
            new TimeSpan(15, 30, 0),
            schedule);

        Assert.Equal(6.5, worked);
        Assert.Equal(0, late);
        Assert.Equal(90, undertime);
        Assert.Equal(0, ot);
        Assert.Equal("Early", status);
    }
}
