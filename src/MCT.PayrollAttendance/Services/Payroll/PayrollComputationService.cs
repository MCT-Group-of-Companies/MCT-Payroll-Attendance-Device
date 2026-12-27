using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Operations;

namespace MCT.PayrollAttendance.Services.Payroll;

/// <summary>One company's active employees, attendance, and rules for its recent cutoffs (newest first).</summary>
public sealed record PayrollRun(
    IReadOnlyList<PayrollRules> Periods,
    IReadOnlyList<EmployeeRecord> Employees,
    IReadOnlyList<AttendanceRecord> Attendance)
{
    public PayrollResult Compute(EmployeeRecord employee, PayrollRules rules, PayrollAdjustments? adjustments = null) =>
        PayrollCalculator.Compute(employee, Attendance, rules, adjustments);
}

public interface IPayrollComputationService
{
    Task<ServiceResult<PayrollRun>> LoadRunAsync(
        string? sessionToken,
        long companyId,
        int periodCount = 1,
        DateOnly? periodStart = null,
        CancellationToken ct = default);
}

/// <summary>Loads what a payroll, deduction, or payslip screen needs. Any failure is returned, never hidden as zero pay.</summary>
public sealed class PayrollComputationService(
    IPayrollConfigurationService configuration,
    IEmployeeService employees,
    IAttendanceImportService attendance) : IPayrollComputationService
{
    public async Task<ServiceResult<PayrollRun>> LoadRunAsync(
        string? sessionToken,
        long companyId,
        int periodCount = 1,
        DateOnly? periodStart = null,
        CancellationToken ct = default)
    {
        // The three loads do not depend on each other, so they run together to save waiting on a distant database.
        // Pay only reads attendance inside its cutoff, and no cutoff is longer than a month.
        var rulesTask = configuration.GetPayrollRulesAsync(sessionToken, companyId, periodCount, periodStart, ct);
        var peopleTask = employees.ListAsync(sessionToken, companyIdFilter: companyId, isActiveCompanyContext: true, ct: ct);
        var recordsTask = attendance.ListByCompanyAsync(
            sessionToken,
            companyId,
            isActiveCompanyContext: true,
            from: periodCount == 1 ? periodStart : null,
            to: periodCount == 1 ? periodStart?.AddDays(31) : null,
            ct: ct);
        await Task.WhenAll(rulesTask, peopleTask, recordsTask);

        var rules = await rulesTask;
        if (!rules.IsSuccess || rules.Data is null)
        {
            return ServiceResult<PayrollRun>.Fail(rules.ErrorCode, rules.Message, rules.Authorization);
        }

        var people = await peopleTask;
        if (!people.IsSuccess || people.Data is null)
        {
            return ServiceResult<PayrollRun>.Fail(people.ErrorCode, people.Message, people.Authorization);
        }

        var records = await recordsTask;
        if (!records.IsSuccess || records.Data is null)
        {
            return ServiceResult<PayrollRun>.Fail(records.ErrorCode, records.Message, records.Authorization);
        }

        return ServiceResult<PayrollRun>.Ok(new PayrollRun(rules.Data, Paid(people.Data), records.Data), rules.Authorization);
    }

    /// <summary>
    /// The same data for one cutoff, read through the caller's context and transaction. The caller has already checked permission.
    /// </summary>
    internal static async Task<ServiceResult<PayrollRun>> LoadRunAsync(
        PayrollDbContext db,
        long companyId,
        DateOnly periodStart,
        DateOnly today,
        CancellationToken ct)
    {
        var rules = await PayrollConfigurationService.LoadPayrollRulesAsync(db, companyId, today, 1, periodStart, ct);
        if (!rules.IsSuccess || rules.Data is null)
        {
            return ServiceResult<PayrollRun>.Fail(rules.ErrorCode, rules.Message);
        }

        IReadOnlyList<EmployeeDto> people = await EmployeeService.LoadCompanyEmployeesAsync(db, companyId, ct);
        IReadOnlyList<AttendanceRecord> records = await AttendanceImportService.LoadRecordsAsync(
            db, companyId, rules.Data[0].Period.Start, rules.Data[0].Period.End, null, ct);
        return ServiceResult<PayrollRun>.Ok(new PayrollRun(rules.Data, Paid(people), records));
    }

    /// <summary>Payroll pays active employees only, never login accounts.</summary>
    private static List<EmployeeRecord> Paid(IEnumerable<EmployeeDto> people) => people
        .Where(e => e.Status.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase)
            && e.Role.Equals(Data.Repositories.AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
        .Select(CompanyScopeLoader.ToEmployeeRecord)
        .ToList();
}
