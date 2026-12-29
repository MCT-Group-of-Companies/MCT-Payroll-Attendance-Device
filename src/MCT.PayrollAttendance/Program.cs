using System.Diagnostics;
using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Data.LocalMock;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance;

static class Program
{
    internal static IAuthenticationService CreateAuthenticationService() =>
        new AuthenticationService(
            new AuthRepository(),
            new SessionRepository(),
            new AuditLogRepository(),
            TimeProvider.System,
            new AuthSecurityOptions(),
            new SupabaseAuthClient());

    private static bool IsLocalMockEnabled(string[] args)
    {
        if (args.Any(a => a.Equals("--local-mock", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        string? envFlag = Environment.GetEnvironmentVariable("MCT_LOCAL_MOCK");
        return string.Equals(envFlag, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(envFlag, "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Trace.TraceError($"Unhandled UI exception: {e.Exception}");
            MessageBox.Show(
                Form.ActiveForm,
                "An unexpected error occurred. Please try again or contact your administrator.",
                "Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                Trace.TraceError($"Unhandled domain exception: {ex}");
            }
        };

        AntdUI.Localization.DefaultLanguage = "en-US";
        AntdUI.Localization.SetLanguage("en-US");
        AntdUI.Config.Mode = AntdUI.TMode.Light;
        AntdUI.Config.TextRenderingHighQuality = true;
        AntdUI.Style.Db.SetPrimary(AppTheme.Colors.PrimarySolid);

        bool localMockMode = IsLocalMockEnabled(args);
        bool showLoginInMock = args.Any(a => a.Equals("--show-login", StringComparison.OrdinalIgnoreCase));
        using LocalMockEnvironment? localMock = localMockMode ? LocalMockEnvironment.Start() : null;

        IAuthenticationService authService;
        if (localMock is not null)
        {
            authService = localMock.CreateAuthenticationService();
            AppServices.InitializeDefaults(
                localMock.CreateDbContext,
                supabaseAuthClient: localMock.AuthClient,
                emailService: localMock.EmailService,
                storageClient: localMock.StorageClient);
        }
        else
        {
            authService = CreateAuthenticationService();
            AppServices.InitializeDefaults();
        }

        bool autoLoginNext = localMock is not null && !showLoginInMock;

        while (true)
        {
            AppSession.Clear();

            if (autoLoginNext && localMock is not null)
            {
                autoLoginNext = false;
                AuthResult mockLogin = Task.Run(() => authService.LoginAsync(
                    new LoginRequest(LocalMockEnvironment.SupervisorEmail, LocalMockEnvironment.DefaultPassword),
                    Environment.MachineName)).GetAwaiter().GetResult();

                if (!mockLogin.Succeeded || mockLogin.User is null || string.IsNullOrWhiteSpace(mockLogin.SessionToken))
                {
                    MessageBox.Show(
                        $"Could not sign in to the local mock supervisor account: {mockLogin.Message}",
                        "Local Mock Mode",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    break;
                }

                AppSession.SetSession(
                    mockLogin.User,
                    mockLogin.SessionToken,
                    mockLogin.SupabaseAccessToken,
                    mockLogin.SupabaseRefreshToken);
            }
            else
            {
                using var loginForm = new Forms.LoginForm(authService);
                if (localMock is not null)
                {
                    loginForm.Text += " [LOCAL MOCK]";
                }

                if (loginForm.ShowDialog() != DialogResult.OK || !AppSession.IsAuthenticated)
                {
                    break;
                }
            }

            using var mainForm = new Forms.MainForm(authService, AppServices.Authorization);
            if (localMock is not null)
            {
                mainForm.Text += " [LOCAL MOCK]";
            }

            Application.Run(mainForm);

            if (!mainForm.LoggedOut)
            {
                break;
            }
        }
    }
}
