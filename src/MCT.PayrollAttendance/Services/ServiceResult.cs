using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Services;

public enum ServiceErrorCode
{
    None = 0,
    SessionInvalidated = 401,
    CompanyRevoked = 4090,
    Forbidden = 403,
    NotFound = 404,
    Conflict = 409,

    /// <summary>A payroll was approved after the screen showed when a change would start. Show the new date and ask again.</summary>
    StartDateChanged = 4091,

    DuplicateFileDetected = 4092,
    ApprovedCutoffConfirmationRequired = 4093,
    DistributedCutoffLocked = 4094,

    ValidationError = 422,
    UnresolvedRowsExist = 4221,

    StorageAuthExpired = 4011,
    StorageUploadFailed = 5021,
    StorageDownloadFailed = 5022
}

public sealed record ServiceResult<T>(
    bool IsSuccess,
    T? Data,
    ServiceErrorCode ErrorCode,
    string Message,
    AuthorizationResult? Authorization = null)
{
    public static ServiceResult<T> Ok(T data, AuthorizationResult? authorization = null) =>
        new(true, data, ServiceErrorCode.None, string.Empty, authorization);

    public static ServiceResult<T> Fail(ServiceErrorCode code, string message, AuthorizationResult? authorization = null) =>
        new(false, default, code, message, authorization);

    public static ServiceResult<T> FromAuthorizationFailure(AuthorizationResult auth)
    {
        ServiceErrorCode code = auth.Outcome switch
        {
            AuthorizationOutcome.SessionInvalidated => ServiceErrorCode.SessionInvalidated,
            AuthorizationOutcome.CompanyRevoked => ServiceErrorCode.CompanyRevoked,
            _ => ServiceErrorCode.Forbidden
        };
        return new(false, default, code, auth.Message, auth);
    }
}

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
}
