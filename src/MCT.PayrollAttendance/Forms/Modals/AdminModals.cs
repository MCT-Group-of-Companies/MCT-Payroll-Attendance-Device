using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Forms.Modals;

internal static class AdminModalLayoutHelper
{
    public static Panel BuildFooterBar(Form form, string primaryText, Action onPrimary)
    {
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 62,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(20, 12, 20, 12)
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Cancel",
            Size = new Size(96, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnCancel.Click += (_, _) =>
        {
            form.DialogResult = DialogResult.Cancel;
            form.Close();
        };

        var btnPrimary = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.Button,
            Text = primaryText,
            Size = new Size(148, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold)
        };
        btnPrimary.Click += (_, _) => onPrimary();

        flow.Controls.Add(btnCancel);
        flow.Controls.Add(btnPrimary);
        footer.Controls.Add(flow);
        return footer;
    }
}

/// <summary>
/// Modal for creating or updating ADMIN and SUPERVISOR accounts with multi-company assignments.
/// </summary>
public sealed class UserAccountEditorModal : BaseModalForm
{
    private readonly AppTextBox _txtCode;
    private readonly AppTextBox _txtName;
    private readonly AppTextBox _txtEmail;
    private readonly ComboBox _cboRole;
    private readonly AppTextBox _txtPassword;
    private readonly CheckedListBox _chkCompanies;
    private readonly CheckBox _chkActive;
    private readonly IReadOnlyList<CompanyDto> _companies;

    public string? EmployeeCodeValue => string.IsNullOrWhiteSpace(_txtCode.Text) ? null : _txtCode.Text.Trim();
    public string FullNameValue => _txtName.Text.Trim();
    public string EmailValue => _txtEmail.Text.Trim();
    public string RoleValue => _cboRole.SelectedItem?.ToString() ?? AuthRepository.RoleSupervisor;
    public string? PasswordValue => string.IsNullOrEmpty(_txtPassword.Text) ? null : _txtPassword.Text;
    public bool IsActiveValue => _chkActive.Checked;

    public IReadOnlyList<long> SelectedCompanyIds
    {
        get
        {
            var ids = new List<long>();
            foreach (int idx in _chkCompanies.CheckedIndices)
            {
                if (idx >= 0 && idx < _companies.Count)
                {
                    ids.Add(_companies[idx].CompanyId);
                }
            }
            return ids;
        }
    }

    public UserAccountEditorModal(IReadOnlyList<CompanyDto> activeCompanies, UserAccountDto? existing = null)
    {
        _companies = activeCompanies;
        bool isEdit = existing is not null;
        Size = new Size(600, 680);
        MinimumSize = new Size(560, 650);

        var header = BuildUnifiedHeader(isEdit ? "Edit User Account" : "Create User Account");

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(20, 14, 20, 14)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 84f));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 84f));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 84f));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _txtCode = new AppTextBox
        {
            LabelText = "Employee Code (Optional)",
            InputMode = AppInputMode.EmployeeCode,
            IsRequired = false,
            MaxLength = 50,
            PlaceholderText = "Auto (ADM-001 / SUP-001)",
            Text = existing?.EmployeeCode ?? string.Empty,
            ReadOnly = isEdit,
            Dock = DockStyle.Fill,
            Height = 76,
            BoxHeight = 36,
            Margin = new Padding(4, 2, 4, 4)
        };

        _txtName = new AppTextBox
        {
            LabelText = "Full Name *",
            IsRequired = true,
            MaxLength = 100,
            Text = existing?.FullName ?? string.Empty,
            Dock = DockStyle.Fill,
            Height = 76,
            BoxHeight = 36,
            Margin = new Padding(4, 2, 4, 4)
        };

        _txtEmail = new AppTextBox
        {
            LabelText = "Email Address *",
            InputMode = AppInputMode.Email,
            IsRequired = true,
            MaxLength = 100,
            Text = existing?.Email ?? string.Empty,
            Dock = DockStyle.Fill,
            Height = 76,
            BoxHeight = 36,
            Margin = new Padding(4, 2, 4, 4)
        };

        _cboRole = new ComboBox
        {
            Dock = DockStyle.Top,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular)
        };
        _cboRole.Items.AddRange([AuthRepository.RoleSupervisor, AuthRepository.RoleAdmin]);
        _cboRole.SelectedItem = existing?.Role ?? AuthRepository.RoleSupervisor;

        _txtPassword = new AppTextBox
        {
            LabelText = isEdit ? "Reset Password (Optional)" : "Password *",
            IsRequired = !isEdit,
            MaxLength = AuthInputValidator.MaxPasswordLength,
            UseSystemPasswordChar = true,
            ShowPasswordToggle = true,
            PlaceholderText = isEdit ? "Leave blank to keep current password" : "Min 8 characters",
            Dock = DockStyle.Fill,
            Height = 76,
            BoxHeight = 36,
            Margin = new Padding(4, 2, 4, 4)
        };
        _txtPassword.CustomValidator = raw =>
        {
            if (isEdit && string.IsNullOrEmpty(raw))
            {
                return null;
            }
            return AuthInputValidator.ValidatePassword(raw);
        };

        _chkActive = new CheckBox
        {
            Text = "Account is active",
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextDark,
            AutoSize = true,
            Checked = existing is null || string.Equals(existing.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase),
            Margin = new Padding(6, 28, 0, 0)
        };

        _chkCompanies = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            IntegralHeight = false,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            BorderStyle = BorderStyle.FixedSingle
        };

        var existingSet = existing?.AssignedCompanies.Select(c => c.CompanyId).ToHashSet() ?? [];
        for (int i = 0; i < _companies.Count; i++)
        {
            _chkCompanies.Items.Add(_companies[i].CompanyName, existingSet.Contains(_companies[i].CompanyId));
        }

        _cboRole.SelectedIndexChanged += (_, _) =>
        {
            bool isSupervisor = string.Equals(RoleValue, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);
            _chkCompanies.Enabled = isSupervisor;
        };
        _chkCompanies.Enabled = string.Equals(RoleValue, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);

        grid.Controls.Add(_txtCode, 0, 0);
        grid.Controls.Add(MakeField("Role *", _cboRole), 1, 0);
        grid.Controls.Add(_txtName, 0, 1);
        grid.Controls.Add(_txtEmail, 1, 1);
        grid.Controls.Add(_txtPassword, 0, 2);
        grid.Controls.Add(_chkActive, 1, 2);

        var companiesField = MakeField("Assigned Companies (Supervisors only)", _chkCompanies);
        grid.SetColumnSpan(companiesField, 2);
        grid.Controls.Add(companiesField, 0, 3);

        var footer = AdminModalLayoutHelper.BuildFooterBar(this, isEdit ? "Save Changes" : "Create Account", () =>
        {
            bool valid = _txtCode.Validate();
            valid &= _txtName.Validate();
            valid &= _txtEmail.Validate();
            valid &= _txtPassword.Validate();
            if (!valid)
            {
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        });

        Controls.Add(grid);
        Controls.Add(footer);
        Controls.Add(header);
    }

    private static Panel MakeField(string label, Control input)
    {
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 2, 4, 6) };
        if (input is not CheckedListBox)
        {
            input.Dock = DockStyle.Top;
        }
        var lbl = new Label
        {
            Text = label,
            Dock = DockStyle.Top,
            AutoSize = true,
            UseCompatibleTextRendering = true,
            Padding = new Padding(0, 0, 0, 4),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark
        };
        panel.Controls.Add(input);
        panel.Controls.Add(lbl);
        return panel;
    }
}

/// <summary>
/// Summary modal displayed after a new ADMIN or SUPERVISOR user account is created.
/// </summary>
public sealed class UserAccountCreatedModal : BaseModalForm
{
    public UserAccountCreatedModal(UserAccountDto createdAccount)
    {
        Width = 540;
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader("User Account Created", asBadge: false);

        var btnDone = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Done",
            Size = new Size(140, 40),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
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
            Padding = new Padding(24, 16, 24, 16)
        };

        bool isActive = string.Equals(createdAccount.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
        var lblSubtitle = new Label
        {
            Text = isActive
                ? "The user account has been created and is ready to use."
                : "The user account was created with an INACTIVE status because no active companies were assigned.",
            Dock = DockStyle.Top,
            AutoSize = true,
            MaximumSize = new Size(492, 0),
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            Padding = new Padding(0, 0, 0, 14)
        };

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
            RowCount = 6,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        summaryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
        summaryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
        for (int i = 0; i < 6; i++)
        {
            summaryGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        string companiesText = createdAccount.AssignedCompanies.Count > 0
            ? string.Join(", ", createdAccount.AssignedCompanies.Select(c => c.CompanyName))
            : string.Equals(createdAccount.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase)
                ? "All Companies (Admin)"
                : "None assigned";

        AddSummaryRow(summaryGrid, 0, "Employee Code", createdAccount.EmployeeCode, boldValue: true);
        AddSummaryRow(summaryGrid, 1, "Full Name", createdAccount.FullName, boldValue: true);
        AddSummaryRow(summaryGrid, 2, "Email Address", createdAccount.Email, boldValue: false);
        AddSummaryRow(summaryGrid, 3, "Role", createdAccount.Role, boldValue: false);
        AddSummaryRow(summaryGrid, 4, "Status", createdAccount.Status, boldValue: true, valueColor: isActive ? AppTheme.Colors.StatusActiveFg : AppTheme.Colors.ErrorText);
        AddSummaryRow(summaryGrid, 5, "Assigned Companies", companiesText, boldValue: false);

        summaryCard.Controls.Add(summaryGrid);
        body.Controls.Add(summaryCard);
        body.Controls.Add(lblSubtitle);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = btnDone;
        CancelButton = btnDone;

        PerformLayout();
        int contentHeight = header.Height
            + footer.Height
            + body.Padding.Vertical
            + lblSubtitle.GetPreferredSize(new Size(492, 0)).Height
            + summaryCard.GetPreferredSize(new Size(492, 0)).Height
            + 24;
        int targetHeight = Math.Max(430, contentHeight);
        Size = new Size(540, targetHeight);
        MinimumSize = new Size(500, targetHeight);
    }

    private static void AddSummaryRow(
        TableLayoutPanel grid,
        int rowIndex,
        string label,
        string value,
        bool boldValue,
        Color? valueColor = null)
    {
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
            Text = value,
            AutoSize = true,
            MaximumSize = new Size(272, 0),
            Dock = DockStyle.Top,
            UseCompatibleTextRendering = true,
            UseMnemonic = false,
            Font = AppTheme.Typography.CreateFont(9.8f, boldValue ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = valueColor ?? AppTheme.Colors.TextPrimary,
            Padding = new Padding(0, 5, 0, 5)
        };

        grid.Controls.Add(lblKey, 0, rowIndex);
        grid.Controls.Add(lblVal, 1, rowIndex);
    }
}

/// <summary>
/// Admin-only modal for reassigning an ACTIVE or INACTIVE regular employee to an active company.
/// </summary>
public sealed class ReassignEmployeeCompanyModal : BaseModalForm
{
    private readonly ComboBox _cboCompany;
    private readonly CheckBox _chkKeepInactive;
    private readonly IReadOnlyList<CompanyDto> _companies;

    public long SelectedCompanyId => _cboCompany.SelectedIndex >= 0 && _cboCompany.SelectedIndex < _companies.Count
        ? _companies[_cboCompany.SelectedIndex].CompanyId
        : 0;

    public bool KeepInactive => _chkKeepInactive.Checked;

    public ReassignEmployeeCompanyModal(EmployeeDto employee, IReadOnlyList<CompanyDto> activeCompanies)
    {
        _companies = activeCompanies;
        Size = new Size(520, 340);
        MinimumSize = new Size(480, 320);

        var header = BuildUnifiedHeader("Reassign Employee Company");

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 14, 24, 14)
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        var lblInfo = new Label
        {
            Text = $"{employee.EmployeeName} ({employee.EmployeeCode}) · Current: {employee.CompanyName}",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10)
        };

        var lbl = new Label
        {
            Text = "Target Active Company *",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 6)
        };

        _cboCompany = new ComboBox
        {
            Dock = DockStyle.Top,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular)
        };

        int selectedIdx = 0;
        for (int i = 0; i < _companies.Count; i++)
        {
            _cboCompany.Items.Add(_companies[i].CompanyName);
            if (employee.CompanyId.HasValue && _companies[i].CompanyId == employee.CompanyId.Value)
            {
                selectedIdx = i;
            }
        }
        if (_cboCompany.Items.Count > 0)
        {
            _cboCompany.SelectedIndex = selectedIdx;
        }

        _chkKeepInactive = new CheckBox
        {
            Text = "Keep employee INACTIVE after reassignment",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            AutoSize = true,
            Checked = false,
            Visible = string.Equals(employee.Status, "INACTIVE", StringComparison.OrdinalIgnoreCase),
            Margin = new Padding(0, 12, 0, 0)
        };

        body.Controls.Add(lblInfo, 0, 0);
        body.Controls.Add(lbl, 0, 1);
        body.Controls.Add(_cboCompany, 0, 2);
        body.Controls.Add(_chkKeepInactive, 0, 3);

        var footer = AdminModalLayoutHelper.BuildFooterBar(this, "Reassign Company", () =>
        {
            if (SelectedCompanyId <= 0)
            {
                MessageBox.Show(this, "Select an active company.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        });

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);
    }
}
