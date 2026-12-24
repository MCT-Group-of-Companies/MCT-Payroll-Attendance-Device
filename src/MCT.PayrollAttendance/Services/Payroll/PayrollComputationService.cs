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
        var rules = await configuration.GetPayrollRulesAsync(sessionToken, companyId, periodCount, periodStart, ct);
        if (!rules.IsSuccess || rules.Data is null)
        {
            return ServiceResult<PayrollRun>.Fail(rules.ErrorCode, rules.Message, rules.Authorization);
        }

        var people = await employees.ListAsync(sessionToken, companyIdFilter: companyId, isActiveCompanyContext: true, ct: ct);
        if (!people.IsSuccess || people.Data is null)
        {
            return ServiceResult<PayrollRun>.Fail(people.ErrorCode, people.Message, people.Authorization);
        }

        var records = await attendance.ListByCompanyAsync(sessionToken, companyId, isActiveCompanyContext: true, ct: ct);
        if (!records.IsSuccess || records.Data is null)
        {
            return ServiceResult<PayrollRun>.Fail(records.ErrorCode, records.Message, records.Authorization);
        }

        List<EmployeeRecord> active = people.Data
            .Where(e => e.Status.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase)
                && e.Role.Equals(Data.Repositories.AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
            .Select(CompanyScopeLoader.ToEmployeeRecord)
            .ToList();
        return ServiceResult<PayrollRun>.Ok(new PayrollRun(rules.Data, active, records.Data), rules.Authorization);
    }
}
