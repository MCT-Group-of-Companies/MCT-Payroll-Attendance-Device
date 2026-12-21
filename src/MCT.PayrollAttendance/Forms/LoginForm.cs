using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms;

/// <summary>
/// Split-screen Login form matching Figma FINAL UI (427:330 — Login).
/// </summary>
public class LoginForm : Form
{
    private readonly AppTextBox _txtEmail;
    private readonly AppTextBox _txtPassword;

    public LoginForm()
    {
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
        rightHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 640f));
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
            Padding = new Padding(64, 48, 64, 48),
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
            RowCount = 6,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        cardLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Welcome Back
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Subtitle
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
            Margin = new Padding(0, 14, 0, 0)
        };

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
            Margin = new Padding(0, 48, 0, 0)
        };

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
            Margin = new Padding(0, 28, 0, 0)
        };

        var forgotPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 26,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 14, 0, 0),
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
        lnkForgot.LinkClicked += (_, _) => RunForgotPasswordFlow();
        forgotPanel.Controls.Add(lnkForgot);

        var btnSignIn = new AppButton
        {
            Variant = AppButtonVariant.LoginPrimary,
            Text = "Sign In",
            Font = AppTheme.Typography.CreateFont(13f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 49,
            Margin = new Padding(0, 28, 0, 0)
        };
        btnSignIn.Click += (_, _) => HandleSignIn();

        cardLayout.Controls.Add(lblWelcome, 0, 0);
        cardLayout.Controls.Add(lblSub, 0, 1);
        cardLayout.Controls.Add(_txtEmail, 0, 2);
        cardLayout.Controls.Add(_txtPassword, 0, 3);
        cardLayout.Controls.Add(forgotPanel, 0, 4);
        cardLayout.Controls.Add(btnSignIn, 0, 5);

        var lblDefaultHint = new Label
        {
            Text = "Default Admin: admin@mct.com  /  admin123",
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextMuted,
            UseCompatibleTextRendering = true,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = false,
            Height = 22,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 14, 0, 0)
        };
        cardLayout.RowCount = 7;
        cardLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        cardLayout.Controls.Add(lblDefaultHint, 0, 6);

        cardCenterHost.Controls.Add(cardLayout, 0, 1);
        card.Controls.Add(cardCenterHost);
        shadowHost.Controls.Add(card);
        rightHost.Controls.Add(shadowHost, 1, 1);

        layout.Controls.Add(leftPanel, 0, 0);
        layout.Controls.Add(rightHost, 1, 0);
        Controls.Add(layout);

        AcceptButton = btnSignIn;
    }

    private async void HandleSignIn()
    {
        bool valid = true;
        if (string.IsNullOrWhiteSpace(_txtEmail.Text))
        {
            _txtEmail.ErrorMessage = "Email Address is required.";
            _txtEmail.Height = 76;
            valid = false;
        }
        else
        {
            _txtEmail.ErrorMessage = string.Empty;
            _txtEmail.Height = 56;
        }

        if (string.IsNullOrWhiteSpace(_txtPassword.Text))
        {
            _txtPassword.ErrorMessage = "Password is required.";
            _txtPassword.Height = 76;
            valid = false;
        }
        else
        {
            _txtPassword.ErrorMessage = string.Empty;
            _txtPassword.Height = 56;
        }

        if (!valid)
        {
            return;
        }

        bool authenticatedViaDb = false;
        try
        {
            if (await DbContextFactory.CanConnectAsync())
            {
                var authRepo = new AuthRepository();
                var user = await authRepo.AuthenticateAsync(_txtEmail.Text, _txtPassword.Text);
                if (user is null)
                {
                    _txtPassword.ErrorMessage = "Invalid email/username or password.";
                    _txtPassword.Height = 76;
                    return;
                }

                AppSession.SetUser(user);
                authenticatedViaDb = true;
            }
        }
        catch
        {
            // Database not configured yet; fall back to local AdminStore authentication.
        }

        if (!authenticatedViaDb)
        {
            var account = AdminStore.Shared.Authenticate(_txtEmail.Text, _txtPassword.Text);
            if (account is null)
            {
                _txtPassword.ErrorMessage = "Invalid email or password, or account is inactive.";
                _txtPassword.Height = 76;
                return;
            }

            SessionContext.SetCurrentUser(account);
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    private void RunForgotPasswordFlow()
    {
        while (true)
        {
            using var resetModal = new ResetPasswordModal();
            if (resetModal.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            using var verifyModal = new VerifyEmailModal(resetModal.EmailAddress);
            var verifyResult = verifyModal.ShowDialog(this);
            if (verifyResult == DialogResult.Retry)
            {
                continue;
            }

            if (verifyResult != DialogResult.OK)
            {
                return;
            }

            using var updatedModal = new PasswordUpdatedModal();
            updatedModal.ShowDialog(this);
            return;
        }
    }
}
