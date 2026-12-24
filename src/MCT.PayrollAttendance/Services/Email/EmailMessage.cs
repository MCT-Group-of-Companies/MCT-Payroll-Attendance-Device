namespace MCT.PayrollAttendance.Services.Email;

/// <summary>
/// Outbound email payload.
/// </summary>
public sealed record EmailMessage(
    string ToEmail,
    string Subject,
    string Body,
    bool IsHtml = true,
    string? ToName = null);
