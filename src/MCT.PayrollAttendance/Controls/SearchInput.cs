using System.ComponentModel;
using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Controls;

/// <summary>
/// Reusable rounded search input powered by AntdUI.Input with leading search icon and clear button.
/// </summary>
public class SearchInput : UserControl
{
    private readonly AntdUI.Input _input;

    public event EventHandler? SearchTextChanged;

    public SearchInput()
    {
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        Size = new Size(480, 40);
        MinimumSize = new Size(180, 40);

        _input = new AntdUI.Input
        {
            Dock = DockStyle.Fill,
            Radius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderInput,
            BorderHover = AppTheme.Colors.PrimarySolid,
            BorderActive = AppTheme.Colors.PrimaryFocus,
            BorderWidth = 1f,
            WaveSize = 0,
            AllowClear = true,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextPrimary,
            PlaceholderText = "Search...",
            PlaceholderColor = AppTheme.Colors.TextPlaceholder,
            PrefixFore = AppTheme.Colors.TextPlaceholder,
            PrefixSvg = "<svg viewBox=\"0 0 24 24\"><path d=\"M15.5 14h-.79l-.28-.27A6.47 6.47 0 0 0 16 9.5 6.5 6.5 0 1 0 9.5 16c1.61 0 3.09-.59 4.23-1.57l.27.28v.79l5 4.99L20.49 19l-4.99-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z\"/></svg>"
        };

        _input.TextChanged += (_, _) => SearchTextChanged?.Invoke(this, EventArgs.Empty);
        Controls.Add(_input);
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string PlaceholderText
    {
        get => _input.PlaceholderText ?? string.Empty;
        set => _input.PlaceholderText = value;
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public new string Text
    {
        get => _input.Text ?? string.Empty;
        set => _input.Text = value;
    }

    public void Clear() => _input.Clear();
}
