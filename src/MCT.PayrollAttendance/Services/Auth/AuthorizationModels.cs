using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Services.Auth;

public enum Permission
{
    ManageCompanies,
    ManageUsers,
    ViewAuditLogs,
    ManageEmployees,
    ReassignEmployees,
    ViewDashboard,
    ManageAttendance,
    ManageDeductions,
    ManagePayroll,
    ManagePayslips,
    ManageConfiguration
}

public enum AuthorizationOutcome
{
    Allowed,
    Denied,
    CompanyRevoked,
    SessionInvalidated
}

public sealed record ActorContext(
    long EmployeeId,
    string FullName,
    string Email,
    string Role,
    string Status,
    long? HomeCompanyId,
    IReadOnlyList<AssignedCompanyInfo> AssignedCompanies,
    long? ActiveCompanyId)
{
    public bool IsAdmin => string.Equals(Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);

    public bool IsSupervisor => string.Equals(Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<long> AssignedCompanyIds => AssignedCompanies.Select(c => c.CompanyId).ToList();
}

public sealed record AuthorizationResult(
    AuthorizationOutcome Outcome,
    ActorContext? Actor,
    string Message)
{
    public bool IsAllowed => Outcome == AuthorizationOutcome.Allowed;

    public static AuthorizationResult Allow(ActorContext actor) =>
        new(AuthorizationOutcome.Allowed, actor, string.Empty);

    public static AuthorizationResult Deny(ActorContext? actor, string message) =>
        new(AuthorizationOutcome.Denied, actor, message);

    public static AuthorizationResult RevokeCompany(ActorContext actor, string message) =>
        new(AuthorizationOutcome.CompanyRevoked, actor, message);

    public static AuthorizationResult InvalidateSession(string message) =>
        new(AuthorizationOutcome.SessionInvalidated, null, message);
}

public interface IAuthorizationService
{
    Task<AuthorizationResult> AuthorizeAsync(
        string? sessionToken,
        Permission permission,
        long? targetCompanyId = null,
        long? targetRecordId = null,
        bool isActiveCompanyContext = false,
        CancellationToken ct = default);

    bool CanAccessModule(string? role, string pageKey);

    string GetDefaultModule(string? role);
}
