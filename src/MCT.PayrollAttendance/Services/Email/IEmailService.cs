namespace MCT.PayrollAttendance.Services.Email;

/// <summary>
/// Sends transactional emails (e.g., password reset OTPs).
/// </summary>
public interface IEmailService
{
    bool IsConfigured { get; }

    Task<ServiceResult<bool>> SendAsync(EmailMessage message, CancellationToken ct = default);
}
