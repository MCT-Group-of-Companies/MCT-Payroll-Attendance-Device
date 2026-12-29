using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Unified confirmation modal dialog for committing important or destructive actions.
/// </summary>
public class ConfirmModal : BaseModalForm
{
    public ConfirmModal(
        string title,
        string message,
        string confirmText = "Confirm",
        string cancelText = "Cancel",
        bool isDestructive = false)
    {
        // Long messages, such as a list of people, get a wider and taller window, and scroll when even that is not enough.
        Font messageFont = AppTheme.Typography.CreateFont(11f, FontStyle.Regular);
        int width = message.Length > 260 ? 640 : 560;
        int textMaxWidth = width - 56 - 56 - 16;
        int rawTextHeight = TextRenderer.MeasureText(message, messageFont, new Size(textMaxWidth, 0), TextFormatFlags.WordBreak).Height;
        int textHeight = rawTextHeight + 16;
        Size = new Size(width, Math.Clamp(textHeight + 188, 256, 560));
        MinimumSize = new Size(420, 240);
        ApplyModalSize(ModalSize.Small);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader(title, asBadge: false);

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = cancelText,
            Size = new Size(108, 42),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold)
        };
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var confirmFont = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold);
        var btnConfirm = new AppButton
        {
            Variant = isDestructive ? AppButtonVariant.Danger : AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = confirmText,
            Size = new Size(Math.Max(132, TextRenderer.MeasureText(confirmText, confirmFont).Width + 36), 42),
            Font = confirmFont,
            Margin = new Padding(10, 0, 0, 0)
        };
        btnConfirm.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        var footer = BuildUnifiedFooter(btnCancel, btnConfirm);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = rawTextHeight > 260,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(28, 18, 28, 18)
        };

        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceModal,
            Margin = new Padding(0)
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56f));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        Color accent = isDestructive ? AppTheme.Colors.ErrorBorder : AppTheme.Colors.PrimarySolid;
        string iconSvg = isDestructive
            ? "<svg viewBox=\"0 0 24 24\"><path d=\"M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2zm1 14h-2v-2h2v2zm0-4h-2V7h2v5z\"/></svg>"
            : "<svg viewBox=\"0 0 24 24\"><path d=\"M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2zm-1.2 14.2L6.5 12l1.4-1.4 2.9 2.9 5.3-5.3 1.4 1.4-6.7 6.6z\"/></svg>";

        var iconBadge = new AntdUI.Button
        {
            Size = new Size(42, 42),
            WaveSize = 0,
            Radius = 10,
            IconSize = new Size(22, 22),
            IconSvg = iconSvg,
            BackColor = AppTheme.Colors.SurfaceModal,
            DefaultBack = Color.FromArgb(24, accent),
            BackHover = Color.FromArgb(24, accent),
            BackActive = Color.FromArgb(24, accent),
            ForeColor = accent,
            BorderWidth = 0f,
            Cursor = Cursors.Default,
            Anchor = rawTextHeight <= 260 ? AnchorStyles.Left : AnchorStyles.Top | AnchorStyles.Left,
            Margin = rawTextHeight <= 260 ? new Padding(0) : new Padding(0, 2, 0, 0)
        };

        var lblMessage = new Label
        {
            Text = message,
            AutoSize = true,
            MaximumSize = new Size(textMaxWidth, 0),
            Font = messageFont,
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            Anchor = AnchorStyles.Left,
            Padding = new Padding(4, 0, 0, 0),
            Margin = new Padding(0)
        };

        row.Controls.Add(iconBadge, 0, 0);
        row.Controls.Add(lblMessage, 1, 0);
        if (rawTextHeight <= 260)
        {
            var centerHost = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = AppTheme.Colors.SurfaceModal,
                Margin = new Padding(0)
            };
            centerHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            centerHost.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            centerHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            centerHost.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            centerHost.Controls.Add(row, 0, 1);
            body.Controls.Add(centerHost);
        }
        else
        {
            body.Controls.Add(row);
        }

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = btnConfirm;
        CancelButton = btnCancel;
    }

    public static bool Show(
        IWin32Window? owner,
        string title,
        string message,
        string confirmText = "Confirm",
        bool isDestructive = false)
    {
        using var modal = new ConfirmModal(title, message, confirmText, isDestructive: isDestructive);
        return modal.ShowDialog(owner) == DialogResult.OK;
    }
}
