using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using MCT.PayrollAttendance.Configuration;

namespace MCT.PayrollAttendance.Controls;

public enum AppButtonVariant
{
    PrimaryPill,
    PrimaryStandard,
    LoginPrimary,
    CompactAction,
    SecondaryOutline,
    Danger,
    PaginationNav,
    IconClose
}

public enum AppButtonIcon
{
    None,
    Import,
    Export,
    Refresh
}

/// <summary>
/// Custom-painted rounded button implementing all MCT Payroll Attendance button variants.
/// </summary>
public class AppButton : Button
{
    private AppButtonVariant _variant = AppButtonVariant.PrimaryStandard;
    private int _cornerRadius = AppTheme.Radii.Button;
    private bool _isHovered;
    private bool _isPressed;

    public AppButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        Size = new Size(140, 44);
        Font = AppTheme.Typography.SubHeading();
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
    }

    protected override bool ShowFocusCues => false;

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public AppButtonVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            ApplyVariantDefaults();
            Invalidate();
        }
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public int CornerRadius
    {
        get => _cornerRadius;
        set { _cornerRadius = Math.Max(0, value); Invalidate(); }
    }

    private void ApplyVariantDefaults()
    {
        switch (_variant)
        {
            case AppButtonVariant.PrimaryPill:
                _cornerRadius = AppTheme.Radii.Pill;
                Height = 55;
                break;
            case AppButtonVariant.PrimaryStandard:
                _cornerRadius = AppTheme.Radii.Button;
                Height = 44;
                break;
            case AppButtonVariant.LoginPrimary:
                _cornerRadius = AppTheme.Radii.Button;
                Height = 49;
                break;
            case AppButtonVariant.CompactAction:
                _cornerRadius = AppTheme.Radii.Button;
                Height = 40;
                break;
            case AppButtonVariant.SecondaryOutline:
                _cornerRadius = AppTheme.Radii.Button;
                Height = 44;
                break;
            case AppButtonVariant.Danger:
                _cornerRadius = AppTheme.Radii.Button;
                Height = 42;
                break;
            case AppButtonVariant.PaginationNav:
                _cornerRadius = 12;
                Size = new Size(34, 29);
                break;
            case AppButtonVariant.IconClose:
                _cornerRadius = AppTheme.Radii.Button;
                Size = new Size(36, 36);
                Text = "×";
                break;
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _isHovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _isHovered = false;
        _isPressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        base.OnMouseDown(mevent);
        if (mevent.Button == MouseButtons.Left)
        {
            _isPressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);
        _isPressed = false;
        Invalidate();
    }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public Color? CanvasBackColor { get; set; }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public bool ShowDropdownChevron { get; set; }

    [Category("Appearance")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
    public AppButtonIcon LeadingIcon { get; set; } = AppButtonIcon.None;

    protected override void OnPaint(PaintEventArgs pevent)
    {
        pevent.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (CanvasBackColor.HasValue || BackColor != Color.Transparent || Parent is not RoundedPanel { UseBrandGradient: true })
        {
            pevent.Graphics.Clear(ResolveOpaqueParentColor());
        }

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        (Color bg, Color border, Color fg) = ResolvePalette();
        float borderWidth = _variant == AppButtonVariant.PaginationNav ? 2f : 1f;
        if (borderWidth > 1f)
        {
            rect.Inflate(-1, -1);
        }

        using var path = AppTheme.CreateRoundedRectPath(rect, _cornerRadius);
        using var fillBrush = new SolidBrush(bg);
        pevent.Graphics.FillPath(fillBrush, path);

        if (border.A > 0)
        {
            using var pen = new Pen(border, borderWidth);
            pevent.Graphics.DrawPath(pen, path);
        }

        using var textBrush = new SolidBrush(fg);
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            HotkeyPrefix = HotkeyPrefix.None
        };
        pevent.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var contentRect = ShowDropdownChevron
            ? new Rectangle(rect.X + 8, rect.Y, Math.Max(20, rect.Width - 28), rect.Height)
            : rect;

        if (LeadingIcon != AppButtonIcon.None)
        {
            const int iconSize = 14;
            const int iconGap = 7;
            var measured = pevent.Graphics.MeasureString(Text, Font, contentRect.Width, sf);
            int textW = (int)Math.Ceiling(measured.Width);
            int totalW = Math.Min(contentRect.Width - 8, iconSize + iconGap + textW);
            int startX = Math.Max(contentRect.X + 10, contentRect.X + (contentRect.Width - totalW) / 2);
            int iconY = contentRect.Y + (contentRect.Height - iconSize) / 2;

            DrawLeadingIcon(pevent.Graphics, LeadingIcon, startX, iconY, fg);

            var textRect = new Rectangle(
                startX + iconSize + iconGap,
                contentRect.Y,
                Math.Max(20, contentRect.Right - (startX + iconSize + iconGap) - 4),
                contentRect.Height);
            using var leftSf = new StringFormat
            {
                Alignment = StringAlignment.Near,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
                HotkeyPrefix = HotkeyPrefix.None
            };
            pevent.Graphics.DrawString(Text, Font, textBrush, textRect, leftSf);
        }
        else
        {
            pevent.Graphics.DrawString(Text, Font, textBrush, contentRect, sf);
        }

        if (ShowDropdownChevron)
        {
            int cx = rect.Right - 15;
            int cy = rect.Y + rect.Height / 2;
            using var chevronPen = new Pen(fg, 1.75f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            pevent.Graphics.DrawLines(chevronPen,
            [
                new Point(cx - 4, cy - 2),
                new Point(cx, cy + 2),
                new Point(cx + 4, cy - 2)
            ]);
        }
    }

    private Color ResolveOpaqueParentColor()
    {
        if (CanvasBackColor.HasValue && CanvasBackColor.Value.A == 255)
        {
            return CanvasBackColor.Value;
        }

        Control? current = Parent;
        while (current is not null)
        {
            if (current.BackColor.A == 255 && current.BackColor != Color.Transparent)
            {
                return current.BackColor;
            }
            current = current.Parent;
        }

        return AppTheme.Colors.SurfaceWhite;
    }

    private (Color bg, Color border, Color fg) ResolvePalette()
    {
        if (!Enabled)
        {
            if (_variant == AppButtonVariant.PaginationNav)
            {
                return (
                    AppTheme.Colors.SurfaceWhite,
                    AppTheme.Colors.BorderPagination,
                    AppTheme.Colors.TextMuted);
            }

            return (
                Color.FromArgb(229, 234, 237),
                AppTheme.Colors.BorderDefault,
                AppTheme.Colors.TextMuted);
        }

        return _variant switch
        {
            AppButtonVariant.PrimaryPill => (
                _isPressed ? AppTheme.Colors.PrimarySolid : (_isHovered ? AppTheme.Colors.PrimaryHover : AppTheme.Colors.Primary),
                Color.FromArgb(128, 151, 151, 151),
                Color.White),

            AppButtonVariant.PrimaryStandard => (
                _isPressed ? AppTheme.Colors.PrimaryDeep : (_isHovered ? AppTheme.Colors.PrimaryHover : AppTheme.Colors.PrimarySoft),
                Color.Transparent,
                AppTheme.Colors.SurfaceCanvas),

            AppButtonVariant.LoginPrimary => (
                _isPressed ? AppTheme.Colors.PrimarySolid : (_isHovered ? AppTheme.Colors.PrimaryHover : AppTheme.Colors.Primary),
                Color.Transparent,
                AppTheme.Colors.TextOnPrimaryDark),

            AppButtonVariant.CompactAction => (
                _isPressed ? AppTheme.Colors.PrimarySolid : (_isHovered ? AppTheme.Colors.PrimaryHover : AppTheme.Colors.Primary),
                Color.Transparent,
                Color.White),

            AppButtonVariant.SecondaryOutline => (
                _isPressed ? AppTheme.Colors.SurfaceOffDay : (_isHovered ? AppTheme.Colors.SurfaceInput : AppTheme.Colors.SurfaceWhite),
                _isHovered || _isPressed ? AppTheme.Colors.PrimarySolid : AppTheme.Colors.BorderInput,
                AppTheme.Colors.TextDark),

            AppButtonVariant.Danger => (
                _isPressed ? AppTheme.Colors.ErrorBorder : (_isHovered ? Color.FromArgb(232, 92, 92) : AppTheme.Colors.ErrorText),
                Color.Transparent,
                Color.White),

            AppButtonVariant.PaginationNav => (
                _isPressed ? AppTheme.Colors.SurfaceMuted : (_isHovered ? AppTheme.Colors.SurfaceInput : AppTheme.Colors.SurfaceWhite),
                AppTheme.Colors.BorderPagination,
                AppTheme.Colors.TextPrimary),

            AppButtonVariant.IconClose => (
                _isPressed ? AppTheme.Colors.BorderDefault : (_isHovered ? AppTheme.Colors.SurfaceOffDay : AppTheme.Colors.SurfaceModal),
                Color.Transparent,
                AppTheme.Colors.TextSecondary),

            _ => (AppTheme.Colors.Primary, Color.Transparent, Color.White)
        };
    }

    private static void DrawLeadingIcon(Graphics g, AppButtonIcon icon, int x, int y, Color color)
    {
        using var pen = new Pen(color, 1.65f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        if (icon == AppButtonIcon.Refresh)
        {
            g.DrawArc(pen, x + 2, y + 2, 10, 10, 35, 290);
            g.DrawLines(pen,
            [
                new Point(x + 9, y + 1),
                new Point(x + 12, y + 4),
                new Point(x + 8, y + 5)
            ]);
            return;
        }

        // Shared bottom tray
        g.DrawLines(pen,
        [
            new Point(x + 2, y + 9),
            new Point(x + 2, y + 12),
            new Point(x + 12, y + 12),
            new Point(x + 12, y + 9)
        ]);

        if (icon == AppButtonIcon.Import)
        {
            // Arrow pointing down into tray
            g.DrawLine(pen, x + 7, y + 1, x + 7, y + 8);
            g.DrawLines(pen,
            [
                new Point(x + 4, y + 5),
                new Point(x + 7, y + 8),
                new Point(x + 10, y + 5)
            ]);
        }
        else if (icon == AppButtonIcon.Export)
        {
            // Arrow pointing up out of tray
            g.DrawLine(pen, x + 7, y + 8, x + 7, y + 1);
            g.DrawLines(pen,
            [
                new Point(x + 4, y + 4),
                new Point(x + 7, y + 1),
                new Point(x + 10, y + 4)
            ]);
        }
    }
}
