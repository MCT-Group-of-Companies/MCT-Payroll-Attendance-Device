using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Email;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Operations;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Process-wide service registry for WinForms pages and dialogs, backed by PostgreSQL services.
/// </summary>
public static class AppServices
{
    public static IAuthorizationService Authorization { get; private set; } = new AuthorizationService();
    public static IEmailService Email { get; private set; } = new SupabaseEmailService();
    public static ICompanyService Companies { get; private set; } = new CompanyService(Authorization);
    public static IUserAccountService Users { get; private set; } = new UserAccountService(Authorization, emailService: Email);
    public static IEmployeeService Employees { get; private set; } = new EmployeeService(
        Authorization,
        supabaseAuthClient: new SupabaseAuthClient(),
        accessTokenProvider: () => AppSession.SupabaseAccessToken);
    public static IAuditLogQueryService AuditLogs { get; private set; } = new AuditLogQueryService(Authorization);
    public static ISupabaseStorageClient Storage { get; private set; } = new SupabaseStorageClient();
    public static IAttendanceImportService Attendance { get; private set; } = new AttendanceImportService(Authorization, storageClient: Storage);
    public static IOperationalAuditService Operations { get; private set; } = new OperationalAuditService(Authorization);

    public static IPayrollConfigurationService Configuration { get; private set; } = new PayrollConfigurationService(Authorization);
    public static IPayrollComputationService PayrollComputation { get; private set; } = new PayrollComputationService(Configuration, Employees, Attendance);
    public static IPayrollRunService PayrollRuns { get; private set; } = new PayrollRunService(Authorization, PayrollComputation);
    public static IPayslipService Payslips { get; private set; } = new PayslipService(Authorization);
    public static ILoanService Loans { get; private set; } = new LoanService(Authorization);
    public static IEmployeeDeductionSettingsService DeductionSettings { get; private set; } = new EmployeeDeductionSettingsService(Authorization);
    public static IShiftService Shifts { get; private set; } = new ShiftService(Authorization);

    public static event Action<string>? SessionInvalidated;
    public static event Action<ActorContext, string>? CompanyRevoked;

    /// <summary>The factory, clock, and external clients are overridden by tests and local mock mode.</summary>
    public static void InitializeDefaults(
        Func<PayrollDbContext>? contextFactory = null,
        TimeProvider? timeProvider = null,
        ISupabaseAuthClient? supabaseAuthClient = null,
        IEmailService? emailService = null,
        ISupabaseStorageClient? storageClient = null)
    {
        var auditRepo = new AuditLogRepository(contextFactory);
        var companyRepo = new CompanyRepository(contextFactory);
        var employeeRepo = new EmployeeRepository(contextFactory);
        ISupabaseAuthClient authClient = supabaseAuthClient ?? new SupabaseAuthClient();
        Authorization = new AuthorizationService(contextFactory, auditRepo, timeProvider);
        Email = emailService ?? new SupabaseEmailService();
        Companies = new CompanyService(Authorization, contextFactory, timeProvider, companyRepo);
        Users = new UserAccountService(Authorization, contextFactory, timeProvider, supabaseAuthClient: authClient, emailService: Email);
        Employees = new EmployeeService(
            Authorization,
            contextFactory,
            auditRepo,
            timeProvider,
            supabaseAuthClient: authClient,
            accessTokenProvider: () => AppSession.SupabaseAccessToken,
            employeeRepository: employeeRepo);
        AuditLogs = new AuditLogQueryService(Authorization, contextFactory);
        Storage = storageClient ?? new SupabaseStorageClient();
        Attendance = new AttendanceImportService(Authorization, contextFactory, timeProvider, Storage);
        Operations = new OperationalAuditService(Authorization, auditRepo, timeProvider);
        Configuration = new PayrollConfigurationService(Authorization, contextFactory, timeProvider);
        PayrollComputation = new PayrollComputationService(Configuration, Employees, Attendance);
        PayrollRuns = new PayrollRunService(Authorization, PayrollComputation, contextFactory, timeProvider);
        Payslips = new PayslipService(Authorization, contextFactory, timeProvider);
        Loans = new LoanService(Authorization, contextFactory, timeProvider);
        DeductionSettings = new EmployeeDeductionSettingsService(Authorization, contextFactory, timeProvider);
        Shifts = new ShiftService(Authorization, contextFactory, timeProvider);
    }

    /// <summary>Runs a service call for the supervisor's active company. An unreachable database becomes a normal failure.</summary>
    public static async Task<ServiceResult<T>> ForActiveCompanyAsync<T>(Func<string?, long, Task<ServiceResult<T>>> call)
    {
        if (!AppSession.IsSupervisor || AppSession.ActiveCompanyId is not { } companyId)
        {
            return ServiceResult<T>.Fail(ServiceErrorCode.Forbidden, "Sign in as a Supervisor and choose a company.");
        }

        try
        {
            return await call(AppSession.SessionToken, companyId);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            // Pages opened while the database was away must load again on the next visit.
            DataChanges.MarkLoadFailed();
            return ServiceResult<T>.Fail(ServiceErrorCode.Conflict, "The database could not be reached or refused the change. Nothing was saved. Try again.");
        }
    }

    /// <summary>Same, but does all the work away from the UI thread. For loading a screen's data.</summary>
    public static Task<ServiceResult<T>> LoadForActiveCompanyAsync<T>(Func<string?, long, Task<ServiceResult<T>>> call) =>
        Task.Run(() => ForActiveCompanyAsync(call));

    /// <summary>The shifts an employee of this company can be given. Works for Admins too, who have no active company.</summary>
    public static Task<ServiceResult<IReadOnlyList<ShiftOption>>> LoadShiftOptionsAsync(long companyId) => Task.Run(async () =>
    {
        try
        {
            return await Shifts.ListOptionsAsync(AppSession.SessionToken, companyId);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            return ServiceResult<IReadOnlyList<ShiftOption>>.Fail(ServiceErrorCode.Conflict, "The shifts could not be loaded.");
        }
    });

    public static bool HandleAuthorizationFailure<T>(ServiceResult<T> result, Form? owner = null)
    {
        if (result.IsSuccess)
        {
            return false;
        }

        if (result.ErrorCode == ServiceErrorCode.SessionInvalidated
            || result.Authorization?.Outcome == AuthorizationOutcome.SessionInvalidated)
        {
            string msg = string.IsNullOrWhiteSpace(result.Message)
                ? "Your session is no longer active. Please sign in again."
                : result.Message;
            SessionInvalidated?.Invoke(msg);
            return true;
        }

        if ((result.ErrorCode == ServiceErrorCode.CompanyRevoked
             || result.Authorization?.Outcome == AuthorizationOutcome.CompanyRevoked)
            && result.Authorization?.Actor is not null)
        {
            string msg = string.IsNullOrWhiteSpace(result.Message)
                ? "Your active company access was updated. Switched to your next available company."
                : result.Message;
            CompanyRevoked?.Invoke(result.Authorization.Actor, msg);
            return true;
        }

        if (owner is not null && !owner.IsDisposed && !string.IsNullOrWhiteSpace(result.Message))
        {
            MessageBox.Show(
                owner,
                result.Message,
                result.ErrorCode == ServiceErrorCode.Forbidden ? "Access Denied" : "Notice",
                MessageBoxButtons.OK,
                result.ErrorCode == ServiceErrorCode.Forbidden ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        return true;
    }
}
