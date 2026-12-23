using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Email;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Operations;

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
    public static IAttendanceImportService Attendance { get; private set; } = new AttendanceImportService(Authorization);
    public static IOperationalAuditService Operations { get; private set; } = new OperationalAuditService(Authorization);

    public static event Action<string>? SessionInvalidated;
    public static event Action<ActorContext, string>? CompanyRevoked;

    public static void InitializeDefaults()
    {
        var auditRepo = new AuditLogRepository();
        var companyRepo = new CompanyRepository();
        var employeeRepo = new EmployeeRepository();
        Authorization = new AuthorizationService(auditLogRepository: auditRepo);
        Email = new SupabaseEmailService();
        Companies = new CompanyService(Authorization, companyRepository: companyRepo);
        Users = new UserAccountService(Authorization, emailService: Email);
        Employees = new EmployeeService(
            Authorization,
            auditLogRepository: auditRepo,
            supabaseAuthClient: new SupabaseAuthClient(),
            accessTokenProvider: () => AppSession.SupabaseAccessToken,
            employeeRepository: employeeRepo);
        AuditLogs = new AuditLogQueryService(Authorization);
        Attendance = new AttendanceImportService(Authorization);
        Operations = new OperationalAuditService(Authorization, auditRepo);
    }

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
