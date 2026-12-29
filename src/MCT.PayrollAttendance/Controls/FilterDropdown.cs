using System.ComponentModel;
using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Controls;

/// <summary>
/// Modern flat ToolStrip renderer replacing the default Windows gray/blue ContextMenuStrip look.
/// </summary>
public sealed class MctMenuRenderer : ToolStripProfessionalRenderer
{
    public MctMenuRenderer() : base(new MctColorTable())
    {
        RoundedEdges = true;
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextFont = AppTheme.Typography.Body();
        e.TextColor = e.Item.Enabled ? AppTheme.Colors.TextPrimary : AppTheme.Colors.TextMuted;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var rect = new Rectangle(4, 2, e.Item.Width - 8, e.Item.Height - 4);
        if (e.Item.Selected)
        {
            using var brush = new SolidBrush(AppTheme.Colors.SurfaceInput);
            using var path = AppTheme.CreateRoundedRectPath(rect, 6);
            e.Graphics.FillPath(brush, path);
        }
        else
        {
            using var brush = new SolidBrush(AppTheme.Colors.SurfaceWhite);
            e.Graphics.FillRectangle(brush, e.Item.ContentRectangle);
        }
    }

    private sealed class MctColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => AppTheme.Colors.SurfaceWhite;
        public override Color MenuBorder => AppTheme.Colors.BorderDefault;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => AppTheme.Colors.SurfaceInput;
        public override Color ImageMarginGradientBegin => AppTheme.Colors.SurfaceWhite;
        public override Color ImageMarginGradientMiddle => AppTheme.Colors.SurfaceWhite;
        public override Color ImageMarginGradientEnd => AppTheme.Colors.SurfaceWhite;
    }
}

/// <summary>
/// Reusable dropdown filter powered by AntdUI.Select with MCT brand styling.
/// </summary>
public class FilterDropdown : UserControl
{
    private readonly AntdUI.Select _select;
    private string _selectedItem = "All Companies";
    private string[] _items = [];
    private bool _suppressEvent;

    public event EventHandler<string>? SelectedItemChanged;

    public FilterDropdown()
    {
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        Size = new Size(172, 40);
        MinimumSize = new Size(120, 34);
        MaximumSize = new Size(600, 44);

        _select = new AntdUI.Select
        {
            Dock = DockStyle.Fill,
            Radius = AppTheme.Radii.InputLarge,
            BorderWidth = 1f,
            BorderColor = AppTheme.Colors.BorderInput,
            BorderHover = AppTheme.Colors.PrimarySolid,
            BorderActive = AppTheme.Colors.PrimaryFocus,
            BackColor = AppTheme.Colors.SurfaceWhite,
            ForeColor = AppTheme.Colors.TextDark,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            WaveSize = 0,
            ListAutoWidth = true,
            DropDownRadius = 10
        };

        _select.SelectedValueChanged += (_, e) =>
        {
            if (_suppressEvent)
            {
                return;
            }

            if (e.Value?.ToString() is { } val && !string.IsNullOrEmpty(val))
            {
                _selectedItem = val;
                SelectedItemChanged?.Invoke(this, val);
            }
        };

        Controls.Add(_select);
    }

    [Category("Data")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string SelectedItem
    {
        get => _selectedItem;
        set
        {
            _selectedItem = value;
            _suppressEvent = true;
            _select.SelectedValue = value;
            _suppressEvent = false;
        }
    }

    /// <summary>Overrides the dropdown text size for filter bars that need larger, more readable labels.</summary>
    public void SetFontSize(float size)
    {
        _select.Font = AppTheme.Typography.CreateFont(size, FontStyle.Bold);
    }

    /// <summary>What a screen reader says for this dropdown. The inner control is the one that gets the focus.</summary>
    public void SetAccessibleName(string name)
    {
        AccessibleName = name;
        _select.AccessibleName = name;
    }

    public void SetItems(IEnumerable<string> items, string? defaultSelection = null)
    {
        _items = items.ToArray();
        _suppressEvent = true;
        _select.Items.Clear();
        foreach (string item in _items)
        {
            _select.Items.Add(item);
        }

        string initial = defaultSelection ?? (_items.Length > 0 ? _items[0] : string.Empty);
        _selectedItem = initial;
        if (!string.IsNullOrEmpty(initial))
        {
            _select.SelectedValue = initial;
        }
        _suppressEvent = false;
    }

    /// <summary>
    /// Creates a Supervisor Active Company dropdown sized to fit the longest assigned company name without clipping.
    /// Returns null for non-supervisors or when no companies are assigned.
    /// </summary>
    public static FilterDropdown? CreateSupervisorCompanyFilter(Control ownerControl, int height = 40)
    {
        if (!AppSession.IsSupervisor || AppSession.AssignedCompanies.Count == 0)
        {
            return null;
        }

        var companies = AppSession.AssignedCompanies
            .DistinctBy(c => c.CompanyId)
            .OrderBy(c => c.CompanyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold);
        int maxTextWidth = companies
            .Select(c => TextRenderer.MeasureText(c.CompanyName, font).Width)
            .DefaultIfEmpty(160)
            .Max();

        int width = Math.Clamp(maxTextWidth + 56, 220, 440);
        string? activeName = companies.FirstOrDefault(c => c.CompanyId == AppSession.ActiveCompanyId)?.CompanyName
            ?? companies[0].CompanyName;

        var dropdown = new FilterDropdown
        {
            Size = new Size(width, height),
            Margin = new Padding(0, 0, 10, 0)
        };
        dropdown.SetFontSize(10.5f);
        dropdown.SetItems(companies.Select(c => c.CompanyName).ToArray(), activeName);
        dropdown.SelectedItemChanged += (_, selectedName) =>
        {
            var match = companies.FirstOrDefault(c => c.CompanyName.Equals(selectedName, StringComparison.OrdinalIgnoreCase));
            if (match is not null && ownerControl.FindForm() is Forms.MainForm mainForm)
            {
                mainForm.SelectActiveCompany(match.CompanyId);
            }
        };

        return dropdown;
    }
}
