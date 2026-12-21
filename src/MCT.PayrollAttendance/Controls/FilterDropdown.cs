using System.ComponentModel;
using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;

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
        MinimumSize = new Size(132, 40);
        MaximumSize = new Size(320, 40);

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
}
