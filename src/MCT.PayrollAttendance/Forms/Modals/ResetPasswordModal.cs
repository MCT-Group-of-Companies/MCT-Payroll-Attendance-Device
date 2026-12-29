using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Step 1 of password recovery matching Figma node 407:2 (Reset password, 632x775).
/// </summary>
public class ResetPasswordModal : BaseModalForm
{
    private static readonly Color MutedSlate = Color.FromArgb(117, 115, 140); // #75738C
    private readonly AppTextBox _txtEmail;

    public ResetPasswordModal()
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
            RowCount = 6,
            BackColor = AppTheme.Colors.SurfaceModal,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        contentStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        contentStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblOverline = new Label
        {
            Text = "ACCOUNT RECOVERY",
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
            Text = "Forgot your password?",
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
            Text = "Enter the email address linked to your account. We\u2019ll send\nyou a link to reset your password.",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 12, 0, 24)
        };

        var lblEmail = new Label
        {
            Text = "Email address",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, 8)
        };

        _txtEmail = new AppTextBox
        {
            ShowLabel = false,
            PlaceholderText = "Johndoe@sbsi.com",
            InputMode = AppInputMode.Email,
            IsRequired = true,
            MaxLength = 100,
            LeadingIcon = InputLeadingIcon.None,
            BoxFillColor = AppTheme.Colors.SurfaceModal,
            DefaultBorderColor = AppTheme.Colors.BorderModal,
            BoxHeight = 50,
            Height = 50,
            CornerRadius = AppTheme.Radii.InputLarge,
            InputFont = AppTheme.Typography.CreateFont(12.5f, FontStyle.Regular, useUiFont: false),
            Dock = DockStyle.Top,
            Margin = new Padding(0)
        };
        _txtEmail.TextChanged += (_, _) => _txtEmail.Height = _txtEmail.HasError ? 70 : 50;
        _txtEmail.Leave += (_, _) => _txtEmail.Height = _txtEmail.HasError ? 70 : 50;

        var lblGuidance = new Label
        {
            Text = "Look for an email from us in the next few minutes.",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Regular),
            ForeColor = MutedSlate,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 20, 0, 0)
        };

        contentStack.Controls.Add(lblOverline, 0, 0);
        contentStack.Controls.Add(lblTitle, 0, 1);
        contentStack.Controls.Add(lblDescription, 0, 2);
        contentStack.Controls.Add(lblEmail, 0, 3);
        contentStack.Controls.Add(_txtEmail, 0, 4);
        contentStack.Controls.Add(lblGuidance, 0, 5);

        bodyHost.Controls.Add(contentStack, 0, 1);

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Cancel",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Bold),
            Size = new Size(106, 46),
            Margin = new Padding(0, 0, 12, 0)
        };
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var btnSend = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Send reset link",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Bold),
            Size = new Size(176, 46)
        };
        btnSend.Click += (_, _) =>
        {
            if (!_txtEmail.Validate())
            {
                _txtEmail.Height = 70;
                return;
            }

            _txtEmail.Height = 50;
            DialogResult = DialogResult.OK;
            Close();
        };

        var footer = BuildUnifiedFooter(btnCancel, btnSend);
        footer.BackColor = AppTheme.Colors.SurfaceModal;
        footer.Height = 88;
        footer.Padding = new Padding(32, 20, 32, 24);

        Controls.Add(bodyHost);
        Controls.Add(footer);

        AcceptButton = btnSend;
    }

    public string EmailAddress => _txtEmail.Text.Trim();
}
