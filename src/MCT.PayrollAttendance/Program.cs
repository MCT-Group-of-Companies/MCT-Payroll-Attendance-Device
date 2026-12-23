using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Utils;

namespace MCT.PayrollAttendance;

static class Program
{
    // Temporary dev flag: set to false to re-enable the LoginForm screen.
    private const bool SkipSignInForDev = true;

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

        bool skipNextLogin = SkipSignInForDev;
        while (true)
        {
            AppSession.Clear();

            if (skipNextLogin && TryAutoLoginSupervisorForDev())
            {
                skipNextLogin = false;
                using var devMainForm = new Forms.MainForm(authService, AppServices.Authorization);
                Application.Run(devMainForm);
                if (!devMainForm.LoggedOut)
                {
                    break;
                }
                continue;
            }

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

    private static bool TryAutoLoginSupervisorForDev()
    {
        try
        {
            using var db = DbContextFactory.Create();
            var supervisor = db.Employees
                .Include(e => e.EmployeeCompanies)
                    .ThenInclude(ec => ec.Company)
                .Where(e => e.Role == AuthRepository.RoleSupervisor && e.Status == "ACTIVE")
                .OrderBy(e => e.EmployeeId)
                .FirstOrDefault();

            if (supervisor is not null)
            {
                var companies = supervisor.EmployeeCompanies
                    .Where(ec => ec.Company is not null && ec.Company.IsActive)
                    .Select(ec => new AssignedCompanyInfo(ec.CompanyId, ec.Company!.CompanyName))
                    .DistinctBy(c => c.CompanyId)
                    .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (companies.Count > 0)
                {
                    string rawToken = TokenGenerator.GenerateToken();
                    string tokenHash = TokenGenerator.ComputeSha256Hex(rawToken);
                    var now = DateTimeOffset.UtcNow;

                    var sessionRepo = new SessionRepository();
                    sessionRepo.CreateAsync(new AuthSessionEntity
                    {
                        EmployeeId = supervisor.EmployeeId,
                        TokenHash = tokenHash,
                        CreatedAt = now,
                        LastActivityAt = now,
                        ExpiresAt = now.AddHours(8)
                    }).GetAwaiter().GetResult();

                    var authUser = new AuthenticatedUser(
                        supervisor.EmployeeId,
                        supervisor.EmployeeName,
                        supervisor.EmployeeEmail ?? string.Empty,
                        supervisor.Role,
                        supervisor.CompanyId,
                        companies.Select(c => c.CompanyId).ToList(),
                        companies);

                    AppSession.SetSession(authUser, rawToken);
                    return true;
                }
            }
        }
        catch
        {
            // Fall back to offline dev supervisor session if DB is unavailable.
        }

        var fallbackCompanies = new List<AssignedCompanyInfo>
        {
            new(1, "MCT Hotel"),
            new(2, "MCT Corp")
        };
        var fallbackUser = new AuthenticatedUser(
            1,
            "Supervisor (Dev)",
            "supervisor@mct.com",
            AuthRepository.RoleSupervisor,
            1,
            [1, 2],
            fallbackCompanies);

        AppSession.SetSession(fallbackUser, "dev-supervisor-session");
        return true;
    }
}
