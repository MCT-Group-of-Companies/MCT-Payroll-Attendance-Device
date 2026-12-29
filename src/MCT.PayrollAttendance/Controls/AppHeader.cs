using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Data.Repositories;

namespace MCT.PayrollAttendance.Controls;

/// <summary>
/// DPI-safe top page header using TableLayoutPanel with left-aligned title/subtitle,
/// Supervisor Active Company Switcher (hidden for Admins), and right-aligned live clock/date.
/// </summary>
public class AppHeader : UserControl
{
    private readonly Label _lblPageTitle;
    private readonly Label _lblPageSubtitle;
    private readonly Label _lblClock;
    private readonly Label _lblDate;
    private readonly Label _lblSystem;
    private readonly TableLayoutPanel _layout;
    private readonly System.Windows.Forms.Timer _clockTimer;
    private readonly Label _lblUpdated;
    private readonly AppButton _btnRefresh;

    public event EventHandler? RefreshRequested;

    public AppHeader()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Top;
        Height = 156;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Padding = new Padding(AppTheme.Spacing.PagePadding, 12, AppTheme.Spacing.PagePadding, 10);

        _layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 348f));
        _layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var leftPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0, 0, 12, 0)
        };
        leftPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        leftPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
        leftPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));

        _lblPageTitle = new Label
        {
            Text = "Dashboard",
            Font = AppTheme.Typography.CreateFont(26f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.Primary,
            UseCompatibleTextRendering = true,
            AutoSize = false,
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0)
        };

        _lblPageSubtitle = new Label
        {
            Text = "Workforce overview, attendance pulse, and payroll status.",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextMuted,
            UseCompatibleTextRendering = true,
            AutoSize = false,
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.TopLeft,
            Margin = new Padding(2, 0, 0, 0)
        };

        leftPanel.Controls.Add(_lblPageTitle, 0, 0);
        leftPanel.Controls.Add(_lblPageSubtitle, 0, 1);

        var rightPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0)
        };
        rightPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 23f));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 25f));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _lblClock = new Label
        {
            Text = DateTime.Now.ToString("h:mm tt"),
            Font = AppTheme.Typography.ClockDisplay(),
            ForeColor = AppTheme.Colors.Primary,
            UseCompatibleTextRendering = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(0)
        };

        _lblDate = new Label
        {
            Text = DateTime.Now.ToString("dddd, MMMM d, yyyy"),
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(0)
        };

        _lblSystem = new Label
        {
            Text = "MCT Payroll Management System",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = false,
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(0)
        };

        rightPanel.Controls.Add(_lblClock, 0, 0);
        rightPanel.Controls.Add(_lblDate, 0, 1);
        rightPanel.Controls.Add(_lblSystem, 0, 2);

        _btnRefresh = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            LeadingIcon = AppButtonIcon.Refresh,
            Text = "Refresh",
            Size = new Size(112, 34),
            CornerRadius = AppTheme.Radii.Input,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            Margin = new Padding(10, 2, 2, 2),
            Visible = false
        };
        _btnRefresh.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);
        _lblUpdated = new Label
        {
            AutoSize = true,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            Margin = new Padding(0, 9, 0, 0)
        };
        var refreshRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 2, 2, 2),
            Margin = new Padding(0)
        };
        refreshRow.Controls.Add(_btnRefresh);
        refreshRow.Controls.Add(_lblUpdated);
        rightPanel.Controls.Add(refreshRow, 0, 3);

        _layout.Controls.Add(leftPanel, 0, 0);
        _layout.Controls.Add(rightPanel, 1, 0);
        Controls.Add(_layout);

        _clockTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _clockTimer.Tick += (_, _) =>
        {
            string t = DateTime.Now.ToString("h:mm tt");
            if (_lblClock.Text != t) _lblClock.Text = t;
            string d = DateTime.Now.ToString("dddd, MMMM d, yyyy");
            if (_lblDate.Text != d) _lblDate.Text = d;
        };
        _clockTimer.Start();
    }

    public void SetHeader(string title, string subtitle)
    {
        _lblPageTitle.Text = title;
        _lblPageSubtitle.Text = subtitle;
    }

    /// <summary>A null status hides the Refresh button, for screens that cannot reload.</summary>
    public void SetRefreshStatus(string? status, bool busy = false)
    {
        _lblUpdated.Text = status ?? string.Empty;
        _btnRefresh.Visible = status is not null;
        _btnRefresh.Enabled = !busy;
    }

    public void SetSessionUser(
        AuthenticatedUser? user,
        IReadOnlyList<AssignedCompanyInfo>? assignedCompanies = null,
        long? activeCompanyId = null)
    {
        if (user is null)
        {
            _lblSystem.Text = "MCT Payroll Management System";
            return;
        }

        _lblSystem.Text = user.IsAdmin
            ? $"{user.FullName} · System Admin"
            : $"{user.FullName} · Supervisor";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clockTimer.Stop();
            _clockTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
