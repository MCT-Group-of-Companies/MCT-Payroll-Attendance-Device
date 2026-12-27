using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Validation;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;

namespace MCT.PayrollAttendance.Forms;

/// <summary>
/// Split-screen Login form matching Figma FINAL UI (427:330 — Login).
/// </summary>
public class LoginForm : Form
{
    private readonly IAuthenticationService _authService;
    private readonly AppTextBox _txtEmail;
    private readonly AppTextBox _txtPassword;
    private readonly RoundedPanel _errorBanner;
    private readonly Label _lblBannerMessage;
    private readonly AppButton _btnSignIn;

    private bool _hasAttemptedSubmit;
    private bool _isAuthenticating;

    public LoginForm() : this(Program.CreateAuthenticationService())
    {
    }

    public LoginForm(IAuthenticationService authService)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));

        Text = "MCT Payroll Attendance — Sign In";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Size = new Size(1440, 900);
        MinimumSize = new Size(1080, 720);
        BackColor = AppTheme.Colors.SurfaceCanvas;
        DoubleBuffered = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50.5f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49.5f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        // Left Hero Panel (Brand Gradient 215 deg)
        var leftPanel = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            CornerRadius = 0,
            BorderThickness = 0f,
            UseBrandGradient = true,
            GradientAngle = 215f,
            Padding = new Padding(44, 0, 32, 0)
        };

        var heroTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent
        };
        heroTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        heroTable.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        heroTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        heroTable.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        var heroStack = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };

        Color heroDark = Color.FromArgb(68, 68, 68);
        var heroFont = AppTheme.Typography.CreateFont(36f, FontStyle.Bold);

        heroStack.Controls.Add(new Label
        {
            Text = "One Workforce.",
            Font = heroFont,
            ForeColor = heroDark,
            UseCompatibleTextRendering = true,
            AutoSize = false,
            Size = new Size(600, 52),
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0)
        });

        heroStack.Controls.Add(new Label
        {
            Text = "Multiple Companies.",
            Font = heroFont,
            ForeColor = heroDark,
            UseCompatibleTextRendering = true,
            AutoSize = false,
            Size = new Size(600, 52),
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0)
        });

        heroStack.Controls.Add(new Label
        {
            Text = "One Payroll.",
            Font = heroFont,
            ForeColor = AppTheme.Colors.Primary,
            UseCompatibleTextRendering = true,
            AutoSize = false,
            Size = new Size(600, 52),
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 0, 0, 12)
        });

        heroStack.Controls.Add(new Label
        {
            Text = "A centralized platform to manage employee information, attendance,\nsalary computations, and payslips across all MCT companies.",
            Font = AppTheme.Typography.CreateFont(12.5f, FontStyle.Regular),
            ForeColor = heroDark,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Margin = new Padding(2, 0, 0, 0)
        });

        heroTable.Controls.Add(heroStack, 0, 1);
        leftPanel.Controls.Add(heroTable);

        // Right Login Card Host (centered via TableLayoutPanel)
        var rightHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 3,
            BackColor = AppTheme.Colors.SurfaceCanvas,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        rightHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        rightHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 580f));
        rightHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        rightHost.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        rightHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 680f));
        rightHost.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        var shadowHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceCanvas,
            Padding = new Padding(6, 4, 6, 8),
            Margin = new Padding(0)
        };
        shadowHost.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int cardW = shadowHost.Width - shadowHost.Padding.Horizontal;
            int cardH = shadowHost.Height - shadowHost.Padding.Vertical;
            if (cardW <= 0 || cardH <= 0)
            {
                return;
            }

            for (int i = 3; i >= 1; i--)
            {
                var shadowRect = new Rectangle(
                    shadowHost.Padding.Left - i + 1,
                    shadowHost.Padding.Top + i,
                    cardW + (i - 1) * 2,
                    cardH + (i - 1));
                using var path = AppTheme.CreateRoundedRectPath(shadowRect, AppTheme.Radii.Modal + i);
                using var brush = new SolidBrush(Color.FromArgb(14 - i * 3, 15, 23, 42));
                e.Graphics.FillPath(brush, path);
            }
        };

        var card = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite,
            CornerRadius = AppTheme.Radii.Modal,
            BorderColor = AppTheme.Colors.BorderDefault,
            BorderThickness = 1f,
            Padding = new Padding(64, 44, 64, 44),
            Margin = new Padding(0)
        };

        var cardCenterHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        cardCenterHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        cardCenterHost.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        cardCenterHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        cardCenterHost.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        var cardLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 7,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        cardLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Welcome Back
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Subtitle
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Inline error banner
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Email
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Password
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Forgot link
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Sign In button

        var lblWelcome = new Label
        {
            Text = "Welcome Back!",
            Font = AppTheme.Typography.CreateFont(34f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.Primary,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0)
        };

        var lblSub = new Label
        {
            Text = "Sign in to continue to MCT Payroll Management System",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Regular),
            ForeColor = heroDark,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 12, 0, 0)
        };

        _errorBanner = new RoundedPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(254, 242, 242),
            CornerRadius = 10,
            BorderColor = AppTheme.Colors.ErrorText,
            BorderThickness = 1f,
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 20, 0, 0),
            Visible = false
        };

        _lblBannerMessage = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            MaximumSize = new Size(410, 0),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.ErrorText,
            BackColor = Color.Transparent,
            UseCompatibleTextRendering = true
        };
        _errorBanner.Controls.Add(_lblBannerMessage);

        _txtEmail = new AppTextBox
        {
            ShowLabel = false,
            PlaceholderText = "Email Address",
            LeadingIcon = InputLeadingIcon.Email,
            BoxFillColor = AppTheme.Colors.SurfaceInput,
            DefaultBorderColor = AppTheme.Colors.BorderLoginInput,
            BoxHeight = 56,
            Height = 56,
            CornerRadius = AppTheme.Radii.InputLarge,
            InputFont = AppTheme.Typography.CreateFont(12.5f, FontStyle.Regular),
            Dock = DockStyle.Top,
            Margin = new Padding(0, 32, 0, 0)
        };
        _txtEmail.TextChanged += (_, _) => OnEmailChanged();

        _txtPassword = new AppTextBox
        {
            ShowLabel = false,
            PlaceholderText = "Password",
            LeadingIcon = InputLeadingIcon.Lock,
            ShowPasswordToggle = true,
            UseSystemPasswordChar = true,
            BoxFillColor = AppTheme.Colors.SurfaceInput,
            DefaultBorderColor = AppTheme.Colors.BorderLoginInput,
            BoxHeight = 56,
            Height = 56,
            CornerRadius = AppTheme.Radii.InputLarge,
            InputFont = AppTheme.Typography.CreateFont(12.5f, FontStyle.Regular),
            Dock = DockStyle.Top,
            Margin = new Padding(0, 22, 0, 0)
        };
        _txtPassword.TextChanged += (_, _) => OnPasswordChanged();

        var forgotPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 26,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 12, 0, 0),
            Padding = new Padding(0)
        };
        var lnkForgot = new LinkLabel
        {
            Text = "Forgot password?",
            AutoSize = true,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            UseCompatibleTextRendering = true,
            LinkColor = AppTheme.Colors.PrimaryDeep,
            ActiveLinkColor = AppTheme.Colors.PrimaryFocus,
            LinkBehavior = LinkBehavior.HoverUnderline,
            Dock = DockStyle.Right,
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        lnkForgot.LinkClicked += async (_, _) => await HandleForgotPasswordAsync();
        forgotPanel.Controls.Add(lnkForgot);

        _btnSignIn = new AppButton
        {
            Variant = AppButtonVariant.LoginPrimary,
            Text = "Sign In",
            Font = AppTheme.Typography.CreateFont(13f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 49,
            Margin = new Padding(0, 24, 0, 0)
        };
        _btnSignIn.Click += async (_, _) => await HandleSignInAsync();

        cardLayout.Controls.Add(lblWelcome, 0, 0);
        cardLayout.Controls.Add(lblSub, 0, 1);
        cardLayout.Controls.Add(_errorBanner, 0, 2);
        cardLayout.Controls.Add(_txtEmail, 0, 3);
        cardLayout.Controls.Add(_txtPassword, 0, 4);
        cardLayout.Controls.Add(forgotPanel, 0, 5);
        cardLayout.Controls.Add(_btnSignIn, 0, 6);

        cardCenterHost.Controls.Add(cardLayout, 0, 1);
        card.Controls.Add(cardCenterHost);
        shadowHost.Controls.Add(card);
        rightHost.Controls.Add(shadowHost, 1, 1);

        layout.Controls.Add(leftPanel, 0, 0);
        layout.Controls.Add(rightHost, 1, 0);
        Controls.Add(layout);

        AcceptButton = _btnSignIn;
    }

    private void OnEmailChanged()
    {
        if (!_hasAttemptedSubmit && string.IsNullOrEmpty(_txtEmail.ErrorMessage))
        {
            return;
        }

        ApplyFieldError(_txtEmail, LoginFormValidator.ValidateEmail(_txtEmail.Text));
        if (_errorBanner.Visible)
        {
            ClearBannerError();
        }
    }

    private void OnPasswordChanged()
    {
        if (!_hasAttemptedSubmit && string.IsNullOrEmpty(_txtPassword.ErrorMessage))
        {
            return;
        }

        ApplyFieldError(_txtPassword, LoginFormValidator.ValidatePassword(_txtPassword.Text));
        if (_errorBanner.Visible)
        {
            ClearBannerError();
        }
    }

    private async Task HandleSignInAsync()
    {
        if (_isAuthenticating)
        {
            return;
        }

        _hasAttemptedSubmit = true;
        ClearBannerError();

        FormValidationResult validation = LoginFormValidator.Validate(_txtEmail.Text, _txtPassword.Text);
        ApplyFieldError(_txtEmail, validation.EmailError);
        ApplyFieldError(_txtPassword, validation.PasswordError);

        if (!validation.IsValid)
        {
            return;
        }

        SetAuthenticatingState(true);
        try
        {
            AuthResult result = await _authService.LoginAsync(
                new LoginRequest(_txtEmail.Text, _txtPassword.Text),
                Environment.MachineName);

            if (!result.Succeeded || result.User is null || string.IsNullOrWhiteSpace(result.SessionToken))
            {
                if (result.FailureReason == AuthFailureReason.MustChangePassword)
                {
                    using var modal = new Modals.FirstLoginPasswordModal(
                        _authService,
                        _txtEmail.Text.Trim(),
                        result.SupabaseAccessToken ?? string.Empty,
                        _txtPassword.Text);

                    if (modal.ShowDialog(this) == DialogResult.OK
                        && modal.CompletedAuthResult is { Succeeded: true, User: not null, SessionToken: not null } completed)
                    {
                        AppSession.SetSession(completed.User, completed.SessionToken, completed.SupabaseAccessToken, completed.SupabaseRefreshToken);
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                    return;
                }

                if (result.FailureReason == AuthFailureReason.ValidationFailed)
                {
                    result.FieldErrors.TryGetValue(AuthInputValidator.EmailField, out string? emailErr);
                    result.FieldErrors.TryGetValue(AuthInputValidator.PasswordField, out string? passErr);
                    ApplyFieldError(_txtEmail, emailErr);
                    ApplyFieldError(_txtPassword, passErr);
                    if (emailErr is null && passErr is null)
                    {
                        ShowBannerError(result.Message);
                    }
                }
                else
                {
                    ShowBannerError(string.IsNullOrWhiteSpace(result.Message)
                        ? AuthenticationService.InvalidCredentialsMessage
                        : result.Message);
                }

                return;
            }

            AppSession.SetSession(result.User, result.SessionToken, result.SupabaseAccessToken, result.SupabaseRefreshToken);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch
        {
            // Fail closed on any unexpected failure: never set DialogResult.OK.
            ShowBannerError(AuthenticationService.DatabaseUnavailableMessage);
        }
        finally
        {
            if (!IsDisposed)
            {
                SetAuthenticatingState(false);
            }
        }
    }

    private void SetAuthenticatingState(bool isAuthenticating)
    {
        _isAuthenticating = isAuthenticating;
        _btnSignIn.Enabled = !isAuthenticating;
        _btnSignIn.Text = isAuthenticating ? "Signing In..." : "Sign In";
        UseWaitCursor = isAuthenticating;
    }

    private static void ApplyFieldError(AppTextBox field, string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            field.ErrorMessage = string.Empty;
            field.Height = 56;
        }
        else
        {
            field.ErrorMessage = error;
            field.Height = 76;
        }
    }

    private void ShowBannerError(string message)
    {
        _lblBannerMessage.Text = message;
        _errorBanner.Visible = true;
    }

    private void ClearBannerError()
    {
        _lblBannerMessage.Text = string.Empty;
        _errorBanner.Visible = false;
    }

    private async Task HandleForgotPasswordAsync()
    {
        using var modal = new Modals.ResetPasswordModal();
        if (modal.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(modal.EmailAddress))
        {
            return;
        }

        var result = await _authService.SendPasswordRecoveryAsync(modal.EmailAddress);
        if (result.IsSuccess)
        {
            MessageBox.Show(
                this,
                "If an account exists for that email address, a password recovery link has been sent.",
                "Password Recovery",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        else
        {
            MessageBox.Show(
                this,
                result.Message,
                "Password Recovery",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }
}
