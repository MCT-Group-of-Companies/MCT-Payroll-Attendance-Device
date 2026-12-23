using System.Globalization;
using System.Net;

namespace MCT.PayrollAttendance.Services.Email;

/// <summary>
/// Builds HTML welcome and temporary credential emails for onboarding and credential resends.
/// </summary>
public static class WelcomeCredentialEmailBuilder
{
    public static EmailMessage Build(
        string toEmail,
        string fullName,
        string role,
        string temporaryPassword,
        DateTimeOffset expiresAtUtc,
        bool isResend = false)
    {
        string safeName = WebUtility.HtmlEncode(fullName);
        string safeEmail = WebUtility.HtmlEncode(toEmail);
        string safeRole = WebUtility.HtmlEncode(role);
        string safePassword = WebUtility.HtmlEncode(temporaryPassword);
        string formattedExpiry = expiresAtUtc
            .ToUniversalTime()
            .ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

        string subject = isResend
            ? "MCT Payroll — Your New Temporary Sign-In Credentials"
            : "Welcome to MCT Payroll — Your Temporary Sign-In Credentials";

        string heading = isResend
            ? "Your Temporary Credentials Have Been Reset"
            : "Your MCT Payroll Account Is Ready";

        string intro = isResend
            ? "An administrator has issued fresh temporary sign-in credentials for your MCT Payroll account."
            : "An administrator has created your MCT Payroll account. Use the temporary credentials below to sign in.";

        string body = $@"<!DOCTYPE html>
<html lang=""en"">
<head><meta charset=""utf-8""></head>
<body style=""font-family: 'Segoe UI', Arial, sans-serif; color: #1f2937; background-color: #f8fafc; margin: 0; padding: 24px;"">
  <div style=""max-width: 560px; margin: 0 auto; background: #ffffff; border: 1px solid #e2e8f0; border-radius: 10px; padding: 28px;"">
    <h2 style=""margin: 0 0 12px 0; color: #0f172a; font-size: 20px;"">{heading}</h2>
    <p style=""margin: 0 0 16px 0; line-height: 1.5;"">Hello {safeName},</p>
    <p style=""margin: 0 0 18px 0; line-height: 1.5;"">{intro}</p>
    <div style=""background: #f1f5f9; border: 1px solid #cbd5e1; border-radius: 8px; padding: 16px; margin-bottom: 18px;"">
      <p style=""margin: 0 0 8px 0;""><strong>Role:</strong> {safeRole}</p>
      <p style=""margin: 0 0 8px 0;""><strong>Email:</strong> {safeEmail}</p>
      <p style=""margin: 0 0 8px 0;""><strong>Temporary Password:</strong> <code style=""font-family: Consolas, monospace; background: #e2e8f0; padding: 2px 6px; border-radius: 4px;"">{safePassword}</code></p>
      <p style=""margin: 0;""><strong>Expires:</strong> {formattedExpiry} (72 hours)</p>
    </div>
    <p style=""margin: 0 0 10px 0; line-height: 1.5;""><strong>Important:</strong> You will be required to choose a new password on your first sign in. This temporary password expires in 72 hours.</p>
    <p style=""margin: 0; color: #64748b; font-size: 13px;"">If you did not expect this email, please contact your System Administrator.</p>
  </div>
</body>
</html>";

        return new EmailMessage(
            ToEmail: toEmail,
            Subject: subject,
            Body: body,
            IsHtml: true,
            ToName: fullName);
    }
}
