using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Tests;

public class PayslipServiceTests
{
    private static EmployeeRecord CreateSampleEmployee() =>
        new(
            "EMP-2026-001",
            "BB",
            "Bianca Bautista",
            "MCT Hotel",
            "Morning",
            "Active",
            new DateTime(2024, 1, 15),
            "bianca@mct.com",
            30000m,
            4000m,
            [false, true, true, true, true, true, false],
            HasSss: true,
            HasPhilHealth: true,
            HasPagIbig: true);

    [Fact]
    public void ComputeSemiMonthlyPayslip_CalculatesExpectedBreakdown()
    {
        var employee = CreateSampleEmployee();

        var breakdown = PayslipDocumentService.ComputeSemiMonthlyPayslip(employee);

        Assert.Equal(15000m, breakdown.BasicSemi);
        Assert.Equal(2000m, breakdown.AllowSemi);
        Assert.Equal(17000m, breakdown.GrossSemi);
        Assert.Equal(14535m, breakdown.NetSemi);
        Assert.Equal(2465m, breakdown.DeductionsSemi);
    }

    [Fact]
    public void BuildPayslipCsvAndHtml_IncludeEmployeeAndPeriodDetails()
    {
        var employee = CreateSampleEmployee();

        string csv = PayslipDocumentService.BuildPayslipCsv(employee, "PS-2025-05A-001", "May 1 – May 15, 2025", "May 15, 2025", "Pending");
        string html = PayslipDocumentService.BuildPayslipHtml(employee, "PS-2025-05A-001", "May 1 – May 15, 2025", "May 15, 2025", forWord: false, "Released");

        Assert.Contains("PS-2025-05A-001", csv);
        Assert.Contains("Bianca Bautista", csv);
        Assert.Contains("14535.00", csv);
        Assert.Contains("Pending", csv);

        Assert.Contains("OFFICIAL EMPLOYEE PAYSLIP", html);
        Assert.Contains("PS-2025-05A-001", html);
        Assert.Contains("Bianca Bautista", html);
        Assert.Contains("Released", html);
    }

    [Fact]
    public void ComputeSemiMonthlyPayslip_ReducesDeductionsWhenBenefitsOptedOut()
    {
        var withBenefits = CreateSampleEmployee();
        var withoutBenefits = withBenefits with { HasSss = false, HasPhilHealth = false, HasPagIbig = false };

        var fullBreakdown = PayslipDocumentService.ComputeSemiMonthlyPayslip(withBenefits);
        var noBenefitsBreakdown = PayslipDocumentService.ComputeSemiMonthlyPayslip(withoutBenefits);

        Assert.True(noBenefitsBreakdown.DeductionsSemi < fullBreakdown.DeductionsSemi);
        Assert.True(noBenefitsBreakdown.NetSemi > fullBreakdown.NetSemi);
    }

    [Fact]
    public void ContributionHelpers_UseCustomAmountsAndZeroOutOptedOutBenefits()
    {
        var emp = CreateSampleEmployee() with
        {
            HasSss = true,
            SssAmount = 900m,
            HasPhilHealth = false,
            PhilHealthAmount = 500m,
            HasPagIbig = true,
            PagIbigAmount = 150m
        };

        Assert.Equal(900m, EmployeeDirectoryService.GetSssContribution(emp));
        Assert.Equal(0m, EmployeeDirectoryService.GetPhilHealthContribution(emp));
        Assert.Equal(150m, EmployeeDirectoryService.GetPagIbigContribution(emp));
    }
}
