using System.ComponentModel;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Operations;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Dedicated Employee Profile host preserving selected EmployeeRecord context across Overview, Attendance, Payroll &amp; Deductions, and Payslips.
/// </summary>
public class EmployeeProfileHostControl : UserControl
{
    private EmployeeRecord _employee;
    private readonly long? _employeeDbId;
    private ServiceResult<IReadOnlyList<PayrollSheet>> _payrolls = null!;
    private IReadOnlyList<AttendanceRecord> _attendance = [];
    private bool _isLoading = true;
    private readonly Panel _tabBodyHost;
    private readonly AvatarBadge _avatar;
    private readonly Label _lblName;
    private readonly Label _lblIdentitySubtitle;
    private readonly StatusPill _statusPill;
    private readonly Dictionary<string, AppButton> _tabButtons = new();
    private string _activeTab;
    private bool _showFullAttendanceHistory;
    private string _selectedPayslipPeriod = "All Periods";
    private EmployeeProfileDto? _profile;
    private EmployeeDeductionsPanel? _deductions;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool CanViewSalary { get; set; } = true;
    public event EventHandler? BackRequested;
    public event EventHandler<EmployeeRecord>? EmployeeUpdated;

    public EmployeeProfileHostControl(EmployeeRecord employee, string initialTab = "Overview", long? employeeDbId = null)
    {
        _employee = employee;
        _employeeDbId = employeeDbId;
        _activeTab = initialTab;

        DoubleBuffered = true;
        Dock = DockStyle.Fill;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Padding = new Padding(AppTheme.Spacing.PagePadding, 4, AppTheme.Spacing.PagePadding, AppTheme.Spacing.PagePadding);

        // Top Bar: Back Button + Employee Header + Tab Strip
        var topContainer = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 186,
            Margin = new Padding(0),
            ColumnCount = 1,
            RowCount = 3,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        topContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
        topContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, 84f));
        topContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));

        // Row 0: Back to Employees
        var backRow = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Color.Transparent };
        var backFont = AppTheme.Typography.CreateFont(11f, FontStyle.Bold);
        int backWidth = Math.Max(204, TextRenderer.MeasureText("← Back to Employees", backFont).Width + 36);
        var btnBack = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "← Back to Employees",
            Size = new Size(backWidth, 38),
            Font = backFont,
            Location = new Point(0, 4)
        };
        btnBack.Click += (_, _) => BackRequested?.Invoke(this, EventArgs.Empty);
        backRow.Controls.Add(btnBack);

        // Row 1: Employee Identity Strip
        var idRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58f));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110f));

        _avatar = new AvatarBadge
        {
            Initials = _employee.Initials,
            ShowOnlineIndicator = false,
            Size = new Size(48, 48),
            Margin = new Padding(0, 14, 0, 0)
        };

        var infoFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(4, 6, 0, 4),
            BackColor = Color.Transparent
        };
        _lblName = new Label
        {
            Text = _employee.FullName,
            Font = AppTheme.Typography.CreateFont(15.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            AutoSize = true,
            Margin = new Padding(0)
        };
        _lblIdentitySubtitle = new Label
        {
            Text = $"{_employee.EmployeeId}  ·  {_employee.Shift} Shift ({_employee.Company})",
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            AutoSize = true,
            Padding = new Padding(0, 0, 0, 2),
            Margin = new Padding(0, 2, 0, 0)
        };
        infoFlow.Controls.Add(_lblName);
        infoFlow.Controls.Add(_lblIdentitySubtitle);

        _statusPill = new StatusPill
        {
            Kind = _employee.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) ? StatusPillKind.Active : StatusPillKind.Late,
            Text = _employee.Status,
            Size = new Size(92, 26),
            Margin = new Padding(8, 24, 0, 0)
        };

        idRow.Controls.Add(_avatar, 0, 0);
        idRow.Controls.Add(infoFlow, 1, 0);
        idRow.Controls.Add(_statusPill, 2, 0);

        // Row 2: 4-Tab Bar
        var tabBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 6),
            BackColor = Color.Transparent
        };

        var tabFont = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold);
        foreach (var (key, label) in new (string, string)[]
        {
            ("Overview", "Overview"),
            ("Attendance", "Attendance"),
            ("Payroll", "Payroll & Deductions"),
            ("Payslips", "Payslips")
        })
        {
            int tabWidth = Math.Max(136, TextRenderer.MeasureText(label, tabFont).Width + 40);
            var tabBtn = new AppButton
            {
                Text = label,
                Size = new Size(tabWidth, 40),
                Margin = new Padding(0, 0, 10, 0),
                CornerRadius = AppTheme.Radii.Button,
                Font = tabFont
            };
            tabBtn.Click += (_, _) => SelectTab(key);
            _tabButtons[key] = tabBtn;
            tabBar.Controls.Add(tabBtn);
        }

        topContainer.Controls.Add(backRow, 0, 0);
        topContainer.Controls.Add(idRow, 0, 1);
        topContainer.Controls.Add(tabBar, 0, 2);

        _tabBodyHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 8, 0, 0)
        };

        Controls.Add(_tabBodyHost);
        Controls.Add(topContainer);

        Load += async (_, _) => await LoadProfileAsync();
        SelectTab(_activeTab);
        ScreenLoader.Run(this, LoadAsync, data =>
        {
            (_payrolls, _attendance) = data;
            _isLoading = false;
            SelectTab(_activeTab);
        });
    }

    private async Task<(ServiceResult<IReadOnlyList<PayrollSheet>> Payrolls, IReadOnlyList<AttendanceRecord> Attendance)> LoadAsync()
    {
        var payrolls = AppServices.LoadForActiveCompanyAsync((token, company) =>
            AppServices.PayrollRuns.ListForEmployeeAsync(token, company, _employee.DatabaseId ?? 0));
        var attendance = CompanyScopeLoader.LoadActiveCompanyAttendanceAsync(employeeCode: _employee.EmployeeId);
        await Task.WhenAll(payrolls, attendance);
        return (await payrolls, await attendance);
    }

    private async Task LoadProfileAsync()
    {
        if (!_employeeDbId.HasValue)
        {
            return;
        }

        try
        {
            var result = await AppServices.Employees.GetProfileAsync(
                AppSession.SessionToken,
                _employeeDbId.Value,
                AppSession.IsSupervisor ? AppSession.ActiveCompanyId : null);

            if (AppServices.HandleAuthorizationFailure(result, FindForm()))
            {
                return;
            }

            _profile = result.Data;
            if (!IsDisposed)
            {
                SelectTab(_activeTab);
            }
        }
        catch (Exception ex)
        {
            if (FindForm() is { IsDisposed: false } owner)
            {
                MessageBox.Show(
                    owner,
                    $"Unable to load employee profile from Supabase: {ex.Message}",
                    "Database Connection Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _deductions?.Dispose();
        }
        base.Dispose(disposing);
    }

    public void SelectTab(string tabKey)
    {
        _activeTab = tabKey;
        foreach (var (key, btn) in _tabButtons)
        {
            btn.Variant = key == tabKey ? AppButtonVariant.CompactAction : AppButtonVariant.SecondaryOutline;
            btn.Height = 40;
        }

        _tabBodyHost.Controls.Clear();
        if (_isLoading)
        {
            _tabBodyHost.Controls.Add(Unavailable(ScreenLoader.LoadingText, string.Empty));
            return;
        }
        Control page = tabKey switch
        {
            "Attendance" => BuildAttendancePage(),
            "Payroll" => BuildPayrollPage(),
            "Payslips" => BuildPayslipsPage(),
            _ => BuildOverviewPage()
        };
        _tabBodyHost.Controls.Add(page);
    }

    // 01. EMPLOYEE OVERVIEW
    private Control BuildOverviewPage()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        // Personal & Employment Info Card
        var infoCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Height = 330,
            Title = "Personal & Employment Details",
            Subtitle = "Core profile & employment details",
            Margin = new Padding(0, 0, 8, 14)
        };
        if (CanEditCurrentEmployee())
        {
            var btnEditDetails = new AppButton
            {
                Variant = AppButtonVariant.SecondaryOutline,
                Text = "Edit Details",
                Size = new Size(116, 34),
                Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold)
            };
            btnEditDetails.Click += async (_, _) => await OpenEditEmployeeModalAsync();
            infoCard.SetHeaderAction(btnEditDetails);
        }
        var infoGrid = CreateKeyValueGrid([
            ("Employee ID", _employee.EmployeeId),
            ("Company", _employee.Company),
            ("Shift", _employee.Shift),
            ("Status", _employee.Status),
            ("Date Hired", _employee.DateHired.ToString("MMMM d, yyyy")),
            ("Email", string.IsNullOrWhiteSpace(_employee.Email) ? "-" : _employee.Email)
        ]);
        infoCard.BodyHost.Controls.Add(infoGrid);

        // Salary Summary Card
        PayrollSheet? last = _payrolls.Data?.FirstOrDefault();
        PayrollResult? pay = last?.Rows[0].Pay;

        var salaryCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Height = 330,
            Title = "Salary & Recent Payroll Summary",
            Subtitle = "Daily rate editable · payroll totals read-only",
            Margin = new Padding(8, 0, 0, 14)
        };
        if (CanViewSalary && CanEditCurrentEmployee())
        {
            var btnEditRate = new AppButton
            {
                Variant = AppButtonVariant.SecondaryOutline,
                Text = "Edit Rate",
                Size = new Size(104, 34),
                Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold)
            };
            btnEditRate.Click += async (_, _) => await OpenEditEmployeeModalAsync();
            salaryCard.SetHeaderAction(btnEditRate);
        }
        var salaryGrid = CreateKeyValueGrid(CanViewSalary
            ? [
                ("Daily Rate", UiKit.Peso(_employee.BasicSalary)),
                ("Last Payroll", last?.Period.Label ?? "None approved yet"),
                ("Gross Pay", pay is null ? "-" : UiKit.Peso(pay.GrossPay)),
                ("Deductions", pay is null ? "-" : UiKit.Peso(pay.TotalDeductions)),
                ("Net Pay", pay is null ? "-" : UiKit.Peso(pay.NetPay)),
                ("Status", last?.State.ToString() ?? "-")
            ]
            : [
                ("Salary Access", "Restricted — Payroll/Admin permission required")
            ]);
        salaryCard.BodyHost.Controls.Add(salaryGrid);

        // Weekly Attendance Summary Card
        var weeklyCard = new SectionCard
        {
            Dock = DockStyle.Top,
            Height = 176,
            Title = "Weekly Attendance Summary",
            Subtitle = "Scheduled working days & current week hours",
            Margin = new Padding(0)
        };

        var weeklyPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        weeklyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        weeklyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var strip = new WorkingDaysStrip
        {
            DisplayMode = WorkingDaysDisplayMode.ExpandedChips,
            WorkingDays = _employee.WorkingDays,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 6, 16, 0)
        };

        List<AttendanceRecord> week = CurrentWeek();
        var hoursSummary = new Label
        {
            Text = $"Scheduled Days: {_employee.WorkingDays.Count(d => d)} days / week\nThis Week: {week.Sum(r => r.WorkedHours):0.#} hrs  ({week.Sum(r => r.OvertimeMinutes) / 60.0:0.#} hrs OT)",
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight
        };

        weeklyPanel.Controls.Add(strip, 0, 0);
        weeklyPanel.Controls.Add(hoursSummary, 1, 0);
        weeklyCard.BodyHost.Controls.Add(weeklyPanel);

        layout.Controls.Add(infoCard, 0, 0);
        layout.Controls.Add(salaryCard, 1, 0);
        layout.Controls.Add(weeklyCard, 0, 1);
        layout.SetColumnSpan(weeklyCard, 2);
        return layout;
    }

    private List<AttendanceRecord> CurrentWeek()
    {
        DateTime sunday = DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek);
        return _attendance.Where(r => r.Date >= sunday && r.Date < sunday.AddDays(7)).ToList();
    }

    // 02. EMPLOYEE ATTENDANCE
    private Control BuildAttendancePage()
    {
        if (!AppSession.IsSupervisor)
        {
            return Unavailable("Attendance is not available", "Only the Supervisor of this company can view attendance.");
        }

        IReadOnlyList<AttendanceRecord> records = _showFullAttendanceHistory ? _attendance : CurrentWeek();
        AttendanceSummaryStats summary = CompanyScopeLoader.ComputeAttendanceSummary(records);
        string scope = _showFullAttendanceHistory ? "All records" : "Current week";

        var container = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        container.RowStyles.Add(new RowStyle(SizeType.Absolute, 148f));
        container.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
        container.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        // KPI Row
        var kpis = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 12)
        };
        kpis.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        for (int i = 0; i < 4; i++)
        {
            kpis.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }

        kpis.Controls.Add(new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 9, 0), Title = "Days Worked", Value = $"{records.Sum(r => r.DaysWorked ?? 0m):0.#}", Subtext = scope, Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg }, 0, 0);
        kpis.Controls.Add(new StatCard { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 6, 0), Title = "Total Hours", Value = $"{records.Sum(r => r.WorkedHours):0.#}h", Subtext = "Regular + Overtime", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimarySolid }, 1, 0);
        kpis.Controls.Add(new StatCard { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 3, 0), Title = "Overtime / Undertime", Value = $"{summary.TotalOvertimeMinutes / 60.0:0.#}h / {summary.TotalUndertimeMinutes / 60.0:0.#}h", Subtext = scope, Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimaryDeep }, 2, 0);
        kpis.Controls.Add(new StatCard { Dock = DockStyle.Fill, Margin = new Padding(9, 0, 0, 0), Title = "Late / Absences", Value = $"{summary.LateDays} / {summary.AbsentDays}", Subtext = "Days", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.ErrorBorder }, 3, 0);

        // Toggle Bar
        var toggleBar = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        var lblScope = new Label
        {
            Text = _showFullAttendanceHistory ? "Showing Full Attendance History" : "Showing Current Week Attendance",
            Font = AppTheme.Typography.SubHeading(),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(0, 10)
        };
        string toggleText = _showFullAttendanceHistory ? "Show Current Week Only" : "View Full Attendance History";
        var toggleFont = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold);
        int toggleWidth = Math.Max(240, TextRenderer.MeasureText(toggleText, toggleFont).Width + 36);
        var btnToggle = new AppButton
        {
            Variant = _showFullAttendanceHistory ? AppButtonVariant.CompactAction : AppButtonVariant.SecondaryOutline,
            Text = toggleText,
            Font = toggleFont,
            Size = new Size(toggleWidth, 36),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(Math.Max(260, toggleBar.Width - toggleWidth), 4)
        };
        btnToggle.Click += (_, _) =>
        {
            _showFullAttendanceHistory = !_showFullAttendanceHistory;
            SelectTab("Attendance");
        };
        toggleBar.Resize += (_, _) => btnToggle.Location = new Point(Math.Max(260, toggleBar.Width - btnToggle.Width), 4);
        toggleBar.Controls.Add(lblScope);
        toggleBar.Controls.Add(btnToggle);

        // Daily Time Records Table (AntdUI.Table)
        var grid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 40);
        grid.Columns =
        [
            new AntdUI.Column("Date", "DATE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("ClockIn", "CLOCK IN", AntdUI.ColumnAlign.Left) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("ClockOut", "CLOCK OUT", AntdUI.ColumnAlign.Left) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Hours", "HOURS", AntdUI.ColumnAlign.Left) { Width = "14%", Ellipsis = true },
            new AntdUI.Column("Overtime", "OVERTIME", AntdUI.ColumnAlign.Left) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "16%" }
        ];
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is not null)
            {
                var t = e.Record.GetType();
                RowSummaryModal.Show(
                    FindForm(),
                    "Attendance Record Summary",
                    _employee.FullName,
                    ("Date", t.GetProperty("Date")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Clock In", t.GetProperty("ClockIn")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Clock Out", t.GetProperty("ClockOut")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Hours", t.GetProperty("Hours")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Overtime", t.GetProperty("Overtime")?.GetValue(e.Record)?.ToString() ?? "—"));
            }
        };

        container.Controls.Add(Paged(grid, 8, "records", records.Select(r => (object)new
        {
            Date = r.Date.ToString("ddd, MMM d, yyyy"),
            ClockIn = (r.AmIn ?? r.PmIn) is { } start ? AttendanceRecord.FormatTime(start) : "-",
            ClockOut = (r.PmOut ?? r.AmOut) is { } end ? AttendanceRecord.FormatTime(end) : "-",
            Hours = $"{r.WorkedHours:0.#} hrs",
            Overtime = r.OvertimeDisplay,
            Status = MctTableHelper.CreateStatusTag(r.Status)
        }).ToList()), 0, 2);

        container.Controls.Add(kpis, 0, 0);
        container.Controls.Add(toggleBar, 0, 1);
        return container;
    }

    // 03. PAYROLL & DEDUCTIONS
    private Control BuildPayrollPage()
    {
        if (!CanViewSalary)
        {
            return new EmptyState
            {
                Title = "Salary Information Restricted",
                Description = "Your current role does not have permission to view salary and deduction details.",
                ActionText = string.Empty
            };
        }

        if (!AppSession.IsSupervisor || _employee.DatabaseId is not { } employeeId)
        {
            return NoPayroll();
        }

        // Kept while the profile is open, so changes not saved yet survive a visit to another tab.
        _deductions ??= new EmployeeDeductionsPanel(employeeId);
        var layout = new Panel { Dock = DockStyle.Top, BackColor = AppTheme.Colors.SurfaceWhite };
        void Stack(params Control[] fromTheTop)
        {
            // Docked from the top, so the last one added is shown first.
            layout.Controls.AddRange(fromTheTop.Reverse().ToArray());
            for (int i = 0; i < fromTheTop.Length; i++)
            {
                fromTheTop[i].TabIndex = i;
            }
            void Fit() => layout.Height = layout.Controls.Cast<Control>().Sum(c => c.Height);
            _deductions.SizeChanged += (_, _) => Fit();
            Fit();
        }
        static Panel Gap() => new() { Dock = DockStyle.Top, Height = 14, BackColor = AppTheme.Colors.SurfaceWhite };

        if (_payrolls.Data is not { Count: > 0 } payrolls)
        {
            EmptyState none = NoPayroll();
            none.Dock = DockStyle.Top;
            none.Height = 200;
            Stack(_deductions, Gap(), none);
            return layout;
        }
        PayrollResult pay = payrolls[0].Rows[0].Pay;

        var topCards = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 290,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 14)
        };
        topCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        topCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        string period = payrolls[0].Period.Label;
        var earningsCard = new SectionCard { Dock = DockStyle.Fill, Title = "Earnings", Subtitle = period, Margin = new Padding(0, 0, 8, 0) };
        earningsCard.BodyHost.Controls.Add(LinesOf(pay, PayLineKind.Earning, "Gross Pay", pay.GrossPay));
        var deductionsCard = new SectionCard { Dock = DockStyle.Fill, Title = "Deductions", Subtitle = $"{period}  ·  Net pay {UiKit.Peso(pay.NetPay)}", Margin = new Padding(8, 0, 0, 0) };
        deductionsCard.BodyHost.Controls.Add(LinesOf(pay, PayLineKind.Deduction, "Total Deductions", pay.TotalDeductions));

        topCards.Controls.Add(earningsCard, 0, 0);
        topCards.Controls.Add(deductionsCard, 1, 0);

        var historyCard = new SectionCard { Dock = DockStyle.Top, Height = 320, Title = "Payroll History" };
        var grid = MctTableHelper.CreateTable(rowHeight: 44, headerHeight: 40);
        grid.Columns =
        [
            new AntdUI.Column("Period", "PAY PERIOD", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Gross", "GROSS PAY", AntdUI.ColumnAlign.Left) { Width = "20%", Ellipsis = true },
            new AntdUI.Column("Deductions", "DEDUCTIONS", AntdUI.ColumnAlign.Left) { Width = "20%", Ellipsis = true },
            new AntdUI.Column("Net", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "20%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "12%" }
        ];

        historyCard.BodyHost.Controls.Add(Paged(grid, 4, "payrolls", payrolls.Select(p => (object)new
        {
            Period = p.Period.Label,
            Gross = UiKit.Peso(p.Rows[0].Pay.GrossPay),
            Deductions = UiKit.Peso(p.Rows[0].Pay.TotalDeductions),
            Net = UiKit.Peso(p.Rows[0].Pay.NetPay),
            Status = MctTableHelper.CreateStatusTag(p.State.ToString())
        }).ToList()));
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is not null)
            {
                var t = e.Record.GetType();
                RowSummaryModal.Show(
                    FindForm(),
                    "Payroll History Summary",
                    _employee.FullName,
                    ("Pay Period", t.GetProperty("Period")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Gross Pay", t.GetProperty("Gross")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Deductions", t.GetProperty("Deductions")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Net Pay", t.GetProperty("Net")?.GetValue(e.Record)?.ToString() ?? "—"));
            }
        };

        Stack(_deductions, Gap(), topCards, Gap(), historyCard);
        return layout;
    }

    // 04. PAYSLIPS
    private Control BuildPayslipsPage()
    {
        if (_payrolls.Data is not { Count: > 0 } payrolls)
        {
            return NoPayroll();
        }
        List<Payslip> allPayslips = payrolls.SelectMany(Payslip.AllOf).ToList();
        static string MonthOf(Payslip slip) => slip.Period.Start.ToString("MMMM yyyy");

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        // Top Filter Bar
        var actionBar = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        var periodFilter = new FilterDropdown { Size = new Size(200, 40), Location = new Point(0, 4) };
        periodFilter.SetItems(["All Periods", .. allPayslips.Select(MonthOf).Distinct()], _selectedPayslipPeriod);

        actionBar.Controls.Add(periodFilter);

        // Split: Payslips Table + Preview Card
        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));

        var grid = MctTableHelper.CreateTable(rowHeight: 46, headerHeight: 42);
        grid.Columns =
        [
            new AntdUI.Column("Ref", "PAYSLIP ID", AntdUI.ColumnAlign.Left) { Width = "30%", Ellipsis = true },
            new AntdUI.Column("Period", "PAY PERIOD", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("NetPay", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "22%", Ellipsis = true },
            new AntdUI.Column("PayDate", "PAYDAY", AntdUI.ColumnAlign.Left) { Width = "20%", Ellipsis = true }
        ];
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is not null)
            {
                var t = e.Record.GetType();
                RowSummaryModal.Show(
                    FindForm(),
                    "Payslip Summary",
                    _employee.FullName,
                    ("Payslip ID", t.GetProperty("Ref")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Pay Period", t.GetProperty("Period")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Net Pay", t.GetProperty("NetPay")?.GetValue(e.Record)?.ToString() ?? "—"),
                    ("Payday", t.GetProperty("PayDate")?.GetValue(e.Record)?.ToString() ?? "—"));
            }
        };

        var preview = new PayslipPreview(new PayslipActions(this));
        var tableHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };

        void RefreshPayslips()
        {
            List<Payslip> filtered = allPayslips.Where(p => _selectedPayslipPeriod == "All Periods" || MonthOf(p) == _selectedPayslipPeriod).ToList();
            tableHost.Controls.Clear();
            tableHost.Controls.Add(Paged(grid, 8, "payslips", filtered.Select(p => (object)new PayslipTableRow(
                p.Id, p.Period.Label, UiKit.Peso(p.Pay.NetPay), p.Period.PayDateLabel, p)).ToList()));
            preview.ShowPayslip(filtered[0]);
        }

        periodFilter.SelectedItemChanged += (_, period) =>
        {
            _selectedPayslipPeriod = period;
            RefreshPayslips();
        };
        grid.CellClick += (_, e) =>
        {
            if (e.Record is PayslipTableRow row)
            {
                preview.ShowPayslip(row.Source);
            }
        };

        RefreshPayslips();
        split.Controls.Add(tableHost, 0, 0);
        split.Controls.Add(preview, 1, 0);

        layout.Controls.Add(actionBar, 0, 0);
        layout.Controls.Add(split, 0, 1);
        return layout;
    }

    private sealed record PayslipTableRow(string Ref, string Period, string NetPay, string PayDate, Payslip Source);

    private static EmptyState Unavailable(string title, string description) =>
        new() { Title = title, Description = description, ActionText = string.Empty };

    private EmptyState NoPayroll() => _payrolls.IsSuccess
        ? Unavailable("No payroll yet", "This employee appears here after a payroll that includes them is approved.")
        : Unavailable("Payroll is not available", _payrolls.Message ?? string.Empty);

    private static Panel LinesOf(PayrollResult pay, PayLineKind kind, string totalLabel, decimal total)
    {
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.Transparent };
        host.Controls.Add(UiKit.Lines(
            [.. pay.Lines.Where(l => l.Kind == kind).Select(l => (l.Label, UiKit.Peso(l.Amount), false)), (totalLabel, UiKit.Peso(total), true)]));
        return host;
    }

    /// <summary>A table with page buttons under it.</summary>
    private static Panel Paged(AntdUI.Table table, int pageSize, string itemName, IReadOnlyList<object> rows)
    {
        int pages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)pageSize));
        var bar = new PaginationBar { Dock = DockStyle.Bottom, Padding = new Padding(0, 8, 0, 0) };
        void Show(int page)
        {
            List<object> shown = rows.Skip((page - 1) * pageSize).Take(pageSize).ToList();
            table.DataSource = shown;
            bar.SetPageInfo(shown.Count, rows.Count, page, pages, itemName);
        }
        bar.PageChanged += (_, page) => Show(page);
        Show(1);
        var host = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        host.Controls.Add(table);
        host.Controls.Add(bar);
        return host;
    }

    private static void DisposeChildren(Control parent)
    {
        foreach (Control child in parent.Controls.Cast<Control>().ToArray())
        {
            child.Dispose();
        }
    }

    private static TableLayoutPanel CreateKeyValueGrid((string Key, string Value)[] items)
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = items.Length,
            BackColor = Color.Transparent
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44f));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56f));

        for (int i = 0; i < items.Length; i++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
            table.Controls.Add(new Label
            {
                Text = items[i].Key,
                Font = AppTheme.Typography.Body(),
                ForeColor = AppTheme.Colors.TextSecondary,
                UseCompatibleTextRendering = true,
                UseMnemonic = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, i);
            table.Controls.Add(new Label
            {
                Text = items[i].Value,
                Font = AppTheme.Typography.BodyMedium(),
                ForeColor = AppTheme.Colors.TextDark,
                UseCompatibleTextRendering = true,
                UseMnemonic = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight
            }, 1, i);
        }

        return table;
    }

    private static DateOnly GetCurrentWeekStart()
    {
        DateTime today = DateTime.Today;
        int diff = (7 + (today.DayOfWeek - DayOfWeek.Monday)) % 7;
        return DateOnly.FromDateTime(today.AddDays(-diff));
    }

    private long? ResolveEmployeeId() => _employeeDbId ?? _employee.DatabaseId ?? _employee.DbEmployeeId;

    private bool CanEditCurrentEmployee()
    {
        if (ResolveEmployeeId() is null)
        {
            return false;
        }

        if (AppSession.IsAdmin)
        {
            return true;
        }

        if (AppSession.IsSupervisor)
        {
            string? role = _profile?.Employee.Role;
            return !string.Equals(role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private void ApplyEmployeeIdentity()
    {
        _avatar.Initials = _employee.Initials;
        _lblName.Text = _employee.FullName;
        _lblIdentitySubtitle.Text = $"{_employee.EmployeeId}  ·  {_employee.Shift} Shift ({_employee.Company})";
        _statusPill.Kind = _employee.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) ? StatusPillKind.Active : StatusPillKind.Late;
        _statusPill.Text = _employee.Status;
    }

    private async Task OpenEditEmployeeModalAsync()
    {
        if (ResolveEmployeeId() is not { } employeeId)
        {
            return;
        }

        IReadOnlyList<AssignedCompanyInfo> availableCompanies;
        if (AppSession.IsAdmin)
        {
            var companiesRes = await AppServices.Companies.ListAsync(AppSession.SessionToken, includeInactive: false);
            if (AppServices.HandleAuthorizationFailure(companiesRes, FindForm()))
            {
                return;
            }

            availableCompanies = (companiesRes.Data ?? [])
                .Where(c => c.IsActive)
                .Select(c => new AssignedCompanyInfo(c.CompanyId, c.CompanyName))
                .ToList();
        }
        else if (AppSession.ActiveCompanyId.HasValue && !string.IsNullOrWhiteSpace(AppSession.ActiveCompanyName))
        {
            availableCompanies = [new AssignedCompanyInfo(AppSession.ActiveCompanyId.Value, AppSession.ActiveCompanyName!)];
        }
        else
        {
            availableCompanies = _employee.AssignedCompanies ?? [];
        }

        if (availableCompanies.Count == 0)
        {
            MessageBox.Show(FindForm(), "No active company is available to update this employee.", "No Active Company", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool isAdminTarget = string.Equals(_profile?.Employee.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);
        string salaryType = _profile?.Employee.SalaryType ?? "DAILY";

        using var modal = new AddEmployeeModal(
            _employee.EmployeeId,
            _employee,
            availableCompanies,
            lockCompany: isAdminTarget || AppSession.IsSupervisor,
            onSubmitAsync: input => AppServices.Employees.UpdateAsync(
                AppSession.SessionToken,
                employeeId,
                new UpdateEmployeeRequest(
                    ActiveCompanyId: AppSession.IsSupervisor ? AppSession.ActiveCompanyId : input.CompanyIds.FirstOrDefault(),
                    EmployeeCode: input.EmployeeCode,
                    EmployeeName: input.FullName,
                    Email: input.Email,
                    SalaryType: salaryType,
                    BasicSalary: input.BasicSalary,
                    Status: input.Status.ToUpperInvariant(),
                    CompanyIds: input.CompanyIds,
                    DateHired: input.DateHired,
                    Shift: input.Shift.ToUpperInvariant(),
                    WorkingDays: EmployeeDirectoryService.FormatWorkingDays(input.WorkingDays),
                    RestDays: RestDaysOf(input.WorkingDays))),
            supervisorAssignedCompanyIds: AppSession.IsSupervisor && AppSession.ActiveCompanyId.HasValue ? [AppSession.ActiveCompanyId.Value] : null,
            activeCompanyId: AppSession.ActiveCompanyId);

        DialogResult dialogResult = modal.ShowDialog(FindForm());
        if (dialogResult == DialogResult.Abort && modal.LastResult is not null)
        {
            AppServices.HandleAuthorizationFailure(modal.LastResult, FindForm());
            return;
        }

        if (dialogResult == DialogResult.OK && modal.LastResult?.Data is { } saved)
        {
            _employee = CompanyScopeLoader.ToEmployeeRecord(saved);
            _deductions?.Dispose();
            _deductions = null;
            ApplyEmployeeIdentity();
            EmployeeUpdated?.Invoke(this, _employee);

            string summary = saved.Recalculated?.Summary is { Length: > 0 } recalculated ? recalculated : string.Empty;
            string notice = saved.DeductionNotice is { Length: > 0 } deductions ? $"\n\n{deductions}" : string.Empty;
            if (summary.Length > 0 || notice.Length > 0)
            {
                UiKit.Info(this, $"{saved.EmployeeName} was saved.{summary}{notice}", "Employee Saved");
            }

            var refreshed = await LoadAsync();
            if (!IsDisposed)
            {
                (_payrolls, _attendance) = refreshed;
                await LoadProfileAsync();
                if (!IsDisposed)
                {
                    SelectTab(_activeTab);
                }
            }
        }
    }

    private static short RestDaysOf(bool[] workingDays) =>
        (short)Enumerable.Range(0, Math.Min(7, workingDays.Length)).Where(day => !workingDays[day]).Sum(day => 1 << day);

    private static string FormatStatus(string status) =>
        string.IsNullOrWhiteSpace(status)
            ? string.Empty
            : char.ToUpperInvariant(status[0]) + status[1..].ToLowerInvariant();
}
