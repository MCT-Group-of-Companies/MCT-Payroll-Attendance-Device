using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Tests;

public class PayslipServiceTests
{
    private static Payslip Sample(PayrollState state)
    {
        var employee = new EmployeeRecord(
            "EMP-2026-001", "BB", "Bianca <Bautista>", "MCT Hotel", "Morning", "Active",
            new DateTime(2024, 1, 15), "bianca@mct.com", 30000m, 0m, [false, true, true, true, true, true, false]);
        var period = new PayrollPeriod(new(2026, 12, 16), new(2026, 12, 31), new(2026, 12, 31), 2);
        var pay = new PayrollResult(period, 0m, 15000m,
        [
            new(PayrollItemCodes.Basic, "Basic Pay", 15000m, PayLineKind.Earning),
            new("C1", "Rice, Meal", 1000m, PayLineKind.Earning),
            new("SSS_EE", "SSS", 750m, PayLineKind.Deduction),
            new("SSS_ER", "SSS (employer)", 1500m, PayLineKind.Employer)
        ]);
        var row = new PayrollRow(employee, pay, PayrollAdjustments.None)
        {
            DetailId = 1,
            Saved = new PayslipDetails("EMP-2026-001", "Bianca <Bautista>", "MCT Hotel", "Morning")
        };
        return Payslip.From(new PayrollSheet(period, state, [row]), row);
    }

    [Fact]
    public void Payslip_TakesItsIdPeriodAndStatusFromThePayroll()
    {
        Payslip slip = Sample(PayrollState.Approved);
        Assert.Equal(("PS-2026-12B-EMP-2026-001", "Draft"), (slip.Id, slip.Status));
        Assert.Equal("Released", Sample(PayrollState.Released).Status);
    }

    [Fact]
    public void Csv_ShowsEveryPayLineButNotTheEmployerShare()
    {
        Payslip slip = Sample(PayrollState.Released);
        string csv = PayslipDocumentService.BuildPayslipCsv(slip);

        Assert.Contains("\"Rice, Meal\",1000.00", csv);
        Assert.Contains("\"SSS\",-750.00", csv);
        Assert.Contains("\"Net Take-Home Pay\",15250.00", csv);
        Assert.DoesNotContain("employer", csv, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("\"MCT Hotel - OFFICIAL EMPLOYEE PAYSLIP\"", csv);
        Assert.Contains("Status,\"Released\"", csv);
    }

    [Fact]
    public void DraftCsvFiles_SayDraftAndNotOfficial()
    {
        Payslip slip = Sample(PayrollState.Approved);
        string csv = PayslipDocumentService.BuildPayslipCsv(slip);
        Assert.Contains("Status,\"DRAFT\"", csv);
        Assert.DoesNotContain("OFFICIAL", csv);
        Assert.EndsWith("\"DRAFT\"", PayslipDocumentService.BuildSummaryCsv([slip]).TrimEnd());
    }
}
