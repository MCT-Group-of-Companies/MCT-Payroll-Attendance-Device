using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json.Serialization;
using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Services.Email;

/// <summary>
/// Sends transactional emails through Brevo's HTTP API (<c>POST /v3/smtp/email</c>).
/// </summary>
public sealed class BrevoEmailService : IEmailService
{
    private readonly Func<BrevoOptions> _optionsProvider;
    private readonly HttpClient? _httpClient;

    public BrevoEmailService(Func<BrevoOptions>? optionsProvider = null, HttpClient? httpClient = null)
    {
        _optionsProvider = optionsProvider ?? (() => BrevoOptions.FromEnvironment());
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

        BrevoOptions options = _optionsProvider();
        IReadOnlyList<string> configErrors = options.Validate();
        if (configErrors.Count > 0)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.ValidationError,
                $"Brevo is not configured: {string.Join(" ", configErrors)}");
        }

        var payload = new BrevoSendEmailRequest(
            Sender: new BrevoEmailAddress(
                options.FromEmail.Trim(),
                string.IsNullOrWhiteSpace(options.FromName) ? null : options.FromName.Trim()),
            To:
            [
                new BrevoEmailAddress(
                    toAddress.Address,
                    string.IsNullOrWhiteSpace(message.ToName) ? null : message.ToName.Trim())
            ],
            Subject: message.Subject.Trim(),
            HtmlContent: message.IsHtml ? message.Body : null,
            TextContent: message.IsHtml ? null : message.Body);

        string endpoint = BuildEndpoint(options.BaseUrl);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("api-key", options.ApiKey.Trim());
        request.Headers.Add("accept", "application/json");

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
                $"Unable to reach Brevo API: {ex.Message}");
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
            $"Brevo API returned {(int)response.StatusCode}: {detail}");
    }

    private static string BuildEndpoint(string baseUrl)
    {
        string normalized = baseUrl.TrimEnd('/') + "/";
        return new Uri(new Uri(normalized, UriKind.Absolute), "smtp/email").ToString();
    }

    private sealed record BrevoSendEmailRequest(
        [property: JsonPropertyName("sender")] BrevoEmailAddress Sender,
        [property: JsonPropertyName("to")] IReadOnlyList<BrevoEmailAddress> To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("htmlContent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HtmlContent,
        [property: JsonPropertyName("textContent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TextContent);

    private sealed record BrevoEmailAddress(
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name);
}
