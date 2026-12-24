using System.Net;
using System.Text.Json;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Email;

namespace MCT.PayrollAttendance.Tests;

public class SupabaseEmailServiceTests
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

    private static EmailRelayOptions CreateValidOptions(string relaySecret = "") => new()
    {
        FunctionUrl = "https://llkwalhjifhicamiagyp.supabase.co/functions/v1/send-email",
        AnonKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.test",
        RelaySecret = relaySecret,
        TimeoutMs = 10000
    };

    [Fact]
    public void EmailRelayOptions_Validate_FlagsMissingFields()
    {
        var options = new EmailRelayOptions
        {
            FunctionUrl = "not-a-url",
            AnonKey = "",
            TimeoutMs = 0
        };

        IReadOnlyList<string> errors = options.Validate();

        Assert.Equal(3, errors.Count);
        Assert.False(options.IsConfigured);
    }

    [Fact]
    public async Task SendAsync_FailsValidation_WhenRelayNotConfigured()
    {
        using var client = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var service = new SupabaseEmailService(() => new EmailRelayOptions(), client);

        ServiceResult<bool> result = await service.SendAsync(
            new EmailMessage("user@example.com", "Subject", "<p>Hello</p>"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, result.ErrorCode);
        Assert.Contains("Email relay is not configured", result.Message);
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
        using var client = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var service = new SupabaseEmailService(() => CreateValidOptions(), client);

        ServiceResult<bool> result = await service.SendAsync(new EmailMessage(toEmail, subject, body));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.ValidationError, result.ErrorCode);
        Assert.Equal(expectedMessage, result.Message);
    }

    [Fact]
    public async Task SendAsync_PostsExpectedPayloadAndHeaders_WhenConfigured()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"ok\":true}")
        });
        using var client = new HttpClient(handler);
        var service = new SupabaseEmailService(() => CreateValidOptions("my-relay-secret"), client);

        ServiceResult<bool> result = await service.SendAsync(
            new EmailMessage("recipient@example.com", "OTP Code", "<b>123456</b>", IsHtml: true, ToName: "Alex"));

        Assert.True(result.IsSuccess);
        Assert.True(result.Data);
        Assert.Equal(
            "https://llkwalhjifhicamiagyp.supabase.co/functions/v1/send-email",
            handler.LastRequest?.RequestUri?.ToString());
        Assert.Equal(
            "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.test",
            handler.LastRequest?.Headers.GetValues("apikey").Single());
        Assert.Equal(
            "Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.test",
            handler.LastRequest?.Headers.GetValues("Authorization").Single());
        Assert.Equal(
            "my-relay-secret",
            handler.LastRequest?.Headers.GetValues("x-relay-secret").Single());

        using JsonDocument doc = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("recipient@example.com", doc.RootElement.GetProperty("toEmail").GetString());
        Assert.Equal("Alex", doc.RootElement.GetProperty("toName").GetString());
        Assert.Equal("OTP Code", doc.RootElement.GetProperty("subject").GetString());
        Assert.Equal("<b>123456</b>", doc.RootElement.GetProperty("htmlContent").GetString());
    }

    [Fact]
    public async Task SendAsync_OmitsAuthorizationHeader_WhenUsingPublishableKey()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = new HttpClient(handler);
        var service = new SupabaseEmailService(() => new EmailRelayOptions
        {
            FunctionUrl = "https://llkwalhjifhicamiagyp.supabase.co/functions/v1/send-email",
            AnonKey = "sb_publishable_test_key"
        }, client);

        ServiceResult<bool> result = await service.SendAsync(
            new EmailMessage("recipient@example.com", "OTP Code", "123456", IsHtml: false));

        Assert.True(result.IsSuccess);
        Assert.Equal("sb_publishable_test_key", handler.LastRequest?.Headers.GetValues("apikey").Single());
        Assert.False(handler.LastRequest?.Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task SendAsync_ReturnsConflict_WhenRelayReturnsErrorStatus()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway)
        {
            Content = new StringContent("{\"error\":\"Brevo API request failed.\"}")
        });
        using var client = new HttpClient(handler);
        var service = new SupabaseEmailService(() => CreateValidOptions(), client);

        ServiceResult<bool> result = await service.SendAsync(
            new EmailMessage("recipient@example.com", "OTP Code", "123456", IsHtml: false));

        Assert.False(result.IsSuccess);
        Assert.Equal(ServiceErrorCode.Conflict, result.ErrorCode);
        Assert.Contains("502", result.Message);
        Assert.Contains("Brevo API request failed.", result.Message);
    }
}
