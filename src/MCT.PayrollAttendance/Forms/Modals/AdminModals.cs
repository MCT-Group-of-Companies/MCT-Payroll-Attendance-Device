using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Employees;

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
/// Modal for creating or renaming a Company in PostgreSQL.
/// </summary>
public sealed class CompanyEditorModal : BaseModalForm
{
    private readonly TextBox _txtName;
    private readonly CheckBox _chkActive;

    public string CompanyNameValue => _txtName.Text.Trim();
    public bool IsActiveValue => _chkActive.Checked;

    public CompanyEditorModal(CompanyDto? existing = null)
    {
        bool isEdit = existing is not null;
        Size = new Size(480, isEdit ? 270 : 300);

        var header = BuildUnifiedHeader(isEdit ? "Edit Company" : "Create Company");

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 16, 24, 16)
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        var lblName = new Label
        {
            Text = "Company Name *",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 6)
        };

        _txtName = new TextBox
        {
            Dock = DockStyle.Top,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            MaxLength = 50,
            Text = existing?.CompanyName ?? string.Empty
        };

        _chkActive = new CheckBox
        {
            Text = "Company is active",
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextDark,
            AutoSize = true,
            Checked = existing?.IsActive ?? true,
            Visible = !isEdit,
            Margin = new Padding(0, 12, 0, 0)
        };

        body.Controls.Add(lblName, 0, 0);
        body.Controls.Add(_txtName, 0, 1);
        body.Controls.Add(_chkActive, 0, 2);

        var footer = AdminModalLayoutHelper.BuildFooterBar(this, isEdit ? "Save Changes" : "Create Company", () =>
        {
            if (string.IsNullOrWhiteSpace(CompanyNameValue))
            {
                MessageBox.Show(this, "Company name is required.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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

/// <summary>
/// Modal for creating or updating ADMIN and SUPERVISOR accounts with multi-company assignments.
/// </summary>
public sealed class UserAccountEditorModal : BaseModalForm
{
    private readonly TextBox _txtCode;
    private readonly TextBox _txtName;
    private readonly TextBox _txtEmail;
    private readonly ComboBox _cboRole;
    private readonly TextBox _txtPassword;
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
        Size = new Size(560, 560);

        var header = BuildUnifiedHeader(isEdit ? "Edit User Account" : "Create User Account");

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 5,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(20, 12, 20, 12)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _txtCode = new TextBox
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            PlaceholderText = "Auto (ADM-001 / SUP-001)",
            Text = existing?.EmployeeCode ?? string.Empty,
            ReadOnly = isEdit
        };

        _txtName = new TextBox
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            Text = existing?.FullName ?? string.Empty
        };

        _txtEmail = new TextBox
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            Text = existing?.Email ?? string.Empty
        };

        _cboRole = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular)
        };
        _cboRole.Items.AddRange([AuthRepository.RoleSupervisor, AuthRepository.RoleAdmin]);
        _cboRole.SelectedItem = existing?.Role ?? AuthRepository.RoleSupervisor;

        _txtPassword = new TextBox
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            UseSystemPasswordChar = true,
            PlaceholderText = isEdit ? "Leave blank to keep current password" : "Min 8 characters"
        };

        _chkActive = new CheckBox
        {
            Text = "Account is active",
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextDark,
            AutoSize = true,
            Checked = existing is null || string.Equals(existing.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase),
            Margin = new Padding(6, 22, 0, 0)
        };

        _chkCompanies = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            Height = 130,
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

        grid.Controls.Add(MakeField("Employee Code (Optional)", _txtCode), 0, 0);
        grid.Controls.Add(MakeField("Role *", _cboRole), 1, 0);
        grid.Controls.Add(MakeField("Full Name *", _txtName), 0, 1);
        grid.Controls.Add(MakeField("Email Address *", _txtEmail), 1, 1);
        grid.Controls.Add(MakeField(isEdit ? "Reset Password (Optional)" : "Password *", _txtPassword), 0, 2);
        grid.Controls.Add(_chkActive, 1, 2);

        var companiesField = MakeField("Assigned Companies (Supervisors only)", _chkCompanies);
        grid.SetColumnSpan(companiesField, 2);
        grid.Controls.Add(companiesField, 0, 3);

        var footer = AdminModalLayoutHelper.BuildFooterBar(this, isEdit ? "Save Changes" : "Create Account", () =>
        {
            if (string.IsNullOrWhiteSpace(FullNameValue) || string.IsNullOrWhiteSpace(EmailValue))
            {
                MessageBox.Show(this, "Full name and email are required.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!isEdit && (string.IsNullOrEmpty(PasswordValue) || PasswordValue.Length < 8))
            {
                MessageBox.Show(this, "Password must be at least 8 characters long.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 2, 4, 6), Height = input is CheckedListBox ? 160 : 62 };
        var lbl = new Label
        {
            Text = label,
            Dock = DockStyle.Top,
            Height = 20,
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark
        };
        panel.Controls.Add(input);
        panel.Controls.Add(lbl);
        return panel;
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
        Size = new Size(480, 310);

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
