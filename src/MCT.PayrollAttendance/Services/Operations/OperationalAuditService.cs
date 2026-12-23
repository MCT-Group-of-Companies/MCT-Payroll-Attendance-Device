using System.Text.Json;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services.Operations;

public interface IOperationalAuditService
{
    Task<ServiceResult<ActorContext>> AuthorizeScreenAsync(
        string? sessionToken,
        Permission permission,
        long? activeCompanyId,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> RecordPayrollGeneratedAsync(
        string? sessionToken,
        long companyId,
        string periodLabel,
        int employeeCount,
        decimal totalNetPay,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> RecordPayslipDownloadedAsync(
        string? sessionToken,
        long companyId,
        string employeeCode,
        string payslipId,
        string format,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> RecordAttendanceUpdatedAsync(
        string? sessionToken,
        long companyId,
        string employeeCode,
        string employeeName,
        DateTime date,
        object? oldValues,
        object newValues,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> RecordDeductionAddedAsync(
        string? sessionToken,
        long companyId,
        string deductionId,
        string employeeCode,
        string employeeName,
        string category,
        string description,
        decimal amountPerPeriod,
        decimal totalBalance,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> RecordPayrollConfigChangedAsync(
        string? sessionToken,
        long? companyId,
        string action,
        string tableName,
        object? oldValues,
        object? newValues,
        CancellationToken ct = default);
}

/// <summary>
/// Enforces live Supervisor authorization and records mandatory audit_logs entries
/// for Dashboard, Deductions, Payroll generation, and Payslip downloads.
/// </summary>
public sealed class OperationalAuditService : IOperationalAuditService
{
    private readonly IAuthorizationService _authorizationService;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly TimeProvider _timeProvider;

    public OperationalAuditService(
        IAuthorizationService authorizationService,
        IAuditLogRepository? auditLogRepository = null,
        TimeProvider? timeProvider = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _auditLogRepository = auditLogRepository ?? new AuditLogRepository();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ServiceResult<ActorContext>> AuthorizeScreenAsync(
        string? sessionToken,
        Permission permission,
        long? activeCompanyId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            permission,
            targetCompanyId: activeCompanyId,
            isActiveCompanyContext: true,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<ActorContext>.FromAuthorizationFailure(auth);
        }

        return ServiceResult<ActorContext>.Ok(auth.Actor, auth);
    }

    public async Task<ServiceResult<bool>> RecordPayrollGeneratedAsync(
        string? sessionToken,
        long companyId,
        string periodLabel,
        int employeeCount,
        decimal totalNetPay,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManagePayroll,
            targetCompanyId: companyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        await _auditLogRepository.WriteAsync(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = "PAYROLL",
            Action = "GENERATE_PAYROLL",
            TableName = "payrolls",
            RecordId = null,
            OldValues = null,
            NewValues = JsonSerializer.Serialize(new
            {
                period = periodLabel,
                employee_count = employeeCount,
                total_net_pay = totalNetPay
            }),
            CreatedAt = _timeProvider.GetUtcNow()
        }, ct);

        return ServiceResult<bool>.Ok(true, auth);
    }

    public async Task<ServiceResult<bool>> RecordPayslipDownloadedAsync(
        string? sessionToken,
        long companyId,
        string employeeCode,
        string payslipId,
        string format,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManagePayslips,
            targetCompanyId: companyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        await _auditLogRepository.WriteAsync(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = "PAYSLIP",
            Action = "DOWNLOAD_PAYSLIP",
            TableName = "payroll_details",
            RecordId = null,
            OldValues = null,
            NewValues = JsonSerializer.Serialize(new
            {
                employee_code = employeeCode,
                payslip_id = payslipId,
                format
            }),
            CreatedAt = _timeProvider.GetUtcNow()
        }, ct);

        return ServiceResult<bool>.Ok(true, auth);
    }

    public async Task<ServiceResult<bool>> RecordAttendanceUpdatedAsync(
        string? sessionToken,
        long companyId,
        string employeeCode,
        string employeeName,
        DateTime date,
        object? oldValues,
        object newValues,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        await _auditLogRepository.WriteAsync(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = "ATTENDANCE",
            Action = "UPDATE",
            TableName = "attendance_logs",
            RecordId = null,
            OldValues = oldValues is null ? null : JsonSerializer.Serialize(oldValues),
            NewValues = JsonSerializer.Serialize(new
            {
                employee_code = employeeCode,
                employee_name = employeeName,
                date = date.ToString("yyyy-MM-dd"),
                changes = newValues
            }),
            CreatedAt = _timeProvider.GetUtcNow()
        }, ct);

        return ServiceResult<bool>.Ok(true, auth);
    }

    public async Task<ServiceResult<bool>> RecordDeductionAddedAsync(
        string? sessionToken,
        long companyId,
        string deductionId,
        string employeeCode,
        string employeeName,
        string category,
        string description,
        decimal amountPerPeriod,
        decimal totalBalance,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageDeductions,
            targetCompanyId: companyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        await _auditLogRepository.WriteAsync(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = "DEDUCTION",
            Action = "CREATE",
            TableName = "employee_deductions",
            RecordId = null,
            OldValues = null,
            NewValues = JsonSerializer.Serialize(new
            {
                deduction_id = deductionId,
                employee_code = employeeCode,
                employee_name = employeeName,
                category,
                description,
                amount_per_period = amountPerPeriod,
                total_balance = totalBalance
            }),
            CreatedAt = _timeProvider.GetUtcNow()
        }, ct);

        return ServiceResult<bool>.Ok(true, auth);
    }

    public async Task<ServiceResult<bool>> RecordPayrollConfigChangedAsync(
        string? sessionToken,
        long? companyId,
        string action,
        string tableName,
        object? oldValues,
        object? newValues,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManagePayroll,
            targetCompanyId: companyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        await _auditLogRepository.WriteAsync(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = "PAYROLL_CONFIG",
            Action = action,
            TableName = tableName,
            RecordId = null,
            OldValues = oldValues is null ? null : JsonSerializer.Serialize(oldValues),
            NewValues = newValues is null ? null : JsonSerializer.Serialize(newValues),
            CreatedAt = _timeProvider.GetUtcNow()
        }, ct);

        return ServiceResult<bool>.Ok(true, auth);
    }
}
