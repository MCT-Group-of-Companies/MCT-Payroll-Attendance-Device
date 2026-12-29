using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Data.LocalMock;
using MCT.PayrollAttendance.Forms;
using MCT.PayrollAttendance.Forms.Pages;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Tests;

[Collection("Screens")]
public sealed class LocalMockEnvironmentTests
{
    [Fact]
    public async Task LocalMockEnvironment_SeedsAllThreeCompaniesAndRendersEverySupervisorPage()
    {
        using LocalMockEnvironment env = LocalMockEnvironment.Start();
        AntdUI.Config.Mode = AntdUI.TMode.Light;
        AntdUI.Style.Db.SetPrimary(AppTheme.Colors.PrimarySolid);

        IAuthenticationService auth = env.CreateAuthenticationService();
        AppServices.InitializeDefaults(
            env.CreateDbContext,
            supabaseAuthClient: env.AuthClient,
            emailService: env.EmailService,
            storageClient: env.StorageClient);

        try
        {
            AuthResult login = await auth.LoginAsync(
                new LoginRequest(LocalMockEnvironment.SupervisorEmail, LocalMockEnvironment.DefaultPassword),
                "TEST-MACHINE");

            Assert.True(login.Succeeded, login.Message);
            Assert.NotNull(login.User);
            Assert.NotNull(login.SessionToken);
            var user = login.User!;
            Assert.Equal("SUPERVISOR", user.Role);
            Assert.Equal(LocalMockEnvironment.SupervisorName, user.FullName);
            Assert.Equal(3, user.AssignedCompanies!.Count);

            string token = login.SessionToken!;

            // Company 1: Bookworld (richest dataset: 10 regular employees; supervisor account is excluded)
            var bkwEmployees = await AppServices.Employees.ListAsync(token, env.BookworldCompanyId);
            Assert.True(bkwEmployees.IsSuccess, bkwEmployees.Message);
            Assert.Equal(10, bkwEmployees.Data!.Count);
            Assert.All(bkwEmployees.Data, e => Assert.Equal("EMPLOYEE", e.Role));

            var bkwShifts = await AppServices.Shifts.ListAsync(token, env.BookworldCompanyId);
            Assert.True(bkwShifts.IsSuccess, bkwShifts.Message);
            Assert.Equal(3, bkwShifts.Data!.Count);

            var bkwAttendance = await AppServices.Attendance.ListByCompanyAsync(token, env.BookworldCompanyId);
            Assert.True(bkwAttendance.IsSuccess, bkwAttendance.Message);
            Assert.NotEmpty(bkwAttendance.Data!);

            var bkwDrafts = await AppServices.Attendance.ListDraftBatchesAsync(token, env.BookworldCompanyId);
            Assert.True(bkwDrafts.IsSuccess, bkwDrafts.Message);
            Assert.Single(bkwDrafts.Data!);
            Assert.Equal(6, bkwDrafts.Data![0].Rows.Count);
            Assert.Contains(bkwDrafts.Data[0].Rows, r => r.Status == "VALID");
            Assert.Contains(bkwDrafts.Data[0].Rows, r => r.Status == "WARNING_CONFLICT");
            Assert.Contains(bkwDrafts.Data[0].Rows, r => r.Status == "WARNING_INCOMPLETE");
            Assert.Contains(bkwDrafts.Data[0].Rows, r => r.IsExcluded);
            Assert.Contains(bkwDrafts.Data[0].Rows, r => r.Status == "ERROR");

            var bkwFiles = await AppServices.Attendance.ListUploadedFilesAsync(token, env.BookworldCompanyId);
            Assert.True(bkwFiles.IsSuccess, bkwFiles.Message);
            Assert.True(bkwFiles.Data!.Count >= 2);
            var committedFile = bkwFiles.Data.Single(f => f.Status == "COMMITTED");
            Assert.True(committedFile.HasRetainedFile);
            string tempCsv = Path.Combine(Path.GetTempPath(), $"mct-mock-{Guid.NewGuid():N}.csv");
            try
            {
                var download = await AppServices.Attendance.DownloadOriginalFileAsync(
                    token, env.BookworldCompanyId, committedFile.AttendanceFileId, tempCsv);
                Assert.True(download.IsSuccess, download.Message);
                Assert.True(new FileInfo(tempCsv).Length > 0);
            }
            finally
            {
                if (File.Exists(tempCsv))
                {
                    File.Delete(tempCsv);
                }
            }

            var bkwAdjustments = await AppServices.Attendance.ListAdjustmentsAsync(token, env.BookworldCompanyId);
            Assert.True(bkwAdjustments.IsSuccess, bkwAdjustments.Message);
            Assert.Single(bkwAdjustments.Data!);

            var bkwLoans = await AppServices.Loans.ListAsync(token, env.BookworldCompanyId);
            Assert.True(bkwLoans.IsSuccess, bkwLoans.Message);
            Assert.Equal(6, bkwLoans.Data!.Count);
            Assert.Contains(bkwLoans.Data, l => l.Status == "SUSPENDED");
            Assert.Contains(bkwLoans.Data, l => l.Status == "PAID");
            Assert.Contains(bkwLoans.Data, l => l.IsBond && l.CanReturn && l.Held > 0m);

            var bkwHolidays = await AppServices.Configuration.ListHolidaysAsync(token, env.BookworldCompanyId, env.CurrentPeriod.Start.Year);
            Assert.True(bkwHolidays.IsSuccess, bkwHolidays.Message);
            Assert.True(bkwHolidays.Data!.Count >= 3);

            var bkwItems = await AppServices.Configuration.ListItemsAsync(token, env.BookworldCompanyId);
            Assert.True(bkwItems.IsSuccess, bkwItems.Message);
            Assert.True(bkwItems.Data!.Items.Count >= 3);
            Assert.Single(bkwItems.Data.Contributions);

            var bkwCurrent = await AppServices.PayrollRuns.GetAsync(token, env.BookworldCompanyId, env.CurrentPeriod.Start);
            Assert.True(bkwCurrent.IsSuccess, bkwCurrent.Message);
            Assert.Equal(PayrollState.Open, bkwCurrent.Data!.State);
            Assert.Contains(bkwCurrent.Data.Rows, r => r.IsEdited);

            var bkwPrev = await AppServices.PayrollRuns.GetAsync(token, env.BookworldCompanyId, env.PreviousPeriod.Start);
            Assert.True(bkwPrev.IsSuccess, bkwPrev.Message);
            Assert.Equal(PayrollState.Released, bkwPrev.Data!.State);

            var bkwPrevPrev = await AppServices.PayrollRuns.GetAsync(token, env.BookworldCompanyId, env.TwoCutoffsAgoPeriod.Start);
            Assert.True(bkwPrevPrev.IsSuccess, bkwPrevPrev.Message);
            Assert.Equal(PayrollState.Released, bkwPrevPrev.Data!.State);

            var bkwPayslips = await AppServices.Payslips.SearchAsync(token, env.BookworldCompanyId);
            Assert.True(bkwPayslips.IsSuccess, bkwPayslips.Message);
            Assert.True(bkwPayslips.Data!.Page.TotalCount > 0);

            var bkw13th = await AppServices.PayrollRuns.GetThirteenthMonthAsync(token, env.BookworldCompanyId, env.PreviousPeriod.Start.Year);
            Assert.True(bkw13th.IsSuccess, bkw13th.Message);
            Assert.NotEmpty(bkw13th.Data!.Rows);

            // Company 2: Far East (approved current payroll with draft payslips)
            var feaCurrent = await AppServices.PayrollRuns.GetAsync(token, env.FarEastCompanyId, env.CurrentPeriod.Start);
            Assert.True(feaCurrent.IsSuccess, feaCurrent.Message);
            Assert.Equal(PayrollState.Approved, feaCurrent.Data!.State);

            // Company 3: Hospitality (released previous, open current)
            var mchPrev = await AppServices.PayrollRuns.GetAsync(token, env.HospitalityCompanyId, env.PreviousPeriod.Start);
            Assert.True(mchPrev.IsSuccess, mchPrev.Message);
            Assert.Equal(PayrollState.Released, mchPrev.Data!.State);

            var mchCurrent = await AppServices.PayrollRuns.GetAsync(token, env.HospitalityCompanyId, env.CurrentPeriod.Start);
            Assert.True(mchCurrent.IsSuccess, mchCurrent.Message);
            Assert.Equal(PayrollState.Open, mchCurrent.Data!.State);

            // Open MainForm and render every supervisor page cleanly
            AppSession.SetSession(login.User, login.SessionToken, login.SupabaseAccessToken, login.SupabaseRefreshToken);
            UiThread.Run(() =>
            {
                using var main = new MainForm(auth, AppServices.Authorization) { Size = new Size(1280, 800) };
                foreach (string page in new[] { "Dashboard", "Employees", "Attendance", "Payroll", "Deductions", "Payslips", "PayrollConfig" })
                {
                    main.NavigateTo(page);
                    WaitForConfig(main);
                    using Bitmap bmp = UiThread.Paint(main);
                    Assert.True(bmp.Width > 0 && bmp.Height > 0, $"Page {page} failed to paint.");

                    if (page == "Dashboard")
                    {
                        DashboardControl dashboard = FindControls<DashboardControl>(main).Single();
                        List<MCT.PayrollAttendance.Controls.StatCard> cards =
                            FindControls<MCT.PayrollAttendance.Controls.StatCard>(dashboard).Where(c => c.Visible).ToList();
                        Assert.Equal(4, cards.Count);

                        MCT.PayrollAttendance.Controls.FilterDropdown? companyFilter =
                            FindControls<MCT.PayrollAttendance.Controls.FilterDropdown>(dashboard).FirstOrDefault();
                        if (companyFilter?.Parent is Control filterBar)
                        {
                            int filterBarBottom = filterBar.RectangleToScreen(filterBar.ClientRectangle).Bottom;
                            foreach (var card in cards)
                            {
                                int cardTop = card.RectangleToScreen(card.ClientRectangle).Top;
                                Assert.True(
                                    cardTop >= filterBarBottom,
                                    $"Dashboard StatCard '{card.Title}' top ({cardTop}) overlaps filter bar bottom ({filterBarBottom}).");
                            }
                        }
                    }
                }

                // Verify EmployeeProfileHostControl back button and Overview edit actions fit cleanly inside their containers.
                var sampleRecord = MCT.PayrollAttendance.Services.Operations.CompanyScopeLoader.ToEmployeeRecord(bkwEmployees.Data[0]);
                using var profileForm = new Form { ClientSize = new Size(1200, 760) };
                var profile = new EmployeeProfileHostControl(sampleRecord, "Overview", bkwEmployees.Data[0].EmployeeId);
                profileForm.Controls.Add(profile);
                UiThread.WaitForData();
                using Bitmap profileBmp = UiThread.Paint(profileForm);
                var backBtn = FindControls<MCT.PayrollAttendance.Controls.AppButton>(profile)
                    .Single(b => b.Text == "← Back to Employees");
                Rectangle btnBounds = backBtn.RectangleToScreen(backBtn.ClientRectangle);
                Rectangle rowBounds = backBtn.Parent!.RectangleToScreen(backBtn.Parent.ClientRectangle);
                Assert.True(btnBounds.Top >= rowBounds.Top, $"Back button top ({btnBounds.Top}) clipped by row top ({rowBounds.Top}).");
                Assert.True(btnBounds.Bottom <= rowBounds.Bottom, $"Back button bottom ({btnBounds.Bottom}) clipped by row bottom ({rowBounds.Bottom}).");
                Assert.True(btnBounds.Left >= rowBounds.Left, $"Back button left ({btnBounds.Left}) clipped by row left ({rowBounds.Left}).");
                Assert.True(btnBounds.Right <= rowBounds.Right, $"Back button right ({btnBounds.Right}) clipped by row right ({rowBounds.Right}).");

                foreach (string actionText in new[] { "Edit Details", "Edit Rate" })
                {
                    var actionBtn = FindControls<MCT.PayrollAttendance.Controls.AppButton>(profile)
                        .Single(b => b.Text == actionText);
                    Assert.True(actionBtn.Visible, $"{actionText} button should be visible on Overview.");
                    Rectangle actionBounds = actionBtn.RectangleToScreen(actionBtn.ClientRectangle);
                    Rectangle hostBounds = actionBtn.Parent!.RectangleToScreen(actionBtn.Parent.ClientRectangle);
                    Assert.True(hostBounds.Contains(actionBounds), $"{actionText} button ({actionBounds}) clipped by header action host ({hostBounds}).");
                }
            });
        }
        finally
        {
            AppSession.Clear();
            AppServices.InitializeDefaults();
        }
    }

    private static IEnumerable<T> FindControls<T>(Control root) where T : Control =>
        root.Controls.Cast<Control>().SelectMany(c => FindControls<T>(c).Concat(c is T match ? [match] : []));

    private static void WaitForConfig(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is PayrollConfigControl config)
            {
                long deadline = Environment.TickCount64 + 20_000;
                while (config.IsBusy)
                {
                    Assert.True(Environment.TickCount64 < deadline, "PayrollConfigControl did not finish loading.");
                    Application.DoEvents();
                    Thread.Sleep(5);
                }
            }
            WaitForConfig(c);
        }
    }
}
