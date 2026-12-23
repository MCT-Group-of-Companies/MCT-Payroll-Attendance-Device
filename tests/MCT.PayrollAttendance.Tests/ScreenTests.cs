using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Forms;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Forms.Pages;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Operations;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Tests;

/// <summary>Builds and paints every supervisor screen with saved data behind it.</summary>
[Collection("Screens")]
public sealed class ScreenTests : PayrollTestBase
{
    public ScreenTests()
    {
        AntdUI.Config.Mode = AntdUI.TMode.Light;
        AntdUI.Style.Db.SetPrimary(AppTheme.Colors.PrimarySolid);
        AppServices.InitializeDefaults(NewDb, _clock);
    }

    public override void Dispose()
    {
        AppSession.Clear();
        AppServices.InitializeDefaults();
        base.Dispose();
    }

    private static void Paint(Control control, string name)
    {
        Form form = control as Form ?? new Form { ClientSize = new Size(1180, 760) };
        if (!ReferenceEquals(form, control))
        {
            form.Controls.Add(control);
        }
        using Bitmap bmp = UiThread.Paint(form);
        Assert.True(control.IsHandleCreated && control.Visible, name);
        if (!ReferenceEquals(form, control))
        {
            form.Controls.Clear();
            form.Dispose();
        }
    }

    private static IEnumerable<string> Texts(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => Texts(c).Prepend(c is StatCard card ? card.Value : c.Text));

    [Fact]
    public async Task SupervisorScreens_ShowSavedPayrollData()
    {
        World w = await SeedAsync();
        await using (var db = NewDb())
        {
            for (int day = 16; day <= 22; day++)
            {
                db.AttendanceRecords.Add(new AttendanceEntity
                {
                    CompanyId = w.CompanyA,
                    EmployeeId = w.EmployeeA,
                    AttendanceDate = new DateOnly(2026, 12, day),
                    AttendanceStatus = day == 18 ? "ABSENT" : "PRESENT",
                    DaysWorked = day == 18 ? 0m : 1m,
                    AmIn = day == 18 ? null : new TimeOnly(8, 0),
                    PmOut = day == 18 ? null : new TimeOnly(19, 0),
                    OvertimeHours = day == 18 ? 0m : 2m
                });
            }
            await db.SaveChangesAsync();
        }
        await _config.SaveItemAsync(w.SupA, w.CompanyA, new SaveItemRequest(
            null, "Rice Allowance", true, "EVERY_PERIOD", "FIXED", 500m, "ALL", false, CutoffStart, null, []));
        await _config.SaveHolidayAsync(w.SupA, w.CompanyA, new DateOnly(2026, 12, 25), "Christmas Day", HolidayType.Regular);
        await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, "LOAN", "Salary loan", 5000m, 1000m, false));

        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        UiThread.Run(() => ShowSupervisorScreens(login.SessionToken!, w));
    }

    private void ShowSupervisorScreens(string token, World w)
    {
        PayrollSheet open = _runs.GetAsync(token, w.CompanyA).GetAwaiter().GetResult().Data!;
        string net = UiKit.Peso(open.Rows[0].Pay.NetPay);
        PageShows(new PayrollProcessingControl(), "payroll-open", net);
        PageShows(new DashboardControl(), "dashboard", net, "Dec 31");
        PageShows(new PayslipManagementControl(), "payslips-open", "Not Ready");
        PageShows(new DeductionsControl(), "deductions");
        PageShows(new AttendanceTimekeepingControl(), "attendance");
        PageShows(new EmployeeManagementControl(), "employees");

        var config = new PayrollConfigControl();
        foreach (string tab in config.TabNames.ToList())
        {
            config.SelectTab(tab);
            WaitFor(config);
            Assert.DoesNotContain("Loading...", Texts(config));
            Assert.DoesNotContain("Configuration is not available", Texts(config));
            Paint(config, $"config-{tab}");
        }
        config.Dispose();

        var employees = _employees.ListAsync(token, w.CompanyA, isActiveCompanyContext: true).GetAwaiter().GetResult().Data!;
        var record = CompanyScopeLoader.ToEmployeeRecord(employees[0]);
        var day16 = _attendance.ListByCompanyAsync(token, w.CompanyA).GetAwaiter().GetResult().Data![^1];
        ShowModal(new EditPayrollModal(open, open.Rows[0]), "modal-edit-payroll");
        ShowModal(new ManageDeductionModal(employees), "modal-loan-add");
        ShowModal(new LoansModal(), "modal-loans");
        ShowModal(new HolidayModal(null, CutoffStart), "modal-holiday");
        ShowModal(new PayItemModal(null, CutoffStart, employees), "modal-pay-item");
        ShowModal(new EditAttendanceModal(day16), "modal-edit-attendance");
        ShowModal(new EmployeeAttendanceModal(day16.Initials, day16.EmployeeName, day16.Company, day16.Role, day16.EmployeeId), "modal-attendance");
        ShowModal(new ViewDetailsModal(record), "modal-details");
        ShowModal(new AddEmployeeModal("EMP-9", record, ["Company A"], true), "modal-employee");

        Assert.True(_runs.ApproveAsync(token, w.CompanyA, CutoffStart).GetAwaiter().GetResult().IsSuccess);
        PageShows(new PayrollProcessingControl(), "payroll-approved", net, "Approved");
        PageShows(new PayslipManagementControl(), "payslips-approved", net, "Pending");
        ShowModal(new ThirteenthMonthModal(), "modal-13th");
        foreach (string tab in new[] { "Overview", "Attendance", "Payroll", "Payslips" })
        {
            PageShows(new EmployeeProfileHostControl(record, tab), $"profile-{tab}");
        }
    }

    [Fact]
    public async Task Admin_SeesMessagesInsteadOfPayrollInEmployeeProfiles()
    {
        World w = await SeedAsync();
        var login = await _auth.LoginAsync(new LoginRequest("admin@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        var record = CompanyScopeLoader.ToEmployeeRecord((await _employees.ListAsync(login.SessionToken, w.CompanyA)).Data![0]);
        UiThread.Run(() =>
        {
            foreach (string tab in new[] { "Overview", "Attendance", "Payroll", "Payslips" })
            {
                PageShows(new EmployeeProfileHostControl(record, tab), $"admin-profile-{tab}");
            }
        });
    }

    private static void PageShows(Control page, string name, params string[] texts)
    {
        using (page)
        {
            Paint(page, name);
            string all = string.Join("\n", Texts(page));
            Assert.All(texts, text => Assert.Contains(text, all));
        }
    }

    private static void ShowModal(Form modal, string name)
    {
        using (modal)
        {
            Paint(modal, name);
        }
    }

    [Fact]
    public async Task MainWindow_OpensEverySupervisorPageWithoutTableScrollbars()
    {
        World w = await SeedAsync();
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        UiThread.Run(() =>
        {
            using var main = new MainForm(_auth, _authz) { Size = new Size(1120, 720) };
            foreach (string page in new[] { "Dashboard", "Employees", "Attendance", "Payroll", "Deductions", "Payslips", "PayrollConfig" })
            {
                main.NavigateTo(page);
                FindControls<PayrollConfigControl>(main).ToList().ForEach(WaitFor);
                using Bitmap bmp = UiThread.Paint(main);
                foreach (AntdUI.Table table in FindControls<AntdUI.Table>(main))
                {
                    Assert.False(table.ScrollBar.ShowX, $"{page} table ({table.Width}x{table.Height}) scrolls sideways");
                    Assert.False(table.ScrollBar.ShowY, $"{page} table ({table.Width}x{table.Height}) scrolls down");
                }
            }
        });
    }

    [Fact]
    public async Task Pages_OpenBeforeTheirDataArrives_AndSearchingDoesNotLoadAgain()
    {
        await SeedAsync();
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        int trips = 0;
        using var internet = new ManualResetEventSlim();
        AppServices.InitializeDefaults(() =>
        {
            Interlocked.Increment(ref trips);
            internet.Wait(TimeSpan.FromSeconds(20)); // no answer until the test allows it
            return NewDb();
        }, _clock);

        UiThread.Run(() =>
        {
            var closedEarly = new PayrollProcessingControl();
            using var attendance = new AttendanceTimekeepingControl();
            Assert.True(ScreenLoader.IsBusy);
            Assert.Contains(FindControls<EmptyState>(attendance), e => e.Title == ScreenLoader.LoadingText);
            Assert.All(FindControls<StatCard>(closedEarly), card => Assert.Equal("-", card.Value));

            closedEarly.Dispose();
            internet.Set();
            UiThread.WaitForData();
            Assert.DoesNotContain(FindControls<EmptyState>(attendance), e => e.Title == ScreenLoader.LoadingText);

            int afterLoading = trips;
            FindControls<SearchInput>(attendance).Single().Text = "Ana";
            UiThread.WaitForData();
            Assert.Equal(afterLoading, trips);
        });
    }

    private static void WaitFor(PayrollConfigControl config)
    {
        long giveUpAt = Environment.TickCount64 + 20_000;
        while (config.IsBusy)
        {
            Assert.True(Environment.TickCount64 < giveUpAt, "The configuration page never finished loading.");
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    [Fact]
    public async Task ConfigurationTabs_ShareLoadedDataAndNeverBlockTheWindow()
    {
        await SeedAsync();
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        int trips = 0;
        AppServices.InitializeDefaults(() =>
        {
            Interlocked.Increment(ref trips);
            Thread.Sleep(100); // stands in for the internet
            return NewDb();
        }, _clock);

        UiThread.Run(() =>
        {
            using var config = new PayrollConfigControl();
            WaitFor(config);
            int afterPreload = trips;
            foreach (string tab in config.TabNames.ToList())
            {
                config.SelectTab(tab);
                Assert.False(config.IsBusy, $"{tab} was not ready");
            }
            Assert.Equal(afterPreload, trips);

            // The last tab clicked wins, even when an earlier one is still loading.
            using var hurried = new PayrollConfigControl();
            hurried.SelectTab("Tax");
            Assert.True(hurried.IsBusy);
            Assert.Contains("Loading...", Texts(hurried));
            hurried.SelectTab("Holidays");
            WaitFor(hurried);
            Assert.Contains("+ Add Holiday", Texts(hurried));
            Assert.DoesNotContain("Save Tax Table", Texts(hurried));
        });
    }

    private static IEnumerable<T> FindControls<T>(Control root) where T : Control =>
        root.Controls.Cast<Control>().SelectMany(c => FindControls<T>(c).Concat(c is T match ? [match] : []));
}
