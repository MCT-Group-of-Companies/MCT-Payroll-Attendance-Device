using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Forced first-login password change modal shown when an account signs in with a temporary password.
/// </summary>
public sealed class FirstLoginPasswordModal : BaseModalForm
{
    private readonly IAuthenticationService _authService;
    private readonly string _email;
    private readonly string _supabaseAccessToken;
    private readonly string _currentTempPassword;

    private readonly AppTextBox _txtNewPassword;
    private readonly AppTextBox _txtConfirmPassword;
    private readonly Label _lblBanner;
    private readonly AppButton _btnSubmit;
    private bool _isSubmitting;

    public AuthResult? CompletedAuthResult { get; private set; }

    public FirstLoginPasswordModal(
        IAuthenticationService authService,
        string email,
        string supabaseAccessToken,
        string currentTempPassword)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _email = email ?? string.Empty;
        _supabaseAccessToken = supabaseAccessToken ?? string.Empty;
        _currentTempPassword = currentTempPassword ?? string.Empty;

        Size = new Size(640, 444);
        ApplyModalSize(ModalSize.Medium);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader("Set Your New Password");

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(32, 16, 32, 16)
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var lblIntro = new Label
        {
            Text = "For your security, please replace your temporary password with a new password (8+ characters, including a letter, number, and special character).",
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            MaximumSize = new Size(576, 0),
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, 14)
        };

        _lblBanner = new Label
        {
            Text = string.Empty,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = Color.FromArgb(185, 28, 28),
            BackColor = Color.FromArgb(254, 242, 242),
            Padding = new Padding(10, 8, 10, 8),
            AutoSize = false,
            Height = 40,
            Dock = DockStyle.Top,
            Visible = false,
            Margin = new Padding(0, 0, 0, 12)
        };

        _txtNewPassword = new AppTextBox
        {
            LabelText = "New Password",
            PlaceholderText = "New Password",
            UseSystemPasswordChar = true,
            ShowPasswordToggle = true,
            Dock = DockStyle.Top,
            Height = 64,
            Margin = new Padding(0, 0, 0, 12)
        };
        _txtNewPassword.TextChanged += (_, _) => _txtNewPassword.ErrorMessage = string.Empty;

        _txtConfirmPassword = new AppTextBox
        {
            LabelText = "Confirm New Password",
            PlaceholderText = "Confirm New Password",
            UseSystemPasswordChar = true,
            ShowPasswordToggle = true,
            Dock = DockStyle.Top,
            Height = 64,
            Margin = new Padding(0, 0, 0, 12)
        };
        _txtConfirmPassword.TextChanged += (_, _) => _txtConfirmPassword.ErrorMessage = string.Empty;

        body.Controls.Add(lblIntro, 0, 0);
        body.Controls.Add(_lblBanner, 0, 1);
        body.Controls.Add(_txtNewPassword, 0, 2);
        body.Controls.Add(_txtConfirmPassword, 0, 3);

        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 72,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(32, 14, 32, 14)
        };

        _btnSubmit = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Update Password & Sign In",
            Dock = DockStyle.Right,
            Width = 248,
            Height = 42
        };
        _btnSubmit.Click += async (_, _) => await HandleSubmitAsync();

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Cancel",
            Dock = DockStyle.Right,
            Width = 100,
            Height = 42,
            Margin = new Padding(0, 0, 10, 0)
        };
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        footer.Controls.Add(_btnSubmit);
        footer.Controls.Add(btnCancel);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);
        AcceptButton = _btnSubmit;
    }

    private async Task HandleSubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        _lblBanner.Visible = false;
        _txtNewPassword.ErrorMessage = string.Empty;
        _txtConfirmPassword.ErrorMessage = string.Empty;

        string newPass = _txtNewPassword.Text;
        string confirmPass = _txtConfirmPassword.Text;

        string? passError = AuthInputValidator.ValidateNewPassword(newPass, _currentTempPassword);
        if (passError is not null)
        {
            _txtNewPassword.ErrorMessage = passError;
            _txtNewPassword.Height = 76;
            return;
        }
        _txtNewPassword.Height = 56;

        if (!string.Equals(newPass, confirmPass, StringComparison.Ordinal))
        {
            _txtConfirmPassword.ErrorMessage = "Passwords do not match.";
            _txtConfirmPassword.Height = 76;
            return;
        }
        _txtConfirmPassword.Height = 56;

        _isSubmitting = true;
        _btnSubmit.Enabled = false;
        _btnSubmit.Text = "Updating...";
        UseWaitCursor = true;

        try
        {
            AuthResult result = await _authService.CompleteFirstLoginPasswordChangeAsync(
                _email,
                _supabaseAccessToken,
                _currentTempPassword,
                newPass,
                Environment.MachineName);

            if (!result.Succeeded)
            {
                _lblBanner.Text = string.IsNullOrWhiteSpace(result.Message)
                    ? "Unable to update password. Please try again."
                    : result.Message;
                _lblBanner.Visible = true;
                return;
            }

            CompletedAuthResult = result;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch
        {
            _lblBanner.Text = AuthenticationService.DatabaseUnavailableMessage;
            _lblBanner.Visible = true;
        }
        finally
        {
            if (!IsDisposed)
            {
                _isSubmitting = false;
                _btnSubmit.Enabled = true;
                _btnSubmit.Text = "Update Password & Sign In";
                UseWaitCursor = false;
            }
        }
    }
}
