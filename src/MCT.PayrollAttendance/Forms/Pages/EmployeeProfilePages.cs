using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Employees;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Dedicated Employee Profile host preserving selected EmployeeRecord context across Overview, Attendance, Payroll &amp; Deductions, and Payslips.
/// </summary>
public class EmployeeProfileHostControl : UserControl
{
    private readonly EmployeeRecord _employee;
    private readonly long? _employeeDbId;
    private readonly Panel _tabBodyHost;
    private readonly Dictionary<string, AppButton> _tabButtons = new();
    private string _activeTab;
    private bool _showFullAttendanceHistory;
    private string _selectedPayslipPeriod = "All Periods";
    private EmployeeProfileDto? _profile;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool CanViewSalary { get; set; } = true;
    public event EventHandler? BackRequested;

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
            Height = 162,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        topContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
        topContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, 76f));
        topContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
        topContainer.Height = 166;

        // Row 0: Back to Employees
        var backRow = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        var btnBack = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "← Back to Employees",
            Size = new Size(196, 34),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Location = new Point(0, 2)
        };
        btnBack.Click += (_, _) => BackRequested?.Invoke(this, EventArgs.Empty);
        backRow.Controls.Add(btnBack);

        // Row 1: Employee Identity Strip
        var idRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58f));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110f));

        var avatar = new AvatarBadge
        {
            Initials = _employee.Initials,
            ShowOnlineIndicator = false,
            Size = new Size(48, 48),
            Margin = new Padding(0, 12, 0, 0)
        };

        var infoFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(4, 4, 0, 0),
            BackColor = Color.Transparent
        };
        infoFlow.Controls.Add(new Label
        {
            Text = _employee.FullName,
            Font = AppTheme.Typography.CreateFont(15.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            AutoSize = true,
            Margin = new Padding(0)
        });
        infoFlow.Controls.Add(new Label
        {
            Text = $"{_employee.EmployeeId}  ·  {_employee.Position} ({_employee.Company})",
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 0)
        });

        var pill = new StatusPill
        {
            Kind = _employee.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) ? StatusPillKind.Active : StatusPillKind.Late,
            Text = _employee.Status,
            Size = new Size(92, 26),
            Margin = new Padding(8, 22, 0, 0)
        };

        idRow.Controls.Add(avatar, 0, 0);
        idRow.Controls.Add(infoFlow, 1, 0);
        idRow.Controls.Add(pill, 2, 0);

        // Row 2: 4-Tab Bar
        var tabBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 4),
            BackColor = Color.Transparent
        };

        var tabFont = AppTheme.Typography.CreateFont(10f, FontStyle.Bold);
        foreach (var (key, label) in new (string, string)[]
        {
            ("Overview", "01. Overview"),
            ("Attendance", "02. Attendance"),
            ("Payroll", "03. Payroll & Deductions"),
            ("Payslips", "04. Payslips")
        })
        {
            int tabWidth = Math.Max(148, TextRenderer.MeasureText(label, tabFont).Width + 36);
            var tabBtn = new AppButton
            {
                Text = label,
                Size = new Size(tabWidth, 36),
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

    public void SelectTab(string tabKey)
    {
        _activeTab = tabKey;
        foreach (var (key, btn) in _tabButtons)
        {
            btn.Variant = key == tabKey ? AppButtonVariant.CompactAction : AppButtonVariant.SecondaryOutline;
            btn.Height = 36;
        }

        _tabBodyHost.Controls.Clear();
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
            Height = 308,
            Title = "Personal & Employment Details",
            Margin = new Padding(0, 0, 8, 14)
        };
        var infoGrid = CreateKeyValueGrid([
            ("Employee ID", _employee.EmployeeId),
            ("Company", _employee.Company),
            ("Position", _employee.Position),
            ("Employment Type", _employee.EmploymentType),
            ("Date Hired", _employee.DateHired.ToString("MMMM d, yyyy")),
            ("Email", _employee.Email),
            ("Contact", _employee.Phone)
        ]);
        infoCard.BodyHost.Controls.Add(infoGrid);

        // Salary Summary Card
        decimal basicSalary = _profile?.Employee.BasicSalary ?? _employee.BasicSalary;
        decimal allowances = _profile?.Employee.ActiveAllowances ?? _employee.Allowances;
        decimal gross = basicSalary + allowances;
        decimal sss = _profile?.SssContribution ?? 0m;
        decimal philHealth = _profile?.PhilHealthContribution ?? 0m;
        decimal pagIbig = _profile?.PagIbigContribution ?? 0m;
        decimal tax = _profile?.EstimatedTax ?? 0m;
        decimal activeLoans = _profile?.ActiveDeductions.Sum(d => d.InstallmentAmount) ?? 0m;
        decimal deductions = sss + philHealth + pagIbig + tax + activeLoans;
        decimal net = gross - deductions;

        var latestRun = _profile?.PayrollHistory.FirstOrDefault();
        string lastRunLabel = latestRun is null
            ? "No payroll runs yet"
            : $"{latestRun.StartDate:MMM d} – {latestRun.EndDate:MMM d, yyyy} ({FormatStatus(latestRun.PayrollStatus)})";

        var salaryCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Height = 308,
            Title = "Salary & Recent Payroll Summary",
            Margin = new Padding(8, 0, 0, 14)
        };
        var salaryGrid = CreateKeyValueGrid(CanViewSalary
            ? [
                ("Basic Salary", $"₱{basicSalary:N2}"),
                ("Allowances", $"₱{allowances:N2}"),
                ("Gross Pay", $"₱{gross:N2}"),
                ("Est. Deductions", $"₱{deductions:N2}"),
                ("Est. Net Pay", $"₱{net:N2}"),
                ("Last Payroll Run", lastRunLabel)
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
        weeklyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65f));
        weeklyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35f));

        var strip = new WorkingDaysStrip
        {
            DisplayMode = WorkingDaysDisplayMode.ExpandedChips,
            WorkingDays = _employee.WorkingDays,
            Margin = new Padding(0, 12, 0, 0)
        };

        DateOnly weekStart = GetCurrentWeekStart();
        var weekRecords = (_profile?.AttendanceRecords ?? [])
            .Where(a => a.AttendanceDate >= weekStart)
            .ToList();
        decimal weekRegularHours = weekRecords.Sum(a => a.DaysWorked * 8m);
        decimal weekOtHours = weekRecords.Sum(a => a.OvertimeHours);

        var hoursSummary = new Label
        {
            Text = $"Scheduled Days: {_employee.WorkingDays.Count(d => d)} days / week\nCurrent Week Logged: {weekRegularHours + weekOtHours:0.#} hrs  ({weekOtHours:0.#} hrs OT)",
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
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

    // 02. EMPLOYEE ATTENDANCE
    private Control BuildAttendancePage()
    {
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

        DateOnly weekStart = GetCurrentWeekStart();
        DateOnly monthStart = new(DateTime.Today.Year, DateTime.Today.Month, 1);
        var allAttendance = _profile?.AttendanceRecords ?? [];
        var scopedAttendance = _showFullAttendanceHistory
            ? allAttendance
            : allAttendance.Where(a => a.AttendanceDate >= weekStart).ToList();

        decimal daysWorked = scopedAttendance.Sum(a => a.DaysWorked);
        decimal otHours = scopedAttendance.Sum(a => a.OvertimeHours);
        decimal utHours = scopedAttendance.Sum(a => a.UndertimeHours);
        decimal totalHours = (daysWorked * 8m) + otHours - utHours;
        int lateCount = scopedAttendance.Count(a => a.LateMinutes > 0);
        int absentCount = scopedAttendance.Count(a => string.Equals(a.AttendanceStatus, "ABSENT", StringComparison.OrdinalIgnoreCase));

        kpis.Controls.Add(new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 9, 0), Title = "Days Worked", Value = $"{daysWorked:0.##}", Subtext = _showFullAttendanceHistory ? "Recorded history" : "Current week", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg }, 0, 0);
        kpis.Controls.Add(new StatCard { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 6, 0), Title = "Total Hours", Value = $"{totalHours:0.#}h", Subtext = "Regular + Overtime", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimarySolid }, 1, 0);
        kpis.Controls.Add(new StatCard { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 3, 0), Title = "Overtime / Undertime", Value = $"{otHours:0.#}h / {utHours:0.#}h", Subtext = "Logged OT / UT", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimaryDeep }, 2, 0);
        kpis.Controls.Add(new StatCard { Dock = DockStyle.Fill, Margin = new Padding(9, 0, 0, 0), Title = "Late / Absences", Value = $"{lateCount} / {absentCount}", Subtext = "Attendance exceptions", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.ErrorBorder }, 3, 0);

        // Toggle Bar
        var toggleBar = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        var lblScope = new Label
        {
            Text = _showFullAttendanceHistory
                ? $"Showing Full Attendance History ({allAttendance.Count} records)"
                : $"Showing Current Week Attendance ({weekStart:MMM d} – {weekStart.AddDays(6):MMM d, yyyy})",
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
            new AntdUI.Column("DaysWorked", "DAYS WORKED", AntdUI.ColumnAlign.Left) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Late", "LATE (MINS)", AntdUI.ColumnAlign.Left) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Undertime", "UNDERTIME", AntdUI.ColumnAlign.Left) { Width = "14%", Ellipsis = true },
            new AntdUI.Column("Overtime", "OVERTIME", AntdUI.ColumnAlign.Left) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "16%" }
        ];

        grid.DataSource = scopedAttendance.Select(r => new
        {
            Date = r.AttendanceDate.ToString("ddd, MMM d, yyyy"),
            DaysWorked = $"{r.DaysWorked:0.##}",
            Late = r.LateMinutes > 0 ? $"{r.LateMinutes} mins" : "-",
            Undertime = r.UndertimeHours > 0 ? $"{r.UndertimeHours:0.##} hrs" : "-",
            Overtime = r.OvertimeHours > 0 ? $"{r.OvertimeHours:0.##} hrs" : "-",
            Status = MctTableHelper.CreateStatusTag(FormatStatus(r.AttendanceStatus))
        }).ToList();

        container.Controls.Add(kpis, 0, 0);
        container.Controls.Add(toggleBar, 0, 1);
        container.Controls.Add(grid, 0, 2);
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

        decimal basicSalary = _profile?.Employee.BasicSalary ?? _employee.BasicSalary;
        decimal allowances = _profile?.Employee.ActiveAllowances ?? _employee.Allowances;
        decimal gross = basicSalary + allowances;
        decimal sss = _profile?.SssContribution ?? 0m;
        decimal philHealth = _profile?.PhilHealthContribution ?? 0m;
        decimal pagIbig = _profile?.PagIbigContribution ?? 0m;
        decimal tax = _profile?.EstimatedTax ?? 0m;
        decimal loans = _profile?.ActiveDeductions.Sum(d => d.InstallmentAmount) ?? 0m;
        decimal totalDeductions = sss + philHealth + pagIbig + tax + loans;
        decimal net = gross - totalDeductions;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 268f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var topCards = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 14)
        };
        topCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        topCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        var earningsCard = new SectionCard { Dock = DockStyle.Fill, Title = "Compensation Breakdown", Margin = new Padding(0, 0, 8, 0) };
        earningsCard.BodyHost.Controls.Add(CreateKeyValueGrid([
            ("Basic Salary", $"₱{basicSalary:N2}"),
            ("Allowances", $"₱{allowances:N2}"),
            ("Gross Monthly Salary", $"₱{gross:N2}"),
            ("Estimated Net Salary", $"₱{net:N2}")
        ]));

        var deductionsCard = new SectionCard { Dock = DockStyle.Fill, Title = "Statutory & Other Deductions", Margin = new Padding(8, 0, 0, 0) };
        deductionsCard.BodyHost.Controls.Add(CreateKeyValueGrid([
            ("SSS Contribution", $"₱{sss:N2}"),
            ("PhilHealth", $"₱{philHealth:N2}"),
            ("Pag-IBIG Fund", $"₱{pagIbig:N2}"),
            ("Withholding Tax", $"₱{tax:N2}"),
            ("Loans & Cash Advances", $"₱{loans:N2}"),
            ("Total Deductions", $"₱{totalDeductions:N2}")
        ]));

        topCards.Controls.Add(earningsCard, 0, 0);
        topCards.Controls.Add(deductionsCard, 1, 0);

        var historyCard = new SectionCard { Dock = DockStyle.Fill, Title = "Payroll History" };
        var grid = MctTableHelper.CreateTable(rowHeight: 44, headerHeight: 40);
        grid.Columns =
        [
            new AntdUI.Column("Period", "PAY PERIOD", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Gross", "GROSS PAY", AntdUI.ColumnAlign.Left) { Width = "20%", Ellipsis = true },
            new AntdUI.Column("Deductions", "DEDUCTIONS", AntdUI.ColumnAlign.Left) { Width = "20%", Ellipsis = true },
            new AntdUI.Column("Net", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "20%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "12%" }
        ];

        var history = _profile?.PayrollHistory ?? [];
        grid.DataSource = history.Select(h => new
        {
            Period = $"{h.StartDate:MMM d} – {h.EndDate:MMM d, yyyy}",
            Gross = $"₱{h.GrossSalary:N2}",
            Deductions = $"₱{h.TotalDeductions:N2}",
            Net = $"₱{h.NetSalary:N2}",
            Status = MctTableHelper.CreateStatusTag(FormatStatus(h.PayrollStatus))
        }).ToList();

        historyCard.BodyHost.Controls.Add(grid);

        layout.Controls.Add(topCards, 0, 0);
        layout.Controls.Add(historyCard, 0, 1);
        return layout;
    }

    // 04. PAYSLIPS
    private Control BuildPayslipsPage()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        // Top Filter & Export Bar
        var actionBar = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        var periodFilter = new FilterDropdown { Size = new Size(200, 40), Location = new Point(0, 4) };
        periodFilter.SetItems(["All Periods", "May 2025", "April 2025", "March 2025"], _selectedPayslipPeriod);

        var downloadFont = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold);
        string downloadText = "Download Payslip";
        var btnDownload = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            Text = downloadText,
            Font = downloadFont,
            Size = new Size(Math.Max(168, TextRenderer.MeasureText(downloadText, downloadFont).Width + 32), 36),
            CornerRadius = AppTheme.Radii.Button,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        var btnPrint = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Print Payslip",
            Font = downloadFont,
            Size = new Size(146, 36),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        actionBar.Resize += (_, _) =>
        {
            btnPrint.Location = new Point(actionBar.Width - btnPrint.Width, 6);
            btnDownload.Location = new Point(btnPrint.Left - 10 - btnDownload.Width, 6);
        };

        actionBar.Controls.Add(periodFilter);
        actionBar.Controls.Add(btnDownload);
        actionBar.Controls.Add(btnPrint);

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
            new AntdUI.Column("Ref", "PAYSLIP ID", AntdUI.ColumnAlign.Left) { Width = "24%", Ellipsis = true },
            new AntdUI.Column("Period", "PAY PERIOD", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("NetPay", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "22%", Ellipsis = true },
            new AntdUI.Column("Released", "DATE", AntdUI.ColumnAlign.Left) { Width = "20%", Ellipsis = true }
        ];

        var allPayslips = (_profile?.PayrollHistory ?? [])
            .Select(h => (
                Ref: $"PS-{h.PayrollDetailId}",
                Period: $"{h.StartDate:MMM d} – {h.EndDate:MMM d, yyyy}",
                MonthGroup: h.StartDate.ToString("MMMM yyyy"),
                Net: $"₱{h.NetSalary:N2}",
                Date: h.PayDate.ToString("MMM d, yyyy"),
                Detail: h))
            .ToArray();

        var periodOptions = new List<string> { "All Periods" };
        periodOptions.AddRange(allPayslips.Select(p => p.MonthGroup).Distinct());
        if (!periodOptions.Contains(_selectedPayslipPeriod))
        {
            _selectedPayslipPeriod = "All Periods";
        }
        periodFilter.SetItems(periodOptions.ToArray(), _selectedPayslipPeriod);

        var previewCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(12, 0, 0, 0),
            Title = "Payslip Preview",
            Subtitle = "No payslip selected"
        };
        var lblPreview = new Label
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true
        };
        previewCard.BodyHost.Controls.Add(lblPreview);

        string activePsId = string.Empty;
        string activePeriod = string.Empty;
        string activePayDate = string.Empty;

        void UpdatePreview((string Ref, string Period, string MonthGroup, string Net, string Date, EmployeePayrollHistoryDto Detail) item)
        {
            activePsId = item.Ref;
            activePeriod = item.Period;
            activePayDate = item.Date;
            previewCard.Subtitle = $"{activePsId} · {activePeriod}";
            lblPreview.Text =
                $"Employee: {_employee.FullName} ({_employee.EmployeeId})\n" +
                $"Company: {_employee.Company}\n" +
                $"Position: {_employee.Position}\n\n" +
                $"Pay Period: {activePeriod}\n" +
                $"Pay Date: {activePayDate}\n" +
                $"Basic Pay: ₱{item.Detail.BasicSalary:N2}\n" +
                $"Allowances: ₱{item.Detail.TotalAllowances:N2}\n" +
                $"Gross Pay: ₱{item.Detail.GrossSalary:N2}\n" +
                $"Deductions: ₱{item.Detail.TotalDeductions:N2}\n" +
                $"Net Take-Home Pay: {item.Net}";
        }

        void RefreshPayslips()
        {
            var filtered = allPayslips.Where(x => _selectedPayslipPeriod == "All Periods" || x.MonthGroup == _selectedPayslipPeriod).ToList();
            grid.DataSource = filtered.Select(p => new
            {
                p.Ref,
                p.Period,
                NetPay = p.Net,
                Released = p.Date,
                Source = p
            }).ToList();
            if (filtered.Count > 0)
            {
                UpdatePreview(filtered[0]);
                btnDownload.Enabled = true;
                btnPrint.Enabled = true;
            }
            else
            {
                activePsId = string.Empty;
                previewCard.Subtitle = "No payslips available";
                lblPreview.Text = "No payroll records found in Supabase for this employee.";
                btnDownload.Enabled = false;
                btnPrint.Enabled = false;
            }
        }

        periodFilter.SelectedItemChanged += (_, period) =>
        {
            _selectedPayslipPeriod = period;
            RefreshPayslips();
        };
        grid.CellClick += (_, e) =>
        {
            if (e.Record is not null)
            {
                var prop = e.Record.GetType().GetProperty("Source");
                if (prop?.GetValue(e.Record) is ValueTuple<string, string, string, string, string, EmployeePayrollHistoryDto> item)
                {
                    UpdatePreview(item);
                }
            }
        };

        btnDownload.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "PDF Document (*.pdf)|*.pdf|Word Document (*.doc)|*.doc|CSV Spreadsheet (*.csv)|*.csv|Printable HTML (*.html)|*.html",
                FileName = $"{_employee.EmployeeId}-{activePsId}"
            };
            if (sfd.ShowDialog(FindForm()) != DialogResult.OK)
            {
                return;
            }

            string ext = Path.GetExtension(sfd.FileName).ToLowerInvariant();
            switch (ext)
            {
                case ".pdf":
                    if (!PayslipDocumentService.ExportPayslipPdf(FindForm(), _employee, sfd.FileName, activePsId, activePeriod, activePayDate))
                    {
                        return;
                    }
                    break;
                case ".csv":
                    File.WriteAllText(sfd.FileName, PayslipDocumentService.BuildPayslipCsv(_employee, activePsId, activePeriod, activePayDate), Encoding.UTF8);
                    break;
                case ".doc":
                    File.WriteAllText(sfd.FileName, PayslipDocumentService.BuildPayslipHtml(_employee, activePsId, activePeriod, activePayDate, forWord: true), Encoding.UTF8);
                    break;
                default:
                    File.WriteAllText(sfd.FileName, PayslipDocumentService.BuildPayslipHtml(_employee, activePsId, activePeriod, activePayDate, forWord: false), Encoding.UTF8);
                    break;
            }

            MessageBox.Show(FindForm(), "Payslip exported successfully.", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        btnPrint.Click += (_, _) =>
        {
            PayslipDocumentService.ShowPrintPreview(FindForm(), _employee, activePsId, activePeriod, activePayDate);
        };

        RefreshPayslips();
        split.Controls.Add(grid, 0, 0);
        split.Controls.Add(previewCard, 1, 0);

        layout.Controls.Add(actionBar, 0, 0);
        layout.Controls.Add(split, 0, 1);
        return layout;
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

    private static string FormatStatus(string status) =>
        string.IsNullOrWhiteSpace(status)
            ? string.Empty
            : char.ToUpperInvariant(status[0]) + status[1..].ToLowerInvariant();
}
