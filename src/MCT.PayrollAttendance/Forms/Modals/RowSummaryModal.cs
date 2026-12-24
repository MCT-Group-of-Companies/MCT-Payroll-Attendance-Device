using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Reusable read-only summary modal opened when double-clicking a table row.
/// </summary>
public sealed class RowSummaryModal : BaseModalForm
{
    public RowSummaryModal(string title, string? subtitle, IReadOnlyList<(string Label, string Value)> fields)
    {
        Width = 540;
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader(title, asBadge: false);

        var btnClose = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Close",
            Size = new Size(132, 40),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
        };
        btnClose.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        var footer = BuildUnifiedFooter(btnClose);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 16, 24, 16)
        };

        Label? lblSubtitle = null;
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            lblSubtitle = new Label
            {
                Text = subtitle,
                Dock = DockStyle.Top,
                AutoSize = true,
                MaximumSize = new Size(492, 0),
                UseCompatibleTextRendering = true,
                UseMnemonic = false,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
                ForeColor = AppTheme.Colors.TextSecondary,
                Padding = new Padding(0, 0, 0, 14)
            };
        }

        int rowCount = Math.Max(1, fields.Count);
        var summaryCard = new RoundedPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(20, 14, 20, 14)
        };

        var summaryGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = rowCount,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        summaryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
        summaryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
        for (int i = 0; i < rowCount; i++)
        {
            summaryGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        for (int i = 0; i < fields.Count; i++)
        {
            var (label, value) = fields[i];
            var lblKey = new Label
            {
                Text = label,
                AutoSize = true,
                Dock = DockStyle.Top,
                UseCompatibleTextRendering = true,
                UseMnemonic = false,
                Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
                ForeColor = AppTheme.Colors.TextSecondary,
                Padding = new Padding(0, 5, 10, 5)
            };

            var lblVal = new Label
            {
                Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
                AutoSize = true,
                MaximumSize = new Size(272, 0),
                Dock = DockStyle.Top,
                UseCompatibleTextRendering = true,
                UseMnemonic = false,
                Font = AppTheme.Typography.CreateFont(9.8f, i == 0 ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = AppTheme.Colors.TextPrimary,
                Padding = new Padding(0, 5, 0, 5)
            };

            summaryGrid.Controls.Add(lblKey, 0, i);
            summaryGrid.Controls.Add(lblVal, 1, i);
        }

        summaryCard.Controls.Add(summaryGrid);
        body.Controls.Add(summaryCard);
        if (lblSubtitle is not null)
        {
            body.Controls.Add(lblSubtitle);
        }

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = btnClose;
        CancelButton = btnClose;

        PerformLayout();
        int subHeight = lblSubtitle?.GetPreferredSize(new Size(492, 0)).Height ?? 0;
        int contentHeight = header.Height
            + footer.Height
            + body.Padding.Vertical
            + subHeight
            + summaryCard.GetPreferredSize(new Size(492, 0)).Height
            + 24;
        int targetHeight = Math.Clamp(contentHeight, 320, 720);
        Size = new Size(540, targetHeight);
        MinimumSize = new Size(500, targetHeight);
    }

    public static void Show(IWin32Window? owner, string title, string? subtitle, params (string Label, string Value)[] fields)
    {
        using var modal = new RowSummaryModal(title, subtitle, fields);
        modal.ShowDialog(owner);
    }
}
