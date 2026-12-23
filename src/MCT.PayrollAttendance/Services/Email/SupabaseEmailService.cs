using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json.Serialization;
using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Services.Email;

/// <summary>
/// Sends transactional emails via a Supabase Edge Function so the Brevo API key stays on the server.
/// </summary>
public sealed class SupabaseEmailService : IEmailService
{
    private readonly Func<EmailRelayOptions> _optionsProvider;
    private readonly HttpClient? _httpClient;

    public SupabaseEmailService(Func<EmailRelayOptions>? optionsProvider = null, HttpClient? httpClient = null)
    {
        _optionsProvider = optionsProvider ?? (() => EmailRelayOptions.FromEnvironment());
        _httpClient = httpClient;
    }

    public bool IsConfigured => _optionsProvider().IsConfigured;

    public async Task<ServiceResult<bool>> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(message.ToEmail) || !MailAddress.TryCreate(message.ToEmail.Trim(), out MailAddress? toAddress))
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "Recipient email address is invalid.");
        }

        if (string.IsNullOrWhiteSpace(message.Subject))
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "Email subject is required.");
        }

        if (string.IsNullOrWhiteSpace(message.Body))
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "Email body is required.");
        }

        EmailRelayOptions options = _optionsProvider();
        IReadOnlyList<string> configErrors = options.Validate();
        if (configErrors.Count > 0)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.ValidationError,
                $"Email relay is not configured: {string.Join(" ", configErrors)}");
        }

        var payload = new EdgeEmailRequest(
            ToEmail: toAddress.Address,
            ToName: string.IsNullOrWhiteSpace(message.ToName) ? null : message.ToName.Trim(),
            Subject: message.Subject.Trim(),
            HtmlContent: message.IsHtml ? message.Body : null,
            TextContent: message.IsHtml ? null : message.Body);

        using var request = new HttpRequestMessage(HttpMethod.Post, options.FunctionUrl.Trim())
        {
            Content = JsonContent.Create(payload)
        };

        string apiKey = options.AnonKey.Trim();
        request.Headers.Add("apikey", apiKey);
        // Only legacy JWT anon keys (eyJ...) belong in Authorization: Bearer; sb_publishable_* keys use apikey only.
        if (!apiKey.StartsWith("sb_publishable_", StringComparison.OrdinalIgnoreCase))
        {
            request.Headers.Add("Authorization", $"Bearer {apiKey}");
        }
        if (!string.IsNullOrWhiteSpace(options.RelaySecret))
        {
            request.Headers.Add("x-relay-secret", options.RelaySecret.Trim());
        }

        try
        {
            if (_httpClient is not null)
            {
                return await SendWithClientAsync(_httpClient, request, ct);
            }

            using var ownedClient = new HttpClient
            {
                Timeout = TimeSpan.FromMilliseconds(options.TimeoutMs)
            };
            return await SendWithClientAsync(ownedClient, request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.Conflict,
                $"Unable to reach email relay: {ex.Message}");
        }
    }

    private static async Task<ServiceResult<bool>> SendWithClientAsync(
        HttpClient client,
        HttpRequestMessage request,
        CancellationToken ct)
    {
        using HttpResponseMessage response = await client.SendAsync(request, ct);
        if (response.IsSuccessStatusCode)
        {
            return ServiceResult<bool>.Ok(true);
        }

        string responseBody = await response.Content.ReadAsStringAsync(ct);
        string detail = string.IsNullOrWhiteSpace(responseBody)
            ? response.ReasonPhrase ?? "Unknown error"
            : responseBody.Trim();

        return ServiceResult<bool>.Fail(
            ServiceErrorCode.Conflict,
            $"Email relay returned {(int)response.StatusCode}: {detail}");
    }

    private sealed record EdgeEmailRequest(
        [property: JsonPropertyName("toEmail")] string ToEmail,
        [property: JsonPropertyName("toName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ToName,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("htmlContent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HtmlContent,
        [property: JsonPropertyName("textContent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TextContent);
}
