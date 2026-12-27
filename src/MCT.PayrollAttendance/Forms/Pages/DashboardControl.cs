using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Operations;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Dashboard overview page built with reusable MCT UI components (StatCard, SectionCard, StyledDataGridView).
/// </summary>
public class DashboardControl : UserControl, IRefreshablePage
{
    private sealed record CompanyMetric(string Company, int StaffCount, int TotalStaff, Color BarColor);
    private sealed record RecentScan(string Initials, string Name, string Company, string Time, string Status);

    private sealed class ScanTableRow
    {
        public required string Employee { get; init; }
        public required string Company { get; init; }
        public required string Time { get; init; }
        public required AntdUI.CellTag Status { get; init; }
    }

    private List<CompanyMetric> _companyMetrics = [];
    private List<RecentScan> _recentScans = [];
    private IReadOnlyList<EmployeeRecord> _scopedEmployees = [];
    private IReadOnlyList<AttendanceRecord> _scopedAttendance = [];
    private PayrollSheet? _payroll;
    private Control? _root;
    private readonly int _top;

    public event EventHandler<string>? NavigateRequested;

    public DashboardControl()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Fill;
        AutoScroll = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, AppTheme.Spacing.PagePadding);

        var loading = new EmptyState { Title = ScreenLoader.LoadingText, Description = string.Empty, ActionText = string.Empty };
        Controls.Add(loading);
        var supCompanyFilter = FilterDropdown.CreateSupervisorCompanyFilter(this, height: 36);
        if (supCompanyFilter is not null)
        {
            var topFilterBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 44,
                BackColor = AppTheme.Colors.SurfaceWhite,
                Padding = new Padding(0, 0, 0, 6)
            };
            supCompanyFilter.Dock = DockStyle.Right;
            supCompanyFilter.Margin = new Padding(0);
            topFilterBar.Controls.Add(supCompanyFilter);
            Controls.Add(topFilterBar);
        }

        _top = supCompanyFilter is null ? 8 : 54;
        Resize += (_, _) => FitWidth();

        ScreenLoader.Run(this, LoadAsync, data =>
        {
            loading.Dispose();
            Show(data);
        });
    }

    public Task RefreshDataAsync()
    {
        // The first load is still on its way.
        if (_root is null)
        {
            return Task.CompletedTask;
        }

        int failures = DataChanges.LoadFailures;
        return ScreenLoader.RunAsync(this, LoadAsync, data =>
        {
            if (failures == DataChanges.LoadFailures)
            {
                Show(data);
            }
        });
    }

    private void Show((IReadOnlyList<EmployeeRecord> Employees, PayrollSheet? Payroll, IReadOnlyList<AttendanceRecord> Attendance) data)
    {
        (_scopedEmployees, _payroll) = (data.Employees, data.Payroll);
        SuspendLayout();
        AutoScrollPosition = Point.Empty;
        _root?.Dispose();
        ShowOverview(data.Attendance);
        ResumeLayout();
    }

    private void FitWidth()
    {
        if (_root is not null)
        {
            int scrollW = VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0;
            _root.Width = Math.Max(640, ClientSize.Width - Padding.Horizontal - scrollW);
        }
    }

    private static async Task<(IReadOnlyList<EmployeeRecord> Employees, PayrollSheet? Payroll, IReadOnlyList<AttendanceRecord> Attendance)> LoadAsync()
    {
        var employees = CompanyScopeLoader.LoadActiveCompanyEmployeesAsync();
        var payroll = AppServices.LoadForActiveCompanyAsync((token, company) => AppServices.PayrollRuns.GetAsync(token, company));
        // Enough for the current cutoff and the recent scans.
        var attendance = CompanyScopeLoader.LoadActiveCompanyAttendanceAsync(from: DateOnly.FromDateTime(DateTime.Today).AddDays(-60));
        await Task.WhenAll(employees, payroll, attendance);
        return (await employees, (await payroll).Data, await attendance);
    }

    private void ShowOverview(IReadOnlyList<AttendanceRecord> attendance)
    {
        _scopedAttendance = _payroll is null
            ? attendance
            : attendance.Where(r => DateOnly.FromDateTime(r.Date) >= _payroll.Period.Start && DateOnly.FromDateTime(r.Date) <= _payroll.Period.End).ToList();

        int totalStaff = Math.Max(1, _scopedEmployees.Count);
        Color[] palette =
        [
            AppTheme.Colors.PrimarySolid,
            AppTheme.Colors.Primary,
            AppTheme.Colors.PrimaryDeep,
            AppTheme.Colors.PrimarySoft
        ];
        string activeCompanyName = AppSession.ActiveCompanyName ?? "Active Company";
        _companyMetrics =
        [
            new CompanyMetric(activeCompanyName, _scopedEmployees.Count, totalStaff, palette[0])
        ];

        _recentScans = attendance
            .Take(10)
            .Select(r => new RecentScan(
                r.Initials,
                r.EmployeeName,
                r.Company,
                $"{r.Date:MMM d}, {r.ClockWindowCombined}",
                r.Status))
            .ToList();

        var root = new TableLayoutPanel
        {
            Location = new Point(AppTheme.Spacing.PagePadding, _top),
            Width = 1080,
            Height = 880,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 148f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 288f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 444f));

        root.Controls.Add(BuildKpiRow(), 0, 0);
        root.Controls.Add(BuildMiddleSummaryRow(), 0, 1);
        root.Controls.Add(BuildRecentActivitySection(), 0, 2);

        _root = root;
        Controls.Add(root);
        FitWidth();
    }

    private TableLayoutPanel BuildKpiRow()
    {
        var kpiGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(0, 0, 0, 2),
            Margin = new Padding(0, 0, 0, AppTheme.Spacing.SectionGap),
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        for (int i = 0; i < 4; i++)
        {
            kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }
        kpiGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        int totalEmployees = _scopedEmployees.Count;
        int activeEmployees = _scopedEmployees.Count(e => e.Status.Equals("Active", StringComparison.OrdinalIgnoreCase));
        int presentCount = _scopedAttendance.Count(r =>
            !r.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase) && !r.IsUnconfirmed);
        int lateOrAbsentCount = _scopedAttendance.Count(r =>
            r.Status.Equals("Late", StringComparison.OrdinalIgnoreCase) ||
            r.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase));
        string scopeLabel = AppSession.IsSupervisor && !string.IsNullOrWhiteSpace(AppSession.ActiveCompanyName)
            ? $"{AppSession.ActiveCompanyName} only"
            : "Active company scope";

        kpiGrid.Controls.Add(new StatCard
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 12, 0),
            Title = "Total Employees",
            Value = totalEmployees.ToString(),
            Subtext = scopeLabel,
            Icon = StatCardIcon.Employees,
            AccentColor = AppTheme.Colors.PrimarySolid
        }, 0, 0);

        kpiGrid.Controls.Add(new StatCard
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(4, 0, 8, 0),
            Title = "Days Present",
            Value = presentCount.ToString(),
            Subtext = $"This cutoff, {activeEmployees} active staff",
            Icon = StatCardIcon.Present,
            AccentColor = AppTheme.Colors.StatusActiveFg
        }, 1, 0);

        kpiGrid.Controls.Add(new StatCard
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 0, 4, 0),
            Title = "Late / Absent",
            Value = lateOrAbsentCount.ToString(),
            Subtext = "Days in this cutoff",
            Icon = StatCardIcon.Alert,
            AccentColor = AppTheme.Colors.ErrorBorder
        }, 2, 0);

        kpiGrid.Controls.Add(new StatCard
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(12, 0, 0, 0),
            Title = "Next Payday",
            Value = _payroll?.Period.PayDate.ToString("MMM d") ?? "-",
            Subtext = _payroll is null ? "Payroll is not available" : $"₱{_payroll.Rows.Sum(r => r.Pay.GrossPay):N0} gross so far",
            Icon = StatCardIcon.Payroll,
            AccentColor = AppTheme.Colors.PrimaryDeep
        }, 3, 0);

        return kpiGrid;
    }

    private TableLayoutPanel BuildMiddleSummaryRow()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, AppTheme.Spacing.SectionGap),
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        // Left: Company Distribution Card
        var companyCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0),
            Title = "Workforce by Company",
            Subtitle = "Headcount of the active company"
        };

        var btnStaff = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Manage Staff",
            Size = new Size(116, 32),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold)
        };
        btnStaff.Click += (_, _) => NavigateRequested?.Invoke(this, "Employees");
        companyCard.SetHeaderAction(btnStaff);

        var barsPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        barsPanel.Paint += (_, e) => PaintCompanyDistribution(e.Graphics, barsPanel.ClientRectangle);
        barsPanel.Resize += (_, _) => barsPanel.Invalidate();
        companyCard.BodyHost.Controls.Add(barsPanel);

        // Right: Payroll Cycle Card
        var payrollCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 0, 0, 0),
            Title = "Payroll Cycle Overview",
            Subtitle = _payroll is null ? "Payroll is not available" : $"{_payroll.Period.Label} cutoff"
        };

        int toFix = _payroll?.Rows.Count(r => r.Problem is not null) ?? 0;
        var statusPill = new StatusPill
        {
            Kind = toFix > 0 ? StatusPillKind.Late : StatusPillKind.Active,
            Text = toFix > 0 ? "Needs Fix" : _payroll?.State.ToString() ?? "-",
            Size = new Size(96, 26)
        };
        payrollCard.SetHeaderAction(statusPill);

        var cycleLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = Color.Transparent
        };
        cycleLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
        cycleLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
        cycleLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
        cycleLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
        cycleLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        AddCycleRow(cycleLayout, 0, "Estimated Net Pay", _payroll is null ? "-" : UiKit.Peso(_payroll.Rows.Sum(r => r.Pay.NetPay)));
        AddCycleRow(cycleLayout, 1, "To Fix Before Approval", $"{toFix} employee(s)");

        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(0, 4, 0, 0),
            BackColor = Color.Transparent
        };

        var btnAttendance = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            Text = "Review Attendance",
            Size = new Size(185, 34),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            CornerRadius = AppTheme.Radii.Button
        };
        btnAttendance.Click += (_, _) => NavigateRequested?.Invoke(this, "Attendance");

        var btnPayroll = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Open Payroll",
            Size = new Size(132, 34),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            Margin = new Padding(8, 0, 0, 0)
        };
        btnPayroll.Click += (_, _) => NavigateRequested?.Invoke(this, "Payroll");

        actionFlow.Controls.Add(btnAttendance);
        actionFlow.Controls.Add(btnPayroll);
        cycleLayout.Controls.Add(actionFlow, 0, 2);
        cycleLayout.SetColumnSpan(actionFlow, 2);

        payrollCard.BodyHost.Controls.Add(cycleLayout);

        row.Controls.Add(companyCard, 0, 0);
        row.Controls.Add(payrollCard, 1, 0);
        return row;
    }

    private SectionCard BuildRecentActivitySection()
    {
        var card = new SectionCard
        {
            Dock = DockStyle.Fill,
            Title = "Recent Attendance",
            Subtitle = "Latest imported fingerprint records",
            BorderThickness = 0f
        };

        var btnViewAll = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "View All →",
            Size = new Size(104, 32),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold)
        };
        btnViewAll.Click += (_, _) => NavigateRequested?.Invoke(this, "Attendance");
        card.SetHeaderAction(btnViewAll);

        var table = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        table.Columns =
        [
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Company", "COMPANY", AntdUI.ColumnAlign.Left) { Width = "22%", Ellipsis = true },
            new AntdUI.Column("Time", "DATE AND TIME", AntdUI.ColumnAlign.Left) { Width = "28%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "18%" }
        ];

        const int pageSize = 5;
        int currentPage = 1;
        int totalPages = Math.Max(1, (int)Math.Ceiling(_recentScans.Count / (double)pageSize));

        var pagination = new PaginationBar
        {
            Dock = DockStyle.Bottom,
            Padding = new Padding(0, 6, 0, 0),
            TotalPages = totalPages,
            CurrentPage = currentPage
        };

        void BindScans()
        {
            var pageRows = _recentScans.Skip((currentPage - 1) * pageSize).Take(pageSize).ToList();
            table.DataSource = pageRows.Select(s => new ScanTableRow
            {
                Employee = s.Name,
                Company = s.Company,
                Time = s.Time,
                Status = MctTableHelper.CreateStatusTag(s.Status)
            }).ToList();
            pagination.SetPageInfo(pageRows.Count, _recentScans.Count, currentPage, totalPages, "recent scans");
        }

        pagination.PageChanged += (_, page) =>
        {
            currentPage = page;
            BindScans();
        };

        BindScans();

        table.CellDoubleClick += (_, e) =>
        {
            if (e.Record is ScanTableRow row)
            {
                RowSummaryModal.Show(
                    FindForm(),
                    "Attendance Scan Summary",
                    null,
                    ("Employee", row.Employee),
                    ("Company", row.Company),
                    ("Clock In", row.Time),
                    ("Status", row.Status?.Text ?? "—"));
            }
        };

        card.BodyHost.Controls.Add(table);
        card.BodyHost.Controls.Add(pagination);
        return card;
    }

    private void PaintCompanyDistribution(Graphics g, Rectangle bounds)
    {
        if (bounds.Width <= 40 || bounds.Height <= 20)
        {
            return;
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        int rowHeight = Math.Max(28, (bounds.Height - 8) / _companyMetrics.Count);

        using var labelFont = AppTheme.Typography.CreateFont(10f, FontStyle.Bold);
        using var countFont = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular);
        using var labelBrush = new SolidBrush(AppTheme.Colors.TextPrimary);
        using var mutedBrush = new SolidBrush(AppTheme.Colors.TextSecondary);
        using var trackBrush = new SolidBrush(AppTheme.Colors.SurfaceMuted);

        for (int i = 0; i < _companyMetrics.Count; i++)
        {
            var m = _companyMetrics[i];
            int y = bounds.Y + 4 + i * rowHeight;

            g.DrawString(m.Company, labelFont, labelBrush, bounds.X, y);
            string countText = $"{m.StaffCount} staff";
            SizeF countSize = g.MeasureString(countText, countFont);
            g.DrawString(countText, countFont, mutedBrush, bounds.Right - countSize.Width, y);

            int barY = y + 20;
            int barWidth = Math.Max(40, bounds.Width - 4);
            var trackRect = new Rectangle(bounds.X, barY, barWidth, 8);
            using var trackPath = AppTheme.CreateRoundedRectPath(trackRect, 4);
            g.FillPath(trackBrush, trackPath);

            int fillWidth = Math.Max(12, (int)(barWidth * (m.StaffCount / (float)m.TotalStaff)));
            var fillRect = new Rectangle(bounds.X, barY, fillWidth, 8);
            using var fillPath = AppTheme.CreateRoundedRectPath(fillRect, 4);
            using var fillBrush = new SolidBrush(m.BarColor);
            g.FillPath(fillBrush, fillPath);
        }
    }

    private static void AddCycleRow(TableLayoutPanel layout, int row, string label, string value)
    {
        var lbl = new Label
        {
            Text = label,
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var val = new Label
        {
            Text = value,
            Font = AppTheme.Typography.BodyMedium(),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight
        };
        layout.Controls.Add(lbl, 0, row);
        layout.Controls.Add(val, 1, row);
    }
}
