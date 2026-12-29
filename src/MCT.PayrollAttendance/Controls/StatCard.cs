using System.ComponentModel;
using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Controls;

public enum StatCardIcon
{
    Employees,
    Present,
    Alert,
    Payroll
}

/// <summary>
/// Dashboard KPI card built on AntdUI.Panel displaying metric title, primary value, subtitle/trend, and SVG icon badge.
/// </summary>
public class StatCard : AntdUI.Panel
{
    /// <summary>
    /// A cut off amount or date looks like a real one, so the text is drawn smaller until all of it fits. The size is chosen
    /// while drawing, because changing the Font property during a layout moves the other parts of the card.
    /// </summary>
    internal sealed class ValueLabel : Label
    {
        private static readonly Font[] Fonts =
            [.. new[] { 24f, 22f, 20f, 18f, 16f, 14f, 12f, 11f, 10f, 9f }.Select(size => AppTheme.Typography.CreateFont(size, FontStyle.Bold))];

        private static readonly StringFormat OneLine = new(StringFormatFlags.NoWrap)
        {
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter
        };

        public ValueLabel() => Font = Fonts[0];

        internal static float WidthOf(Graphics graphics, string text, Font font) =>
            graphics.MeasureString(text, font, PointF.Empty, OneLine).Width;

        internal Font FittingFont(Graphics graphics) =>
            Fonts.FirstOrDefault(font => WidthOf(graphics, Text, font) <= ClientSize.Width) ?? Fonts[^1];

        protected override void OnPaint(PaintEventArgs e)
        {
            using var brush = new SolidBrush(ForeColor);
            e.Graphics.DrawString(Text, FittingFont(e.Graphics), brush, ClientRectangle, OneLine);
        }
    }

    private readonly Label _lblTitle;
    private readonly ValueLabel _lblValue;
    private readonly Label _lblSubtext;
    private readonly AntdUI.Button _iconBadge;
    private StatCardIcon _icon = StatCardIcon.Employees;
    private Color _accentColor = AppTheme.Colors.PrimarySolid;

    public StatCard()
    {
        Radius = AppTheme.Radii.Card;
        BorderColor = AppTheme.Colors.BorderDefault;
        BorderWidth = 1f;
        Back = AppTheme.Colors.SurfaceWhite;
        Padding = new Padding(AppTheme.Spacing.CardPadding, 14, AppTheme.Spacing.CardPadding, 14);
        Size = new Size(260, 134);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = Color.Transparent
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _lblTitle = new Label
        {
            Text = "Metric Title",
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };

        _lblValue = new ValueLabel
        {
            Text = "0",
            ForeColor = AppTheme.Colors.TextDark,
            UseMnemonic = false,
            Dock = DockStyle.Fill
        };

        _lblSubtext = new Label
        {
            Text = "Updated just now",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextMuted,
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };

        _iconBadge = new AntdUI.Button
        {
            Size = new Size(44, 44),
            WaveSize = 0,
            Radius = 10,
            IconSize = new Size(22, 22),
            BackColor = AppTheme.Colors.SurfaceWhite,
            DefaultBack = Color.FromArgb(24, _accentColor),
            BackHover = Color.FromArgb(24, _accentColor),
            BackActive = Color.FromArgb(24, _accentColor),
            ForeColor = _accentColor,
            BorderWidth = 0f,
            IconSvg = ResolveIconSvg(_icon),
            Cursor = Cursors.Default,
            Margin = new Padding(4, 2, 0, 0)
        };

        layout.Controls.Add(_lblTitle, 0, 0);
        layout.Controls.Add(_iconBadge, 1, 0);
        layout.SetRowSpan(_iconBadge, 2);
        layout.Controls.Add(_lblValue, 0, 1);
        layout.Controls.Add(_lblSubtext, 0, 2);
        layout.SetColumnSpan(_lblSubtext, 2);

        Controls.Add(layout);
    }

    [Category("Data")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string Title
    {
        get => _lblTitle.Text;
        set => _lblTitle.Text = value;
    }

    [Category("Data")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string Value
    {
        get => _lblValue.Text;
        set => _lblValue.Text = value;
    }

    [Category("Data")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string Subtext
    {
        get => _lblSubtext.Text;
        set => _lblSubtext.Text = value;
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public StatCardIcon Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            _iconBadge.IconSvg = ResolveIconSvg(value);
        }
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public Color AccentColor
    {
        get => _accentColor;
        set
        {
            _accentColor = value;
            _iconBadge.DefaultBack = Color.FromArgb(24, value);
            _iconBadge.ForeColor = value;
        }
    }

    private static string ResolveIconSvg(StatCardIcon icon) => icon switch
    {
        StatCardIcon.Employees => "<svg viewBox=\"0 0 24 24\"><path d=\"M12 12c2.7 0 4.5-1.8 4.5-4.5S14.7 3 12 3 7.5 4.8 7.5 7.5 9.3 12 12 12zm0 2c-3.5 0-8 1.8-8 5v2h16v-2c0-3.2-4.5-5-8-5z\"/></svg>",
        StatCardIcon.Present => "<svg viewBox=\"0 0 24 24\"><path d=\"M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2zm-1.2 14.2L6.5 12l1.4-1.4 2.9 2.9 5.3-5.3 1.4 1.4-6.7 6.6z\"/></svg>",
        StatCardIcon.Alert => "<svg viewBox=\"0 0 24 24\"><path d=\"M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2zm1 15h-2v-2h2v2zm0-4h-2V7h2v6z\"/></svg>",
        _ => "<svg viewBox=\"0 0 24 24\"><path d=\"M20 4H4a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V6a2 2 0 0 0-2-2zm0 14H4v-6h16v6zm0-10H4V6h16v2z\"/></svg>"
    };
}
