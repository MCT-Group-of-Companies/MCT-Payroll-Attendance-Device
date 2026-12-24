using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Tests;

public class EmployeeDirectoryTests
{
    [Fact]
    public void ComputeSummary_ReturnsAccurateCounts()
    {
        var refDate = new DateTime(2026, 5, 1);
        var employees = new List<EmployeeRecord>
        {
            new("EMP-1", "AA", "Alice", "MCT Hotel", "Morning", "Active", refDate.AddDays(-10), "a@mct.com", 25000m, 2000m, new bool[7]),
            new("EMP-2", "BB", "Bob", "MCT Corp", "Morning", "Active", refDate.AddDays(-120), "b@mct.com", 25000m, 2000m, new bool[7]),
            new("EMP-3", "CC", "Charlie", "MCT Tech", "Night", "Inactive", refDate.AddDays(-30), "c@mct.com", 25000m, 2000m, new bool[7]),
            new("EMP-4", "DD", "Diana", "MCT Logistics", "Night", "Resigned", refDate.AddDays(-400), "d@mct.com", 25000m, 2000m, new bool[7])
        };

        var summary = EmployeeDirectoryService.ComputeSummary(employees, refDate);

        Assert.Equal(4, summary.TotalEmployees);
        Assert.Equal(2, summary.ActiveEmployees);
        Assert.Equal(2, summary.InactiveEmployees);
        Assert.Equal(2, summary.RecentlyHired);
    }

    [Fact]
    public void Filter_AppliesSearchCompanyStatusTypeAndAdvancedCriteria()
    {
        var employees = EmployeeDirectoryService.CreateDefaultEmployees();

        var byId = EmployeeDirectoryService.Filter(employees, new EmployeeFilterCriteria(Query: "EMP-2026-004"));
        Assert.Single(byId);
        Assert.Equal("Angelo Reyes", byId[0].FullName);

        var byCompanyAndStatus = EmployeeDirectoryService.Filter(employees, new EmployeeFilterCriteria(
            Company: "MCT Corp",
            Status: "Active",
            Shift: "Morning"));
        Assert.Equal(4, byCompanyAndStatus.Count);

        var byNightShift = EmployeeDirectoryService.Filter(employees, new EmployeeFilterCriteria(Shift: "Night"));
        Assert.Equal(5, byNightShift.Count);
    }
}
