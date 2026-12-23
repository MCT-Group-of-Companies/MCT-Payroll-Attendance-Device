using System.ComponentModel;
using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Controls;

/// <summary>
/// Reusable centered empty-state feedback control for zero-result searches and empty tables.
/// </summary>
public class EmptyState : UserControl
{
    private readonly Label _lblTitle;
    private readonly Label _lblDescription;
    private readonly AppButton _btnAction;

    public event EventHandler? ActionClicked;

    public EmptyState()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Fill;
        BackColor = AppTheme.Colors.SurfaceWhite;

        var centerStack = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Color.Transparent
        };
        centerStack.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 420f));
        centerStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        centerStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        centerStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        centerStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var iconCanvas = new Panel
        {
            Size = new Size(420, 64),
            BackColor = Color.Transparent
        };
        iconCanvas.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var circle = new Rectangle(182, 4, 56, 56);
            using var bgBrush = new SolidBrush(AppTheme.Colors.SurfaceMuted);
            e.Graphics.FillEllipse(bgBrush, circle);

            using var pen = new Pen(AppTheme.Colors.TextMuted, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            e.Graphics.DrawEllipse(pen, 199, 20, 16, 16);
            e.Graphics.DrawLine(pen, 212, 33, 220, 41);
        };

        _lblTitle = new Label
        {
            Text = "No matching records",
            Font = AppTheme.Typography.Heading(),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            AutoSize = false,
            Size = new Size(420, 34),
            TextAlign = ContentAlignment.MiddleCenter
        };

        _lblDescription = new Label
        {
            Text = "Try adjusting your search query or company filter.",
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextMuted,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            MinimumSize = new Size(420, 34),
            MaximumSize = new Size(420, 0),
            Padding = new Padding(8, 2, 8, 12),
            TextAlign = ContentAlignment.TopCenter
        };

        var btnHost = new Panel
        {
            Size = new Size(420, 46),
            BackColor = Color.Transparent
        };
        _btnAction = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Reset filters",
            Size = new Size(140, 36),
            Location = new Point(140, 4)
        };
        _btnAction.Click += (_, _) => ActionClicked?.Invoke(this, EventArgs.Empty);
        btnHost.Controls.Add(_btnAction);

        centerStack.Controls.Add(iconCanvas, 0, 0);
        centerStack.Controls.Add(_lblTitle, 0, 1);
        centerStack.Controls.Add(_lblDescription, 0, 2);
        centerStack.Controls.Add(btnHost, 0, 3);

        Controls.Add(centerStack);
        Resize += (_, _) =>
        {
            centerStack.Location = new Point(
                Math.Max(0, (Width - centerStack.Width) / 2),
                Math.Max(0, (Height - centerStack.Height) / 2));
        };
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string Title
    {
        get => _lblTitle.Text;
        set => _lblTitle.Text = value;
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string Description
    {
        get => _lblDescription.Text;
        set => _lblDescription.Text = value;
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public string ActionText
    {
        get => _btnAction.Text;
        set
        {
            _btnAction.Text = value;
            _btnAction.Visible = !string.IsNullOrWhiteSpace(value);
        }
    }
}
