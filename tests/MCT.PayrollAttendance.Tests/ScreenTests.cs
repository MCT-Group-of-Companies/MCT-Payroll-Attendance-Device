using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Forms;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Forms.Pages;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;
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
            null, "Rice Allowance", true, "EVERY_PERIOD", "FIXED", 500m, "ALL", false, null, []));
        await _config.SaveHolidayAsync(w.SupA, w.CompanyA, new DateOnly(2026, 12, 25), "Christmas Day", HolidayType.Regular);
        await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, "LOAN", "Salary loan", 5000m, 1000m, false));

        await _shifts.SaveAsync(w.SupA, w.CompanyA, new SaveShiftRequest(null, "Night", new ShiftTimes(22 * 60, 6 * 60, 2 * 60, 60)));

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

        Assert.Equal(
            ["Salary & Schedule", "Attendance", "Premium Pay", "Holidays", "Allowances & Deductions", "Contributions", "Tax", "History"],
            ShowConfiguration("config", ("Salary & Schedule", "Changes start on Jan 1, 2027."), ("Attendance", "Changes start on Dec 16, 2026.")));

        using (var attPage = new AttendanceTimekeepingControl())
        {
            Paint(attPage, "attendance-columns");
            List<AntdUI.Table> tables = FindControls<AntdUI.Table>(attPage).ToList();
            string[] dailyHeaders = tables[0].Columns.Select(c => c.Title).ToArray();
            Assert.Equal(["EMPLOYEE", "DATE", "1ST TIMEZONE", "2ND TIMEZONE", "OT IN / OUT", "LATE", "OT", "UT", "REMARKS", "STATUS", "ACTION"], dailyHeaders);

            string[] stagedHeaders = tables[1].Columns.Select(c => c.Title).ToArray();
            Assert.Equal(["EMPLOYEE", "TOTAL PRESENT", "TOTAL ABSENT", "STATUS", "CLEAN"], stagedHeaders);
        }

        Assert.Equal(AntdUI.TTypeMini.Success, MctTableHelper.CreateStatusTag("Valid").Type);
        Assert.Equal(AntdUI.TTypeMini.Warn, MctTableHelper.CreateStatusTag("Incomplete").Type);
        Assert.Equal(AntdUI.TTypeMini.Error, MctTableHelper.CreateStatusTag("Error").Type);
        Assert.Equal(AntdUI.TTypeMini.Warn, MctTableHelper.CreateStatusTag("Conflict").Type);
        Assert.Equal(AntdUI.TTypeMini.Info, MctTableHelper.CreateStatusTag("Overwrite").Type);
        Assert.Equal(AntdUI.TTypeMini.Info, MctTableHelper.CreateStatusTag("Resolved").Type);
        Assert.Equal(AntdUI.TTypeMini.Default, MctTableHelper.CreateStatusTag("Keep").Type);
        Assert.Equal(AntdUI.TTypeMini.Primary, MctTableHelper.CreateStatusTag("Reconcile").Type);
        Assert.Equal(AntdUI.TTypeMini.Default, MctTableHelper.CreateStatusTag("Excluded").Type);

        Assert.Equal("08:00-??", StagedEmployeeAttendanceModal.FormatStagedTimePair(new TimeOnly(8, 0), null));
        Assert.Equal("??-17:00", StagedEmployeeAttendanceModal.FormatStagedTimePair(null, new TimeOnly(17, 0)));
        Assert.Equal("-", StagedEmployeeAttendanceModal.FormatStagedTimePair(null, null));

        var employees = _employees.ListAsync(token, w.CompanyA, isActiveCompanyContext: true).GetAwaiter().GetResult().Data!;
        var record = CompanyScopeLoader.ToEmployeeRecord(employees[0]);
        var day16 = _attendance.ListByCompanyAsync(token, w.CompanyA).GetAwaiter().GetResult().Data![^1];
        ShowModal(new EditPayrollModal(open, open.Rows[0]), "modal-edit-payroll");
        ShowModal(new ManageDeductionModal(employees), "modal-loan-add");
        ShowModal(new LoansModal(), "modal-loans");
        ShowModal(new HolidayModal(null, CutoffStart), "modal-holiday");
        ShowModal(new PayItemModal(null, CutoffStart, employees), "modal-pay-item");
        ShowModal(new PayItemModal(null, NextMonth, employees), "modal-pay-item-later");
        ShowModal(new EditAttendanceModal(day16), "modal-edit-attendance");
        ShowModal(new RecordAttendanceModal(open.Period, [new StagedEmployeeOption(w.EmployeeA, "EMP-A", "Ana")], [day16]), "modal-record-attendance");
        var sampleStagedRow = new StagedAttendanceRowDto(
            1, 1, "1.2", "EMP-A", "Ana", w.EmployeeA, "EMP-A", "Ana",
            new DateOnly(2026, 12, 16), new TimeOnly(8, 0), null, new TimeOnly(13, 0), new TimeOnly(17, 0),
            null, null, null, null, null, null, AttendanceImportService.RowStatusWarningIncomplete,
            "Incomplete punch pair", false, null, false, null, 0m, 11m);
        var sampleBatch = new AttendanceDraftBatchDto(
            1, w.CompanyA, 1, CutoffStart, open.Period.End, open.Period.Label,
            "sample.xlsx", "DRAFT", false, 1024, 512, "GZIP", DateTimeOffset.UtcNow,
            1, 0, 0, 0, 1, 0, 0, 0, false,
            [sampleStagedRow], [new StagedEmployeeOption(w.EmployeeA, "EMP-A", "Ana")]);
        using (var stagedModal = new StagedEmployeeAttendanceModal(sampleBatch, w.EmployeeA, "EMP-A", "Ana", "Ana (EMP-A)"))
        {
            Paint(stagedModal, "modal-staged-employee");
            AntdUI.Table modalTable = FindControls<AntdUI.Table>(stagedModal).Single();
            string[] modalHeaders = modalTable.Columns.Select(c => c.Title).ToArray();
            Assert.Equal(["DATE", "1ST TIMEZONE", "2ND TIMEZONE", "OT", "LATE", "OVERTIME", "UNDERTIME", "STATUS", "ACTION"], modalHeaders);
        }
        ShowModal(new EmployeeAttendanceModal(day16.Initials, day16.EmployeeName, day16.Company, day16.Role, day16.EmployeeId), "modal-attendance");
        ShowModal(new ViewDetailsModal(record), "modal-details");
        ShowModal(new AddEmployeeModal("EMP-9", record, [new Data.Repositories.AssignedCompanyInfo(w.CompanyA, "Company A")], lockCompany: true), "modal-employee");
        ShowModal(new ShiftModal(null, ["Shift 1"]), "modal-shift");

        Assert.True(_runs.ApproveAsync(token, w.CompanyA, CutoffStart).GetAwaiter().GetResult().IsSuccess);
        PageShows(new PayrollProcessingControl(), "payroll-approved", net, "Approved");
        PageShows(new PayslipManagementControl(), "payslips-approved", net, "Draft");
        const string later = "Changes start on Jan 1, 2027. Until then, the rules in use today apply.";
        ShowConfiguration("config-approved", ("Attendance", later), ("Premium Pay", later), ("Tax", later));
        ShowModal(new ThirteenthMonthModal(), "modal-13th");
        foreach (string tab in new[] { "Overview", "Attendance", "Payroll", "Payslips" })
        {
            PageShows(new EmployeeProfileHostControl(record, tab), $"profile-{tab}");
        }
    }

    [Fact]
    public async Task EmployeeDeductions_CanBeReadChangedAndSaved()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 5);
        Ok(await _config.SaveItemAsync(w.SupA, w.CompanyA, new SaveItemRequest(null, "Uniform", false, "EVERY_PERIOD", "FIXED", 150m, "ALL", true, null, [])));
        Ok(await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, "LOAN", "Salary loan", 5000m, 500m, false)));
        Ok(await _loans.CreateAsync(w.SupA, w.CompanyA, new CreateLoanRequest(w.EmployeeA, "CASH_BOND", "Tool bond", 3000m, 300m, false)));
        LoanDto bond = (await _loans.ListAsync(w.SupA, w.CompanyA)).Data!.Single(l => l.IsBond);
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        var record = CompanyScopeLoader.ToEmployeeRecord((await _employees.ListAsync(login.SessionToken, w.CompanyA)).Data!.Single(e => e.EmployeeId == w.EmployeeA));

        UiThread.Run(() =>
        {
            using var form = new Form { ClientSize = new Size(1080, 1500) };
            var host = new EmployeeProfileHostControl(record, "Payroll");
            form.Controls.Add(host);
            using Bitmap first = UiThread.Paint(form);
            EmployeeDeductionsPanel panel = FindControls<EmployeeDeductionsPanel>(host).Single();
            string all = string.Join("\n", Texts(panel));
            Assert.All(["₱550.00", "₱1,100.00", "₱275.00", "₱100.00", "Estimate until approved", "Uniform", "-₱150.00"], t => Assert.Contains(t, all));

            // Everything that takes input says what it is.
            List<FilterDropdown> modes = FindControls<FilterDropdown>(panel).ToList();
            List<AppTextBox> amounts = FindControls<AppTextBox>(panel).ToList();
            Assert.Equal((4, 4), (modes.Count, amounts.Count));
            Assert.All(modes.Cast<Control>().Concat(amounts), c => Assert.False(string.IsNullOrEmpty(c.AccessibleName)));
            Assert.All(amounts, a => Assert.False(a.Enabled));

            FilterDropdown sss = modes.Single(m => m.AccessibleName!.StartsWith("SSS"));
            AppTextBox sssAmount = amounts.Single(a => a.AccessibleName!.StartsWith("SSS"));
            AppButton save = FindControls<AppButton>(panel).Single(b => b.Text == "Save Deductions");
            Choose(sss, "Custom amount");
            Assert.True(sssAmount.Enabled);
            int height = panel.Height;
            save.PerformClick();
            UiThread.WaitForData();
            Assert.Contains("Enter an amount from 0.01", string.Join("\n", Texts(panel)));
            Assert.True(panel.Height > height);
            Assert.Equal(DeductionModes.CompanyRate, _deductions.GetAsync(login.SessionToken, w.CompanyA, w.EmployeeA).GetAwaiter().GetResult().Data![0].Mode);

            // Not lost by looking at another tab first.
            sssAmount.Text = "1000";
            host.SelectTab("Overview");
            host.SelectTab("Payroll");
            save.PerformClick();
            WaitUntil(() => Texts(panel).Any(t => t.StartsWith("Saved.")));
            UiThread.WaitForData();
            Assert.Contains("₱500.00", Texts(panel));
            Assert.Equal(1000m, _deductions.GetAsync(login.SessionToken, w.CompanyA, w.EmployeeA).GetAwaiter().GetResult().Data![0].CustomAmount);

            ShowModal(new ReturnBondModal(bond), "modal-bond-return");
            ShowModal(new ConfirmModal("Approve Payroll", string.Join("\n", Enumerable.Range(1, 12).Select(i =>
                $"• Employee Number {i} (EMP-{i}): ₱1,284.10 of tax from the first cutoff will not be collected."))), "modal-confirm-long");
        });
    }

    [Fact]
    public async Task TaxWarnings_AreShownAboveThePayrollTable()
    {
        World w = await SeedAsync();
        DateTimeOffset now = _clock.Now;
        _clock.Now = now.AddDays(-17);
        Ok(await _config.SaveContributionFrequencyAsync(w.SupA, w.CompanyA, PayrollItemCodes.Tax, "SECOND_CUTOFF"));
        _clock.Now = now;
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 5);
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        UiThread.Run(() =>
        {
            PageShows(new PayrollProcessingControl(), "payroll-warning", "There is no attendance or payroll for Dec 1");
            using var config = new PayrollConfigControl();
            config.SelectTab("Tax");
            WaitFor(config);
            Assert.Contains("Second cutoff only", FindControls<FilterDropdown>(config).Select(d => d.SelectedItem));
        });
        await AddDaysAsync(w.CompanyA, w.EmployeeA, new DateOnly(2026, 12, 1), 5);
        UiThread.Run(() => PageShows(new DeductionsControl(), "deductions-pending"));
        UiThread.Run(() => PageShows(new PayrollProcessingControl(), "payroll-pending", "Needs Fix"));
    }

    [Fact]
    public async Task ContributionsTab_ListsTheCompanysOwnContributionAndOffersToAddOne()
    {
        World w = await SeedAsync();
        Ok(await _config.SaveContributionAsync(w.SupA, w.CompanyA, new SaveContributionRequest(
            null, "HMO", "ALL", false, [], "EVERY_PERIOD", new ContributionRateInput(0m, "FIXED", 300m, 500m))));
        CompanyContributionDto own = (await _config.ListItemsAsync(w.SupA, w.CompanyA)).Data!.Contributions[0];
        var employees = (await _employees.ListAsync(w.SupA, w.CompanyA)).Data!;
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        UiThread.Run(() =>
        {
            using var form = new Form { ClientSize = new Size(900, 660) };
            var config = new PayrollConfigControl();
            form.Controls.Add(config);
            config.SelectTab("Contributions");
            using Bitmap first = UiThread.Paint(form);
            WaitUntil(() => FindControls<FilterDropdown>(config).Any(d => d.SelectedItem == "SSS"));
            FilterDropdown picker = FindControls<FilterDropdown>(config).Single(d => d.SelectedItem == "SSS");
            Assert.Equal(["SSS", "PhilHealth", "Pag-IBIG", "HMO", "+ Add contribution..."],
                FindControls<AntdUI.Select>(picker).Single().Items.Cast<object>().Select(i => i.ToString()));
            Assert.DoesNotContain("Stop", FindControls<AppButton>(config).Select(b => b.Text));

            Choose(picker, "HMO");
            WaitUntil(() => FindControls<AppButton>(config).Any(b => b.Text == "Stop"));
            Assert.All(FindControls<AppButton>(config).Where(b => b.Text is "Stop" or "Edit Details"),
                b => Assert.True(b.Parent!.Parent!.ClientRectangle.Contains(b.Parent.Parent.RectangleToClient(b.RectangleToScreen(b.ClientRectangle))), b.Text));
            DataGridViewRow row = FindControls<StyledDataGridView>(config).Single().Rows[0];
            Assert.Equal(["0", "Fixed amount", "300", "500"], row.Cells.Cast<DataGridViewCell>().Select(c => c.Value?.ToString()));

            ShowModal(new ContributionModal(null, CutoffStart, employees), "modal-contribution-add");
            ShowModal(new ContributionModal(own, CutoffStart, employees), "modal-contribution-edit");
        });
    }

    [Fact]
    public async Task Payslips_CanBeTickedAcrossPagesAndSearches_AndFoundInHistory()
    {
        World w = await SeedAsync();
        for (int i = 1; i <= 6; i++)
        {
            Ok(await _employees.CreateAsync(w.Admin, new CreateEmployeeRequest(w.CompanyA, $"EMP-{i}", $"Worker {i}", null, 1000m)));
        }
        Ok(await _runs.ApproveAsync(w.SupA, w.CompanyA, CutoffStart));
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);

        UiThread.Run(() =>
        {
            using var main = new MainForm(_auth, _authz) { Size = new Size(1120, 720) };
            main.NavigateTo("Payslips");
            using Bitmap first = UiThread.Paint(main);
            var page = FindControls<PayslipManagementControl>(main).Single();
            var history = FindControls<PayslipHistoryControl>(page).Single();
            AntdUI.Table grid = FindControls<AntdUI.Table>(page).Single(t => !history.Contains(t));
            var search = FindControls<SearchInput>(page).Single(s => !history.Contains(s));
            var pages = FindControls<PaginationBar>(page).Single(p => !history.Contains(p));
            var all = FindControls<AntdUI.Checkbox>(page).Single();
            AppButton download = FindControls<AppButton>(page).Single(b => b.Text.StartsWith("Download Selected"));
            AppButton print = FindControls<AppButton>(page).Single(b => b.Text.StartsWith("Print Selected"));
            int rows = _runs.GetAsync(login.SessionToken!, w.CompanyA, CutoffStart).GetAwaiter().GetResult().Data!.Rows.Count;
            Assert.True(rows > 5);
            Assert.False(download.Enabled || print.Enabled);

            ClickBox(grid, 0);
            ClickBox(grid, 1);
            Assert.Equal(("Download Selected (2)", "Print Selected (2)", true, true), (download.Text, print.Text, download.Enabled, print.Enabled));
            ClickBox(grid, 1);
            Assert.Equal("Download Selected (1)", download.Text);

            FindControls<AppButton>(pages).Single(b => b.Text == ">").PerformClick();
            Assert.Equal("Download Selected (1)", download.Text);
            ClickBox(grid, 0);
            Assert.Equal(("Download Selected (2)", false), (download.Text, all.Checked));

            // Only what the search shows is ticked and unticked.
            search.Text = "Worker 3";
            UiThread.WaitForData();
            Assert.Equal("Download Selected (2)", download.Text);
            bool had = all.Checked;
            all.Checked = !had;
            Assert.Equal($"Download Selected ({(had ? 1 : 3)})", download.Text);
            search.Text = string.Empty;
            UiThread.WaitForData();
            all.Checked = true;
            Assert.Equal($"Download Selected ({rows})", download.Text);
            all.Checked = false;
            Assert.Equal(("Download Selected", false), (download.Text, download.Enabled));

            page.SelectTab(PayslipManagementControl.HistoryTab);
            UiThread.WaitForData();
            Assert.True(history.Visible);
            AntdUI.Table found = FindControls<AntdUI.Table>(history).Single();
            Assert.False(found.ScrollBar.ShowX || found.ScrollBar.ShowY);
            string text = string.Join("\n", Texts(history));
            Assert.Contains($"of {rows} payslips", text);
            Assert.Contains("Dec 16", text);
            FindControls<SearchInput>(history).Single().Text = "nobody";
            WaitUntil(() => FindControls<EmptyState>(history).Single().Title == "No payslips found");
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    /// <summary>Clicks the box of a table row the way the mouse does.</summary>
    private static void ClickBox(AntdUI.Table grid, int row)
    {
        int header = grid.RowHeightHeader ?? 0, height = grid.RowHeight ?? 0;
        IntPtr at = (IntPtr)(((header + (row * height) + (height / 2)) << 16) | (int)(grid.Width * 0.04));
        SendMessage(grid.Handle, 0x200, IntPtr.Zero, at);
        SendMessage(grid.Handle, 0x201, 1, at);
        SendMessage(grid.Handle, 0x202, IntPtr.Zero, at);
        Application.DoEvents();
    }

    /// <summary>Picks an item the way a click does.</summary>
    private static void Choose(FilterDropdown dropdown, string item) => FindControls<AntdUI.Select>(dropdown).Single().SelectedValue = item;

    private static void WaitUntil(Func<bool> done)
    {
        long giveUpAt = Environment.TickCount64 + 20_000;
        while (!done())
        {
            Assert.True(Environment.TickCount64 < giveUpAt, "The screen never got there.");
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    /// <summary>Opens every tab and checks the texts expected in it. No tab asks for a start date.</summary>
    private static List<string> ShowConfiguration(string name, params (string Tab, string Text)[] expected)
    {
        using var config = new PayrollConfigControl();
        List<string> tabs = config.TabNames.ToList();
        foreach (string tab in tabs)
        {
            config.SelectTab(tab);
            WaitFor(config);
            Assert.DoesNotContain("Loading...", Texts(config));
            Assert.DoesNotContain("Configuration is not available", Texts(config));
            Assert.Empty(FindControls<DateTimePicker>(config));
            string all = string.Join("\n", Texts(config));
            Assert.All(expected.Where(e => e.Tab == tab), e => Assert.Contains(e.Text, all));
            Paint(config, $"{name}-{tab}");
        }
        return tabs;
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

            using var modal = new AddEmployeeModal("EMP-9", record, [new Data.Repositories.AssignedCompanyInfo(w.CompanyB, "Company B"), new Data.Repositories.AssignedCompanyInfo(w.CompanyA, "Company A")]);
            Paint(modal, "admin-modal-employee");
        });
    }

    [Fact]
    public async Task RefreshButton_GetsNewerData_AndKeepsTheScreenWhenTheDatabaseFails()
    {
        World w = await SeedAsync();
        await AddDaysAsync(w.CompanyA, w.EmployeeA, CutoffStart, 2);
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        bool offline = false;
        AppServices.InitializeDefaults(() => offline ? throw new InvalidOperationException("offline") : NewDb(), _clock);

        UiThread.Run(() =>
        {
            using var main = new MainForm(_auth, _authz) { Size = new Size(1120, 720) };
            using Bitmap first = UiThread.Paint(main);
            var header = FindControls<AppHeader>(main).Single();
            AppButton refresh = FindControls<AppButton>(header).Single(b => b.Text == "Refresh");
            void Click()
            {
                refresh.PerformClick();
                UiThread.WaitForData();
            }

            var dashboard = FindControls<DashboardControl>(main).Single();
            Click();
            Assert.Same(dashboard, FindControls<DashboardControl>(main).Single());
            Assert.Contains(Texts(header), t => t.StartsWith("Updated "));

            main.NavigateTo("Attendance");
            UiThread.WaitForData();
            var attendance = FindControls<AttendanceTimekeepingControl>(main).Single();
            Assert.Contains(Texts(attendance), t => t.EndsWith("2 row(s)"));

            // Another PC adds a day; this one is not told about it.
            using (var db = NewDb())
            {
                db.AttendanceRecords.Add(new AttendanceEntity
                {
                    CompanyId = w.CompanyA,
                    EmployeeId = w.EmployeeA,
                    AttendanceDate = CutoffStart.AddDays(2),
                    AttendanceStatus = "PRESENT",
                    DaysWorked = 1m
                });
                db.SaveChanges();
            }
            Click();
            Assert.Contains(Texts(attendance), t => t.EndsWith("3 row(s)"));
            Assert.True(refresh.Enabled);

            offline = true;
            Click();
            Assert.Contains(Texts(attendance), t => t.EndsWith("3 row(s)"));
            Assert.Contains("Could not update", Texts(header));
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

    [Theory]
    [InlineData(1120, 720)]
    [InlineData(1440, 900)]
    public async Task StatCards_NeverCutOffTheirValue(int width, int height)
    {
        await SeedAsync();
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        UiThread.Run(() =>
        {
            using var main = new MainForm(_auth, _authz) { Size = new Size(width, height) };
            int cards = 0;
            foreach (string page in new[] { "Dashboard", "Employees", "Attendance", "Payroll", "Deductions", "Payslips" })
            {
                main.NavigateTo(page);
                UiThread.Paint(main).Dispose();
                foreach (StatCard card in FindControls<StatCard>(main).Where(c => c.Visible))
                {
                    cards++;
                    StatCard.ValueLabel label = FindControls<StatCard.ValueLabel>(card).Single();
                    using Graphics graphics = label.CreateGraphics();
                    Rectangle place = label.Bounds;
                    foreach (string value in new[] { card.Value, "₱1,234,567.89", "Released", "Not Ready", "Dec 31", "2" })
                    {
                        card.Value = value;
                        float needed = StatCard.ValueLabel.WidthOf(graphics, value, label.FittingFont(graphics));
                        Assert.True(needed <= label.Width, $"{page}: {value} needs {needed} of {label.Width}");
                        Assert.Equal(place, label.Bounds);
                    }
                    // A short value goes back to the normal size.
                    Assert.Equal(24f, label.FittingFont(graphics).Size);
                }
            }
            Assert.True(cards >= 12, $"only {cards} cards were checked");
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

    [Fact]
    public async Task MainWindow_ReopensPagesWithoutLoading_UntilSomethingIsSaved()
    {
        World w = await SeedAsync();
        var login = await _auth.LoginAsync(new LoginRequest("a@mct.local", "Password123!"));
        AppSession.SetSession(login.User!, login.SessionToken!);
        int trips = 0;
        AppServices.InitializeDefaults(() =>
        {
            Interlocked.Increment(ref trips);
            return NewDb();
        }, _clock);
        string[] pages = ["Dashboard", "Employees", "Attendance", "Payroll", "Deductions", "Payslips", "PayrollConfig"];

        UiThread.Run(() =>
        {
            using var main = new MainForm(_auth, _authz) { Size = new Size(1120, 720) };
            using Bitmap first = UiThread.Paint(main);
            void Open(string page)
            {
                main.NavigateTo(page);
                UiThread.WaitForData();
                FindControls<PayrollConfigControl>(main).ToList().ForEach(WaitFor);
            }
            foreach (string page in pages)
            {
                Open(page);
            }
            var payroll = FindControls<PayrollProcessingControl>(main).Single();
            var attendance = FindControls<AttendanceTimekeepingControl>(main).Single();
            // The employee list does not report when it is loading.
            int afterFirstVisit;
            do
            {
                afterFirstVisit = trips;
                for (int i = 0; i < 30; i++)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
            }
            while (trips != afterFirstVisit);

            foreach (string page in pages)
            {
                Open(page);
            }
            Assert.Equal(afterFirstVisit, trips);
            Open("Payroll");
            Assert.Same(payroll, FindControls<PayrollProcessingControl>(main).Single());
            Assert.True(payroll.Visible);
            Assert.False(attendance.Visible);

            // Session and audit writes happen all the time and must not count as changes.
            long version = DataChanges.Version;
            using (var db = NewDb())
            {
                db.AuditLogs.Add(new AuditLogEntity { Module = "TEST", Action = "TEST", TableName = "test", CreatedAt = _clock.GetUtcNow() });
                db.SaveChanges();
            }
            Assert.Equal(version, DataChanges.Version);

            using (var db = NewDb())
            {
                db.Employees.First(e => e.Role == "EMPLOYEE").EmployeeName = "Renamed Person";
                db.SaveChanges();
            }
            Open("Payroll");
            Assert.True(payroll.IsDisposed);
            Assert.True(trips > afterFirstVisit);

            // Older pages keep their place on screen while newer data arrives.
            var current = FindControls<PayrollProcessingControl>(main).Single();
            int beforeRefresh = trips;
            MainForm.RefreshPagesAfter = TimeSpan.Zero;
            try
            {
                Open("Payroll");
                Assert.Same(current, FindControls<PayrollProcessingControl>(main).Single());
                Assert.True(trips > beforeRefresh);
            }
            finally
            {
                MainForm.RefreshPagesAfter = TimeSpan.FromMinutes(1);
            }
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
