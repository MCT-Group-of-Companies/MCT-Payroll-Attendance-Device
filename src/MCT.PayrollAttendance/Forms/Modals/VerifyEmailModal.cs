using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Step 2 of password recovery: 6-digit email verification modal matching the Reset password UI.
/// </summary>
public class VerifyEmailModal : BaseModalForm
{
    private static readonly Color MutedSlate = Color.FromArgb(117, 115, 140); // #75738C
    private readonly OtpCodeInput _otpInput;
    private readonly Label _lblError;

    public VerifyEmailModal(string email = "Johndoe@sbsi.com")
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
        for (int i = 0; i < 6; i++)
        {
            contentStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var lblOverline = new Label
        {
            Text = "EMAIL VERIFICATION",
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
            Text = "Check your inbox",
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
            Text = $"Enter the 6-digit verification code sent to\n{email}.",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 12, 0, 24)
        };

        var otpHost = new Panel
        {
            Dock = DockStyle.Top,
            Height = 64,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        _otpInput = new OtpCodeInput();
        otpHost.Controls.Add(_otpInput);
        otpHost.Layout += (_, _) =>
        {
            _otpInput.Location = new Point(
                Math.Max(0, (otpHost.Width - _otpInput.Width) / 2),
                Math.Max(0, (otpHost.Height - _otpInput.Height) / 2));
        };

        _lblError = new Label
        {
            Text = string.Empty,
            Font = AppTheme.Typography.Validation(),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 8, 0, 0),
            Visible = false
        };

        var resendHost = new Panel
        {
            Dock = DockStyle.Top,
            Height = 28,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 18, 0, 0)
        };
        var resendPanel = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        var lblResendPrompt = new Label
        {
            AutoSize = true,
            Text = "Didn\u2019t receive it? ",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Regular),
            ForeColor = MutedSlate,
            UseCompatibleTextRendering = true,
            Margin = new Padding(0)
        };
        var lnkResend = new LinkLabel
        {
            AutoSize = true,
            Text = "Resend code",
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold, useUiFont: false),
            LinkColor = AppTheme.Colors.PrimaryDeep,
            ActiveLinkColor = AppTheme.Colors.PrimaryFocus,
            LinkBehavior = LinkBehavior.HoverUnderline,
            Margin = new Padding(0, 2, 0, 0)
        };
        lnkResend.LinkClicked += (_, _) =>
        {
            _otpInput.Clear();
            _lblError.Visible = false;
        };
        resendPanel.Controls.Add(lblResendPrompt);
        resendPanel.Controls.Add(lnkResend);
        resendHost.Controls.Add(resendPanel);
        resendHost.Layout += (_, _) =>
        {
            resendPanel.Location = new Point(
                Math.Max(0, (resendHost.Width - resendPanel.Width) / 2),
                Math.Max(0, (resendHost.Height - resendPanel.Height) / 2));
        };

        contentStack.Controls.Add(lblOverline, 0, 0);
        contentStack.Controls.Add(lblTitle, 0, 1);
        contentStack.Controls.Add(lblDescription, 0, 2);
        contentStack.Controls.Add(otpHost, 0, 3);
        contentStack.Controls.Add(_lblError, 0, 4);
        contentStack.Controls.Add(resendHost, 0, 5);

        bodyHost.Controls.Add(contentStack, 0, 1);

        var btnBack = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Go back",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Bold),
            Size = new Size(106, 46),
            Margin = new Padding(0, 0, 12, 0)
        };
        btnBack.Click += (_, _) =>
        {
            DialogResult = DialogResult.Retry;
            Close();
        };

        var btnVerify = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Verify email",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Bold),
            Size = new Size(176, 46)
        };
        btnVerify.Click += (_, _) =>
        {
            if (!_otpInput.IsComplete)
            {
                _lblError.Text = "Please enter all 6 digits of the verification code.";
                _lblError.Visible = true;
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        };

        var footer = BuildUnifiedFooter(btnBack, btnVerify);

        Controls.Add(bodyHost);
        Controls.Add(footer);

        AcceptButton = btnVerify;
    }

    public string VerificationCode => _otpInput.Code;
}
