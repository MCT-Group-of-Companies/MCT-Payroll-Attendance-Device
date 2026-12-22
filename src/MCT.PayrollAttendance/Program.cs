using MCT.PayrollAttendance.Configuration;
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
            new PasswordResetTokenRepository());

    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        AntdUI.Localization.DefaultLanguage = "en-US";
        AntdUI.Localization.SetLanguage("en-US");
        AntdUI.Config.Mode = AntdUI.TMode.Light;
        AntdUI.Config.TextRenderingHighQuality = true;
        AntdUI.Style.Db.SetPrimary(AppTheme.Colors.PrimarySolid);

        IAuthenticationService authService = CreateAuthenticationService();
        AppServices.InitializeDefaults();

        while (true)
        {
            AppSession.Clear();

            using var loginForm = new Forms.LoginForm(authService);
            if (loginForm.ShowDialog() != DialogResult.OK || !AppSession.IsAuthenticated)
            {
                break;
            }

            using var mainForm = new Forms.MainForm(authService, AppServices.Authorization);
            Application.Run(mainForm);

            if (!mainForm.LoggedOut)
            {
                break;
            }
        }
    }
}
