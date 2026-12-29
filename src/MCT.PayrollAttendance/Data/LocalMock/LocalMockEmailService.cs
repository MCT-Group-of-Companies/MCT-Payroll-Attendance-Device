using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Email;

namespace MCT.PayrollAttendance.Data.LocalMock;

/// <summary>
/// No-op email service used in local mock mode so no emails leave the developer machine.
/// </summary>
public sealed class LocalMockEmailService : IEmailService
{
    public bool IsConfigured => true;

    public Task<ServiceResult<bool>> SendAsync(EmailMessage message, CancellationToken ct = default) =>
        Task.FromResult(ServiceResult<bool>.Ok(true));
}
