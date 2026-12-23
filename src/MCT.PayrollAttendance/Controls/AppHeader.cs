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
    private readonly Panel _companySwitcherHost;
    private readonly Label _lblCompanyPrefix;
    private readonly ComboBox _cboActiveCompany;
    private readonly System.Windows.Forms.Timer _clockTimer;

    private IReadOnlyList<AssignedCompanyInfo> _companies = [];
    private bool _suppressCompanyEvent;

    public event EventHandler<long>? ActiveCompanySelected;

    public AppHeader()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Top;
        Height = 136;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Padding = new Padding(AppTheme.Spacing.PagePadding, 14, AppTheme.Spacing.PagePadding, 8);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var leftPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0)
        };
        leftPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        leftPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _lblPageTitle = new Label
        {
            Text = "Dashboard",
            Font = AppTheme.Typography.CreateFont(28f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.Primary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };

        _lblPageSubtitle = new Label
        {
            Text = "Workforce overview, attendance pulse, and payroll status.",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextMuted,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Margin = new Padding(2, 0, 0, 0)
        };

        leftPanel.Controls.Add(_lblPageTitle, 0, 0);
        leftPanel.Controls.Add(_lblPageSubtitle, 0, 1);

        _companySwitcherHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(8, 16, 8, 8),
            Visible = false
        };

        _lblCompanyPrefix = new Label
        {
            Text = "ACTIVE COMPANY",
            Font = AppTheme.Typography.CreateFont(8.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextSecondary,
            AutoSize = true,
            Location = new Point(8, 12)
        };

        _cboActiveCompany = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            BackColor = AppTheme.Colors.SurfaceMuted,
            FlatStyle = FlatStyle.Flat,
            Location = new Point(8, 32),
            Width = 220,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        _cboActiveCompany.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressCompanyEvent || _cboActiveCompany.SelectedIndex < 0 || _cboActiveCompany.SelectedIndex >= _companies.Count)
            {
                return;
            }

            long selectedId = _companies[_cboActiveCompany.SelectedIndex].CompanyId;
            ActiveCompanySelected?.Invoke(this, selectedId);
        };

        _companySwitcherHost.Controls.Add(_lblCompanyPrefix);
        _companySwitcherHost.Controls.Add(_cboActiveCompany);

        var rightPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0)
        };
        rightPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
        rightPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));

        _lblClock = new Label
        {
            Text = DateTime.Now.ToString("h:mm tt"),
            Font = AppTheme.Typography.ClockDisplay(),
            ForeColor = AppTheme.Colors.Primary,
            UseCompatibleTextRendering = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight
        };

        _lblDate = new Label
        {
            Text = DateTime.Now.ToString("dddd, MMMM d, yyyy"),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight
        };

        _lblSystem = new Label
        {
            Text = "MCT Payroll Management System",
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight
        };

        rightPanel.Controls.Add(_lblClock, 0, 0);
        rightPanel.Controls.Add(_lblDate, 0, 1);
        rightPanel.Controls.Add(_lblSystem, 0, 2);

        layout.Controls.Add(leftPanel, 0, 0);
        layout.Controls.Add(_companySwitcherHost, 1, 0);
        layout.Controls.Add(rightPanel, 2, 0);
        Controls.Add(layout);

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

    public void SetSessionUser(
        AuthenticatedUser? user,
        IReadOnlyList<AssignedCompanyInfo>? assignedCompanies = null,
        long? activeCompanyId = null)
    {
        if (user is null)
        {
            _lblSystem.Text = "MCT Payroll Management System";
            _companySwitcherHost.Visible = false;
            return;
        }

        if (user.IsAdmin)
        {
            _lblSystem.Text = $"{user.FullName} · System Admin";
            _companySwitcherHost.Visible = false;
            _companies = [];
            return;
        }

        var list = (assignedCompanies ?? user.AssignedCompanies ?? [])
            .DistinctBy(c => c.CompanyId)
            .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _companies = list;
        _companySwitcherHost.Visible = list.Count > 0;

        _suppressCompanyEvent = true;
        try
        {
            _cboActiveCompany.Items.Clear();
            int selectedIndex = 0;
            for (int i = 0; i < list.Count; i++)
            {
                _cboActiveCompany.Items.Add(list[i].CompanyName);
                if (activeCompanyId.HasValue && list[i].CompanyId == activeCompanyId.Value)
                {
                    selectedIndex = i;
                }
            }

            if (_cboActiveCompany.Items.Count > 0)
            {
                _cboActiveCompany.SelectedIndex = selectedIndex;
            }
        }
        finally
        {
            _suppressCompanyEvent = false;
        }

        string activeName = list.FirstOrDefault(c => c.CompanyId == activeCompanyId)?.CompanyName
            ?? list.FirstOrDefault()?.CompanyName
            ?? "No Active Company";
        _lblSystem.Text = $"{user.FullName} · Supervisor ({activeName})";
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
