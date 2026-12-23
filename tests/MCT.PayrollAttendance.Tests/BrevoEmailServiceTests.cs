using System.Net;
using System.Text.Json;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Email;

namespace MCT.PayrollAttendance.Tests;

public class BrevoEmailServiceTests
{
    private sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : null;
            return _responder(request);
        }
    }

    private static BrevoOptions CreateValidOptions() => new()
    {
        ApiKey = "xkeysib-test-api-key",
        FromEmail = "no-reply@example.com",
        FromName = "MCT Payroll",
        BaseUrl = BrevoOptions.DefaultBaseUrl,
        TimeoutMs = 10000
    };

    [Fact]
    public void BrevoOptions_Defaults_AreValidUrlAndNotConfiguredWithoutKey()
    {
        var options = new BrevoOptions();

        Assert.Equal("https://api.brevo.com/v3/", options.BaseUrl);
        Assert.False(options.IsConfigured);
    }

    [Fact]
    public void BrevoOptions_Validate_FlagsMissingFields()
    {
        var options = new BrevoOptions
        {
            ApiKey = "",
            FromEmail = "not-an-email",
            BaseUrl = "invalid-url",
            TimeoutMs = 0
        };

        IReadOnlyList<string> errors = options.Validate();

        Assert.Equal(4, errors.Count);
    }

    [Fact]
    public async Task SendAsync_FailsValidation_WhenBrevoNotConfigured()
    {
        using var client = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Created)));
        var service = new BrevoEmailService(() => new BrevoOptions(), client);

        ServiceResult<bool> result = await service.SendAsync(
            new EmailMessage("user@example.com", "Subject", "<p>Hello</p>"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, result.ErrorCode);
        Assert.Contains("Brevo is not configured", result.Message);
    }

    [Theory]
    [InlineData("", "Subject", "Body", "Recipient email address is invalid.")]
    [InlineData("invalid-email", "Subject", "Body", "Recipient email address is invalid.")]
    [InlineData("user@example.com", "", "Body", "Email subject is required.")]
    [InlineData("user@example.com", "Subject", "", "Email body is required.")]
    public async Task SendAsync_FailsValidation_ForInvalidMessage(
        string toEmail,
        string subject,
        string body,
        string expectedMessage)
    {
        using var client = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Created)));
        var service = new BrevoEmailService(CreateValidOptions, client);

        ServiceResult<bool> result = await service.SendAsync(new EmailMessage(toEmail, subject, body));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, result.ErrorCode);
        Assert.Equal(expectedMessage, result.Message);
    }

    [Fact]
    public async Task SendAsync_PostsExpectedPayloadAndApiKey_WhenConfigured()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent("{\"messageId\":\"<123@brevo>\"}")
        });
        using var client = new HttpClient(handler);
        var service = new BrevoEmailService(CreateValidOptions, client);

        ServiceResult<bool> result = await service.SendAsync(
            new EmailMessage("recipient@example.com", "OTP Code", "<b>123456</b>", IsHtml: true, ToName: "Alex"));

        Assert.True(result.IsSuccess);
        Assert.True(result.Data);
        Assert.Equal("https://api.brevo.com/v3/smtp/email", handler.LastRequest?.RequestUri?.ToString());
        Assert.Equal("xkeysib-test-api-key", handler.LastRequest?.Headers.GetValues("api-key").Single());

        using JsonDocument doc = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("no-reply@example.com", doc.RootElement.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("recipient@example.com", doc.RootElement.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Equal("Alex", doc.RootElement.GetProperty("to")[0].GetProperty("name").GetString());
        Assert.Equal("OTP Code", doc.RootElement.GetProperty("subject").GetString());
        Assert.Equal("<b>123456</b>", doc.RootElement.GetProperty("htmlContent").GetString());
    }

    [Fact]
    public async Task SendAsync_ReturnsConflict_WhenBrevoReturnsErrorStatus()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("{\"message\":\"Key not found\"}")
        });
        using var client = new HttpClient(handler);
        var service = new BrevoEmailService(CreateValidOptions, client);

        ServiceResult<bool> result = await service.SendAsync(
            new EmailMessage("recipient@example.com", "OTP Code", "123456", IsHtml: false));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, result.ErrorCode);
        Assert.Contains("401", result.Message);
        Assert.Contains("Key not found", result.Message);
    }
}
