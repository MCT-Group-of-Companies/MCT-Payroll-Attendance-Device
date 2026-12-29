using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>Standard modal sizes so dialogs across the app feel uniform and stay easy to read.</summary>
public enum ModalSize
{
    /// <summary>Confirmations and short prompts (520 x 340).</summary>
    Small,
    /// <summary>Short forms and status messages (640 x 560).</summary>
    Medium,
    /// <summary>Detail views and full forms, matching Employee Details (800 x 820).</summary>
    Large
}

/// <summary>
/// Unified borderless modal dialog providing a consistent header, body host, footer, blurred backdrop, Esc-to-close, and 1px border.
/// </summary>
public class BaseModalForm : Form
{
    private Form? _backdropForm;
    private Bitmap? _blurredBitmap;
    private Panel? _unifiedHeader;
    private Panel? _unifiedFooter;
    private int _cornerRadius = AppTheme.Radii.Modal;

    public BaseModalForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ShowInTaskbar = false;
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceModal;
        KeyPreview = true;
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int CornerRadius
    {
        get => _cornerRadius;
        set
        {
            _cornerRadius = Math.Max(0, value);
            UpdateModalRegion();
            Invalidate(true);
        }
    }

    public static Size GetStandardSize(ModalSize size) => size switch
    {
        ModalSize.Small => new Size(520, 340),
        ModalSize.Medium => new Size(640, 560),
        _ => new Size(800, 820)
    };

    /// <summary>
    /// Snaps the dialog to a standard width so dialogs line up across the app. Height follows the
    /// dialog's own content (capped at the standard height unless the content needs more), so short
    /// dialogs don't end up with large empty areas. Wide tables keep their larger width.
    /// </summary>
    protected void ApplyModalSize(ModalSize size)
    {
        Size standard = GetStandardSize(size);
        Size = new Size(Math.Max(standard.Width, Width), Height);
        MinimumSize = Size;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateModalRegion();
    }

    private void UpdateModalRegion()
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        if (_cornerRadius <= 0)
        {
            Region = null;
            return;
        }

        using var path = AppTheme.CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), _cornerRadius);
        var oldRegion = Region;
        Region = new Region(path);
        oldRegion?.Dispose();
    }

    protected Panel BuildUnifiedHeader(string title, bool asBadge = false)
    {
        if (_unifiedHeader is not null)
        {
            return _unifiedHeader;
        }

        _unifiedHeader = new Panel
        {
            Dock = DockStyle.Top,
            Height = 64,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 0, 18, 0)
        };
        _unifiedHeader.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var dividerPen = new Pen(AppTheme.Colors.BorderModal, 1f);
            e.Graphics.DrawLine(dividerPen, 0, _unifiedHeader.Height - 1, _unifiedHeader.Width, _unifiedHeader.Height - 1);

            if (_cornerRadius > 0)
            {
                int d = _cornerRadius * 2;
                using var borderPen = new Pen(AppTheme.Colors.BorderModal, 1f);
                e.Graphics.DrawArc(borderPen, 0, 0, d, d, 180, 90);
                e.Graphics.DrawLine(borderPen, _cornerRadius, 0, _unifiedHeader.Width - 1 - _cornerRadius, 0);
                e.Graphics.DrawArc(borderPen, _unifiedHeader.Width - 1 - d, 0, d, d, 270, 90);
                e.Graphics.DrawLine(borderPen, 0, _cornerRadius, 0, _unifiedHeader.Height);
                e.Graphics.DrawLine(borderPen, _unifiedHeader.Width - 1, _cornerRadius, _unifiedHeader.Width - 1, _unifiedHeader.Height);
            }
        };

        if (asBadge)
        {
            _unifiedHeader.Controls.Add(new Label
            {
                Text = title.ToUpperInvariant(),
                Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(117, 115, 140),
                UseCompatibleTextRendering = true,
                AutoSize = true,
                Location = new Point(24, 21)
            });
        }
        else
        {
            _unifiedHeader.Controls.Add(new Label
            {
                Text = title,
                Font = AppTheme.Typography.CreateFont(16f, FontStyle.Bold),
                ForeColor = AppTheme.Colors.Primary,
                UseCompatibleTextRendering = true,
                AutoSize = true,
                Location = new Point(24, 17)
            });
        }

        var btnClose = new AntdUI.Button
        {
            Size = new Size(36, 36),
            WaveSize = 0,
            Radius = 8,
            BackColor = AppTheme.Colors.SurfaceModal,
            DefaultBack = AppTheme.Colors.SurfaceWhite,
            BackHover = AppTheme.Colors.SurfaceMuted,
            BackActive = AppTheme.Colors.BorderDefault,
            DefaultBorderColor = AppTheme.Colors.BorderModal,
            BorderWidth = 1f,
            ForeColor = AppTheme.Colors.TextSecondary,
            IconSvg = "<svg viewBox=\"0 0 24 24\"><path d=\"M18.3 5.71a1 1 0 0 0-1.41 0L12 10.59 7.11 5.7A1 1 0 0 0 5.7 7.11L10.59 12 5.7 16.89a1 1 0 1 0 1.41 1.41L12 13.41l4.89 4.89a1 1 0 0 0 1.41-1.41L13.41 12l4.89-4.89a1 1 0 0 0 0-1.4z\"/></svg>",
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(_unifiedHeader.Width - 54, 14)
        };
        btnClose.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        _unifiedHeader.Controls.Add(btnClose);
        _unifiedHeader.Resize += (_, _) => btnClose.Location = new Point(_unifiedHeader.Width - 54, 14);

        return _unifiedHeader;
    }

    protected Panel BuildUnifiedFooter(params Control[] actions)
    {
        _unifiedFooter = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 88,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(32, 20, 32, 24)
        };
        _unifiedFooter.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var dividerPen = new Pen(AppTheme.Colors.BorderModal, 1f);
            e.Graphics.DrawLine(dividerPen, 0, 0, _unifiedFooter.Width, 0);

            if (_cornerRadius > 0)
            {
                int d = _cornerRadius * 2;
                int h = _unifiedFooter.Height - 1;
                using var borderPen = new Pen(AppTheme.Colors.BorderModal, 1f);
                e.Graphics.DrawArc(borderPen, 0, h - d, d, d, 90, 90);
                e.Graphics.DrawLine(borderPen, _cornerRadius, h, _unifiedFooter.Width - 1 - _cornerRadius, h);
                e.Graphics.DrawArc(borderPen, _unifiedFooter.Width - 1 - d, h - d, d, d, 0, 90);
                e.Graphics.DrawLine(borderPen, 0, 0, 0, h - _cornerRadius);
                e.Graphics.DrawLine(borderPen, _unifiedFooter.Width - 1, 0, _unifiedFooter.Width - 1, h - _cornerRadius);
            }
        };

        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };
        foreach (var act in actions)
        {
            flow.Controls.Add(act);
        }

        _unifiedFooter.Controls.Add(flow);
        _unifiedFooter.Layout += (_, _) =>
        {
            flow.Location = new Point(
                Math.Max(16, (_unifiedFooter.Width - flow.Width) / 2),
                Math.Max(10, (_unifiedFooter.Height - flow.Height) / 2));
        };

        return _unifiedFooter;
    }

    public new DialogResult ShowDialog() => ShowDialog(Form.ActiveForm);

    public new DialogResult ShowDialog(IWin32Window? owner)
    {
        Form? ownerForm = owner as Form ?? (owner as Control)?.FindForm() ?? Form.ActiveForm;
        if (ownerForm is null || ownerForm.IsDisposed || !ownerForm.Visible || ownerForm == this)
        {
            return base.ShowDialog(owner);
        }

        ShowBlurredBackdrop(ownerForm);
        bool prevEnabled = ownerForm.Enabled;
        try
        {
            ownerForm.Enabled = false;
            return base.ShowDialog(_backdropForm ?? (IWin32Window)ownerForm);
        }
        finally
        {
            ownerForm.Enabled = prevEnabled;
            CloseBlurredBackdrop();
            if (!ownerForm.IsDisposed && ownerForm.Visible)
            {
                ownerForm.Activate();
            }
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CloseBlurredBackdrop();
        }
        base.Dispose(disposing);
    }

    private void ShowBlurredBackdrop(Form ownerForm)
    {
        if (ownerForm.ClientSize.Width <= 0 || ownerForm.ClientSize.Height <= 0)
        {
            return;
        }

        Rectangle screenBounds = ownerForm.RectangleToScreen(ownerForm.ClientRectangle);
        _blurredBitmap = CaptureAndBlur(screenBounds);

        _backdropForm = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false,
            Bounds = screenBounds,
            BackgroundImage = _blurredBitmap,
            BackgroundImageLayout = ImageLayout.Stretch
        };
        _backdropForm.Show(ownerForm);
    }

    private void CloseBlurredBackdrop()
    {
        var backdrop = _backdropForm;
        _backdropForm = null;
        if (backdrop is not null && !backdrop.IsDisposed)
        {
            backdrop.Close();
            backdrop.Dispose();
        }

        var bmp = _blurredBitmap;
        _blurredBitmap = null;
        bmp?.Dispose();
    }

    private static Bitmap CaptureAndBlur(Rectangle screenBounds)
    {
        using var raw = new Bitmap(screenBounds.Width, screenBounds.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(raw))
        {
            g.CopyFromScreen(screenBounds.Location, Point.Empty, screenBounds.Size);
        }

        int smallW = Math.Max(16, screenBounds.Width / 10);
        int smallH = Math.Max(16, screenBounds.Height / 10);

        using var small = new Bitmap(smallW, smallH, PixelFormat.Format32bppPArgb);
        using (var g1 = Graphics.FromImage(small))
        {
            g1.InterpolationMode = InterpolationMode.Bilinear;
            g1.DrawImage(raw, new Rectangle(0, 0, smallW, smallH));
        }

        var result = new Bitmap(screenBounds.Width, screenBounds.Height, PixelFormat.Format32bppPArgb);
        using (var gOut = Graphics.FromImage(result))
        {
            gOut.InterpolationMode = InterpolationMode.Bilinear;
            gOut.DrawImage(small, new Rectangle(0, 0, screenBounds.Width, screenBounds.Height));
            using var dimBrush = new SolidBrush(Color.FromArgb(75, 15, 23, 42));
            gOut.FillRectangle(dimBrush, 0, 0, screenBounds.Width, screenBounds.Height);
        }

        return result;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(AppTheme.Colors.BorderModal, 1f);
        if (_cornerRadius > 0)
        {
            using var path = AppTheme.CreateRoundedRectPath(new Rectangle(0, 0, Width - 1, Height - 1), _cornerRadius);
            e.Graphics.DrawPath(pen, path);
        }
        else
        {
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }
}
