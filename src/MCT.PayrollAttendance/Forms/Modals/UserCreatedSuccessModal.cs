using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Admin;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Design-token confirmation dialog shown after a new user account is saved to PostgreSQL.
/// Displays account details and credential delivery status without exposing any plaintext password.
/// </summary>
public sealed class UserCreatedSuccessModal : BaseModalForm
{
    public string RoleDisplayText { get; }
    public string StatusDisplayText { get; }
    public string DeliverySummaryText { get; }

    public UserCreatedSuccessModal(UserAccountDto createdUser)
    {
        ArgumentNullException.ThrowIfNull(createdUser);

        bool isActive = string.Equals(createdUser.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
        RoleDisplayText = string.Equals(createdUser.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase)
            ? "Admin"
            : "Supervisor";
        StatusDisplayText = isActive ? "Active" : "Inactive";

        if (isActive)
        {
            string expiryLine = createdUser.TempPasswordExpiresAt.HasValue
                ? $"Temporary password expires on {createdUser.TempPasswordExpiresAt.Value.ToUniversalTime():yyyy-MM-dd HH:mm} UTC."
                : "Temporary password expires in 72 hours.";
            DeliverySummaryText =
                $"A 72-hour temporary password email was sent to {createdUser.Email}. {expiryLine}";
        }
        else
        {
            DeliverySummaryText =
                "The account was saved as Inactive and no welcome email was sent yet. Activate the account and use Resend Credentials when ready.";
        }

        CornerRadius = AppTheme.Radii.Modal;
        BackColor = AppTheme.Colors.SurfaceModal;
        Width = 580;

        var header = BuildUnifiedHeader("User Account Created", asBadge: false);

        var btnDone = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Done",
            Size = new Size(168, 42),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold)
        };
        btnDone.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        var footer = BuildUnifiedFooter(btnDone);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 16, 24, 14)
        };

        // Top hero row with status badge
        var heroPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(0, 0, 0, 14),
            Margin = new Padding(0)
        };
        heroPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58f));
        heroPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        heroPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var iconBadge = new Panel
        {
            Size = new Size(44, 44),
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0),
            BackColor = isActive ? AppTheme.Colors.StatusActiveBg : AppTheme.Colors.SurfaceMuted
        };
        iconBadge.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = AppTheme.CreateRoundedRectPath(
                new Rectangle(0, 0, iconBadge.Width - 1, iconBadge.Height - 1),
                AppTheme.Radii.InputLarge);
            using var bgBrush = new SolidBrush(iconBadge.BackColor);
            e.Graphics.FillPath(bgBrush, path);

            using var checkPen = new Pen(
                isActive ? AppTheme.Colors.StatusActiveFg : AppTheme.Colors.TextSecondary,
                2.4f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            e.Graphics.DrawLines(checkPen, [new Point(13, 22), new Point(19, 28), new Point(31, 16)]);
        };

        var heroTextStack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceModal,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        heroTextStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        heroTextStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        heroTextStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblHeadline = new Label
        {
            Text = isActive ? "Account created and credentials emailed" : "Inactive account saved",
            Font = AppTheme.Typography.Heading(),
            ForeColor = AppTheme.Colors.TextPrimary,
            AutoSize = true,
            MaximumSize = new Size(534, 0),
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, 2),
            UseCompatibleTextRendering = true
        };

        var lblSubheadline = new Label
        {
            Text = "The new account has been saved to the database.",
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextSecondary,
            AutoSize = true,
            MaximumSize = new Size(534, 0),
            Dock = DockStyle.Top,
            Margin = new Padding(0),
            UseCompatibleTextRendering = true
        };

        heroTextStack.Controls.Add(lblHeadline, 0, 0);
        heroTextStack.Controls.Add(lblSubheadline, 0, 1);

        heroPanel.Controls.Add(iconBadge, 0, 0);
        heroPanel.Controls.Add(heroTextStack, 1, 0);

        // Summary details card
        var summaryCard = CreateRoundedCard(AppTheme.Colors.SurfaceWhite, AppTheme.Colors.BorderModal, 192);
        summaryCard.Padding = new Padding(18, 14, 18, 14);

        var detailsGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 5,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        detailsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36f));
        detailsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64f));
        for (int i = 0; i < 5; i++)
        {
            detailsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 20f));
        }

        AddDetailRow(detailsGrid, 0, "Full Name", createdUser.FullName);
        AddDetailRow(detailsGrid, 1, "Employee Code", createdUser.EmployeeCode);
        AddDetailRow(detailsGrid, 2, "Email", createdUser.Email);
        AddDetailRow(detailsGrid, 3, "Role", RoleDisplayText);

        var lblStatusKey = new Label
        {
            Text = "Status",
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextSecondary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            UseCompatibleTextRendering = true
        };
        var statusPillHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        var statusPill = CreateStatusPill(
            StatusDisplayText,
            isActive ? AppTheme.Colors.StatusActiveBg : AppTheme.Colors.SurfaceMuted,
            isActive ? AppTheme.Colors.StatusActiveFg : AppTheme.Colors.TextSecondary);
        statusPillHost.Controls.Add(statusPill);
        statusPillHost.Layout += (_, _) =>
        {
            statusPill.Location = new Point(0, Math.Max(0, (statusPillHost.Height - statusPill.Height) / 2));
        };

        detailsGrid.Controls.Add(lblStatusKey, 0, 4);
        detailsGrid.Controls.Add(statusPillHost, 1, 4);
        summaryCard.Controls.Add(detailsGrid);

        // Spacer between cards
        var spacer = new Panel
        {
            Dock = DockStyle.Top,
            Height = 12,
            BackColor = AppTheme.Colors.SurfaceModal
        };

        // Delivery summary card
        var deliveryCard = CreateRoundedCard(
            isActive ? AppTheme.Colors.StatusActiveBg : AppTheme.Colors.SurfaceMuted,
            AppTheme.Colors.BorderModal,
            0);
        deliveryCard.AutoSize = true;
        deliveryCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        deliveryCard.Padding = new Padding(16, 12, 16, 14);

        var lblDeliveryTitle = new Label
        {
            Text = isActive ? "Temporary Password Delivery" : "Account Delivery Status",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(0, 0, 0, 4),
            Font = AppTheme.Typography.Label(),
            ForeColor = isActive ? AppTheme.Colors.StatusActiveFg : AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true
        };

        var lblDeliveryBody = new Label
        {
            Text = DeliverySummaryText,
            Dock = DockStyle.Top,
            AutoSize = true,
            MaximumSize = new Size(556, 0),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };

        deliveryCard.Controls.Add(lblDeliveryBody);
        deliveryCard.Controls.Add(lblDeliveryTitle);

        body.Controls.Add(deliveryCard);
        body.Controls.Add(spacer);
        body.Controls.Add(summaryCard);
        body.Controls.Add(heroPanel);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = btnDone;
        CancelButton = btnDone;

        PerformLayout();
        int heroH = heroPanel.GetPreferredSize(new Size(592, 0)).Height;
        int deliveryH = deliveryCard.GetPreferredSize(new Size(592, 0)).Height;
        int targetHeight = Math.Max(
            490,
            header.Height + footer.Height + body.Padding.Vertical + heroH + summaryCard.Height + spacer.Height + deliveryH + 16);
        Size = new Size(640, targetHeight);
        MinimumSize = new Size(580, targetHeight);
        ApplyModalSize(ModalSize.Medium);
    }

    private static Panel CreateRoundedCard(Color fillColor, Color borderColor, int height)
    {
        var card = new Panel
        {
            Dock = DockStyle.Top,
            Height = height,
            BackColor = fillColor
        };
        card.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
            using var path = AppTheme.CreateRoundedRectPath(rect, AppTheme.Radii.InputLarge);
            using var fillBrush = new SolidBrush(fillColor);
            using var borderPen = new Pen(borderColor, 1f);
            e.Graphics.FillPath(fillBrush, path);
            e.Graphics.DrawPath(borderPen, path);
        };
        return card;
    }

    private static void AddDetailRow(TableLayoutPanel grid, int row, string label, string value)
    {
        var lblKey = new Label
        {
            Text = label,
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextSecondary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            UseCompatibleTextRendering = true
        };
        var lblVal = new Label
        {
            Text = value,
            Font = AppTheme.Typography.BodyMedium(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };

        grid.Controls.Add(lblKey, 0, row);
        grid.Controls.Add(lblVal, 1, row);
    }

    private static Label CreateStatusPill(string text, Color bgColor, Color fgColor)
    {
        var pill = new Label
        {
            Text = text,
            Font = AppTheme.Typography.Label(),
            ForeColor = fgColor,
            BackColor = bgColor,
            AutoSize = false,
            Size = new Size(80, 24),
            TextAlign = ContentAlignment.MiddleCenter,
            UseCompatibleTextRendering = true
        };
        pill.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, pill.Width - 1, pill.Height - 1);
            using var path = AppTheme.CreateRoundedRectPath(rect, AppTheme.Radii.InputLarge);
            using var brush = new SolidBrush(bgColor);
            e.Graphics.FillPath(brush, path);
            TextRenderer.DrawText(
                e.Graphics,
                pill.Text,
                pill.Font,
                rect,
                fgColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
        return pill;
    }
}
