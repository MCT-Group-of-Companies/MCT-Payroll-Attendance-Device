using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Step 3 of password recovery: confirmation modal matching the Reset password UI.
/// </summary>
public class PasswordUpdatedModal : BaseModalForm
{
    private static readonly Color MutedSlate = Color.FromArgb(117, 115, 140); // #75738C

    public PasswordUpdatedModal()
    {
        Size = new Size(632, 520);
        ApplyModalSize(ModalSize.Medium);
        BackColor = AppTheme.Colors.SurfaceModal;

        var bodyHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(64, 32, 64, 32),
            BackColor = AppTheme.Colors.SurfaceModal,
            Margin = new Padding(0)
        };
        bodyHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        bodyHost.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        bodyHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bodyHost.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        var contentStack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = AppTheme.Colors.SurfaceModal,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        contentStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        for (int i = 0; i < 4; i++)
        {
            contentStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var lblOverline = new Label
        {
            Text = "ACCOUNT SECURITY",
            Font = AppTheme.Typography.CreateFont(13f, FontStyle.Bold),
            ForeColor = MutedSlate,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, 20)
        };

        var lblTitle = new Label
        {
            Text = "Password updated",
            Font = AppTheme.Typography.CreateFont(32f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.Primary,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0)
        };

        var lblDescription = new Label
        {
            Text = "Your new password is ready to use. You can now\nsign in securely with your updated details.",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 12, 0, 24)
        };

        var securityCard = new RoundedPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(20, 18, 20, 18),
            Margin = new Padding(0)
        };

        var cardStack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        cardStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        cardStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        cardStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblSecTitle = new Label
        {
            Text = "Your account stays protected",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, 4)
        };

        var lblSecDetail = new Label
        {
            Text = "For your security, use a unique password that you don\u2019t use anywhere else.",
            Font = AppTheme.Typography.CreateFont(11f, FontStyle.Regular),
            ForeColor = MutedSlate,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            MaximumSize = new Size(460, 0),
            Dock = DockStyle.Top,
            Margin = new Padding(0)
        };

        cardStack.Controls.Add(lblSecTitle, 0, 0);
        cardStack.Controls.Add(lblSecDetail, 0, 1);
        securityCard.Controls.Add(cardStack);

        contentStack.Controls.Add(lblOverline, 0, 0);
        contentStack.Controls.Add(lblTitle, 0, 1);
        contentStack.Controls.Add(lblDescription, 0, 2);
        contentStack.Controls.Add(securityCard, 0, 3);

        bodyHost.Controls.Add(contentStack, 0, 1);

        var btnBackToSignIn = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Back to sign in",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Bold),
            Size = new Size(200, 46)
        };
        btnBackToSignIn.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        var footer = BuildUnifiedFooter(btnBackToSignIn);

        Controls.Add(bodyHost);
        Controls.Add(footer);

        AcceptButton = btnBackToSignIn;
    }
}
