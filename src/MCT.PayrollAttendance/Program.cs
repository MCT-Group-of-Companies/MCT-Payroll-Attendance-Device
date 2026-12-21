using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance;

static class Program
{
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

        while (true)
        {
            Services.SessionContext.Clear();
            using var loginForm = new Forms.LoginForm();
            if (loginForm.ShowDialog() != DialogResult.OK)
            {
                break;
            }

            using var mainForm = new Forms.MainForm();
            Application.Run(mainForm);

            if (!mainForm.LoggedOut)
            {
                break;
            }
        }
    }
}
