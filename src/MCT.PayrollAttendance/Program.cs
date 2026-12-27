using System.Diagnostics;
using System.Text;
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
            new SupabaseAuthClient());

    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, args) =>
        {
            Trace.TraceError($"Unhandled UI exception: {args.Exception}");
            MessageBox.Show(
                Form.ActiveForm,
                "An unexpected error occurred. Please try again or contact your administrator.",
                "Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                Trace.TraceError($"Unhandled domain exception: {ex}");
            }
        };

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
