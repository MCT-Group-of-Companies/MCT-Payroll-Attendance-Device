using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Validation;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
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
/// Modal for creating or updating ADMIN and SUPERVISOR accounts with multi-company assignments,
/// async submission, busy state, and inline error feedback.
/// </summary>
public sealed class UserAccountEditorModal : BaseModalForm
{
    private const string DefaultSubmitErrorMessage = "Unable to save user account. Please try again.";

    private readonly Func<CreateUserRequest, Task<ServiceResult<UserAccountDto>>>? _onCreateAsync;
    private readonly Func<UpdateUserRequest, Task<ServiceResult<UserAccountDto>>>? _onUpdateAsync;
    private readonly bool _isEdit;
    private readonly string _primaryText;
    private readonly string _busyText;
    private readonly TextBox _txtCode;
    private readonly TextBox _txtName;
    private readonly TextBox _txtEmail;
    private readonly ComboBox _cboRole;
    private readonly CheckedListBox _chkCompanies;
    private readonly CheckBox _chkActive;
    private readonly EmployeePayrollFieldsControl _payrollFields;
    private readonly Panel _errorBanner;
    private readonly Label _lblErrorBanner;
    private readonly AppButton _btnCancel;
    private readonly AppButton _btnPrimary;
    private readonly IReadOnlyList<CompanyDto> _companies;
    private bool _isSubmitting;

    public string? EmployeeCodeValue => string.IsNullOrWhiteSpace(_txtCode.Text) ? null : _txtCode.Text.Trim();
    public string FullNameValue => _txtName.Text.Trim();
    public string EmailValue => _txtEmail.Text.Trim();
    public string RoleValue => _cboRole.SelectedItem?.ToString() ?? AuthRepository.RoleSupervisor;
    public bool IsActiveValue => _chkActive.Checked;
    public ServiceResult<UserAccountDto>? LastResult { get; private set; }
    public UserAccountDto? SavedUser { get; private set; }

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

    public UserAccountEditorModal(
        IReadOnlyList<CompanyDto> activeCompanies,
        UserAccountDto? existing = null,
        Func<CreateUserRequest, Task<ServiceResult<UserAccountDto>>>? onCreateAsync = null,
        Func<UpdateUserRequest, Task<ServiceResult<UserAccountDto>>>? onUpdateAsync = null)
    {
        _companies = activeCompanies;
        _isEdit = existing is not null;
        _onCreateAsync = onCreateAsync;
        _onUpdateAsync = onUpdateAsync;
        _primaryText = _isEdit ? "Save Changes" : "Create Account";
        _busyText = _isEdit ? "Saving..." : "Creating...";

        Size = new Size(780, 920);
        MinimumSize = new Size(660, 680);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader(_isEdit ? "Edit User Account" : "Create User Account");

        _btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Cancel",
            Size = new Size(108, 40),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
        };
        _btnCancel.Click += (_, _) =>
        {
            if (_isSubmitting) return;
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _btnPrimary = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = _primaryText,
            Size = new Size(164, 40),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(10, 0, 0, 0)
        };
        _btnPrimary.Click += async (_, _) => await SubmitAsync();

        var footer = BuildUnifiedFooter(_btnCancel, _btnPrimary);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(22, 12, 22, 10),
            AutoScroll = true
        };

        _errorBanner = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            MinimumSize = new Size(0, 38),
            BackColor = AppTheme.Colors.StatusLateBg,
            Padding = new Padding(12, 8, 12, 8),
            Margin = new Padding(0, 0, 0, 10),
            Visible = false
        };
        _lblErrorBanner = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            MaximumSize = new Size(690, 0),
            Font = AppTheme.Typography.CreateFont(9.2f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        _errorBanner.Controls.Add(_lblErrorBanner);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = _isEdit ? 4 : 5,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(0, 4, 0, 4)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _txtCode = new TextBox
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            PlaceholderText = "Auto (ADM-001 / SUP-001)",
            Text = existing?.EmployeeCode ?? string.Empty,
            ReadOnly = !_isEdit,
            Enabled = _isEdit
        };
        _txtCode.TextChanged += (_, _) => ClearError();

        _txtName = new TextBox
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            Text = existing?.FullName ?? string.Empty
        };
        _txtName.TextChanged += (_, _) => ClearError();

        _txtEmail = new TextBox
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            Text = existing?.Email ?? string.Empty
        };
        _txtEmail.TextChanged += (_, _) => ClearError();

        _cboRole = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular)
        };
        _cboRole.Items.AddRange([AuthRepository.RoleSupervisor, AuthRepository.RoleAdmin]);
        _cboRole.SelectedItem = existing?.Role ?? AuthRepository.RoleSupervisor;
        _cboRole.SelectedIndexChanged += (_, _) => ClearError();

        _chkActive = new CheckBox
        {
            Text = "Account is active",
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextDark,
            AutoSize = true,
            Checked = existing is null || string.Equals(existing.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase),
            Margin = new Padding(6, 10, 0, 4)
        };
        _chkActive.CheckedChanged += (_, _) => ClearError();

        _chkCompanies = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            Height = 110,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            BorderStyle = BorderStyle.FixedSingle
        };
        _chkCompanies.ItemCheck += (_, _) => ClearError();

        var existingSet = existing?.AssignedCompanies.Select(c => c.CompanyId).ToHashSet() ?? [];
        for (int i = 0; i < _companies.Count; i++)
        {
            _chkCompanies.Items.Add(_companies[i].CompanyName, existingSet.Contains(_companies[i].CompanyId));
        }

        grid.Controls.Add(MakeField(_isEdit ? "Employee Code *" : "Employee Code (Auto-generated)", _txtCode), 0, 0);
        grid.Controls.Add(MakeField("Role *", _cboRole), 1, 0);
        grid.Controls.Add(MakeField("Full Name *", _txtName), 0, 1);
        grid.Controls.Add(MakeField("Email Address *", _txtEmail), 1, 1);

        if (!_isEdit)
        {
            var notice = new Label
            {
                Text = "A strong 72-hour temporary password will be generated and emailed to the user when the account is active.",
                Font = AppTheme.Typography.CreateFont(9f, FontStyle.Regular),
                ForeColor = AppTheme.Colors.TextSecondary,
                BackColor = AppTheme.Colors.SurfaceMuted,
                Padding = new Padding(10, 8, 10, 8),
                AutoSize = false,
                Height = 46,
                Dock = DockStyle.Fill,
                Margin = new Padding(4, 4, 4, 6)
            };
            grid.SetColumnSpan(notice, 2);
            grid.Controls.Add(notice, 0, 2);
            grid.Controls.Add(_chkActive, 0, 3);
        }
        else
        {
            grid.Controls.Add(_chkActive, 0, 2);
        }

        var companiesField = MakeField("Assigned Companies *", _chkCompanies);
        grid.SetColumnSpan(companiesField, 2);
        grid.Controls.Add(companiesField, 0, _isEdit ? 3 : 4);

        _payrollFields = new EmployeePayrollFieldsControl();
        _payrollFields.FieldsChanged += (_, _) => ClearError();

        if (existing is not null)
        {
            _payrollFields.LoadValues(
                existing.BasicSalary,
                existing.Shift,
                existing.DateHired == default ? DateTime.Today : existing.DateHired.ToDateTime(TimeOnly.MinValue),
                EmployeeDirectoryService.ParseWorkingDays(existing.WorkingDays),
                existing.HasSss, existing.SssAmount,
                existing.HasPhilHealth, existing.PhilHealthAmount,
                existing.HasPagIbig, existing.PagIbigAmount,
                existing.HasCashBond, existing.CashBondAmount,
                existing.HasOthers, existing.OthersAmount,
                existing.HasWithholdingTax, existing.WithholdingTaxAmount);
        }
        else
        {
            _payrollFields.LoadDefaults();
        }

        body.Controls.Add(_payrollFields);
        body.Controls.Add(grid);
        body.Controls.Add(_errorBanner);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = _btnPrimary;
        CancelButton = _btnCancel;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape && _isSubmitting)
        {
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_isSubmitting)
        {
            e.Cancel = true;
            return;
        }

        base.OnFormClosing(e);
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        ClearError();

        EmployeeFormValidationResult validation = EmployeeFormValidator.Validate(
            rawEmployeeCode: _isEdit ? _txtCode.Text : string.Empty,
            rawFullName: FullNameValue,
            rawEmail: EmailValue,
            selectedCompanyIds: SelectedCompanyIds,
            selectedShift: _payrollFields.SelectedShift,
            selectedStatus: IsActiveValue ? "Active" : "Inactive",
            rawBasicSalary: _payrollFields.BasicSalaryText,
            dateHired: _payrollFields.DateHired,
            workingDays: _payrollFields.WorkingDays,
            hasSss: _payrollFields.HasSss,
            rawSssAmount: _payrollFields.SssAmountText,
            hasPhilHealth: _payrollFields.HasPhilHealth,
            rawPhilHealthAmount: _payrollFields.PhilHealthAmountText,
            hasPagIbig: _payrollFields.HasPagIbig,
            rawPagIbigAmount: _payrollFields.PagIbigAmountText,
            hasCashBond: _payrollFields.HasCashBond,
            rawCashBondAmount: _payrollFields.CashBondAmountText,
            hasOthers: _payrollFields.HasOthers,
            rawOthersAmount: _payrollFields.OthersAmountText,
            hasWithholdingTax: _payrollFields.HasWithholdingTax,
            rawWithholdingTaxAmount: _payrollFields.WithholdingTaxAmountText,
            isEditMode: _isEdit,
            requireEmployeeCode: _isEdit,
            requireEmail: true);

        _payrollFields.ApplyValidationErrors(validation);

        if (!validation.IsValid || validation.Input is null)
        {
            string? firstError = validation.EmployeeCodeError
                ?? validation.FullNameError
                ?? validation.EmailError
                ?? validation.CompanyError
                ?? validation.BasicSalaryError
                ?? validation.ShiftError
                ?? validation.DateHiredError
                ?? validation.WorkingDaysError
                ?? validation.SssAmountError
                ?? validation.PhilHealthAmountError
                ?? validation.PagIbigAmountError
                ?? validation.CashBondAmountError
                ?? validation.OthersAmountError
                ?? validation.WithholdingTaxAmountError
                ?? "Please check the required fields.";

            ShowError(firstError);
            return;
        }

        EmployeeFormInput input = validation.Input;
        bool hasAsyncHandler = _isEdit ? _onUpdateAsync is not null : _onCreateAsync is not null;
        if (!hasAsyncHandler)
        {
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        SetBusy(true);
        try
        {
            string workingDaysStr = EmployeeDirectoryService.FormatWorkingDays(input.WorkingDays);
            string shiftUpper = input.Shift.ToUpperInvariant();

            ServiceResult<UserAccountDto> result = _isEdit
                ? await _onUpdateAsync!(new UpdateUserRequest(
                    FullName: input.FullName,
                    Email: input.Email!,
                    Role: RoleValue,
                    AssignedCompanyIds: input.CompanyIds,
                    IsActive: IsActiveValue,
                    EmployeeCode: input.EmployeeCode,
                    BasicSalary: input.BasicSalary,
                    Shift: shiftUpper,
                    DateHired: input.DateHired,
                    WorkingDays: workingDaysStr,
                    HasSss: input.HasSss,
                    SssAmount: input.SssAmount,
                    HasPhilHealth: input.HasPhilHealth,
                    PhilHealthAmount: input.PhilHealthAmount,
                    HasPagIbig: input.HasPagIbig,
                    PagIbigAmount: input.PagIbigAmount,
                    HasCashBond: input.HasCashBond,
                    CashBondAmount: input.CashBondAmount,
                    HasOthers: input.HasOthers,
                    OthersAmount: input.OthersAmount,
                    HasWithholdingTax: input.HasWithholdingTax,
                    WithholdingTaxAmount: input.WithholdingTaxAmount))
                : await _onCreateAsync!(new CreateUserRequest(
                    EmployeeCode: string.Empty,
                    FullName: input.FullName,
                    Email: input.Email!,
                    Role: RoleValue,
                    AssignedCompanyIds: input.CompanyIds,
                    IsActive: IsActiveValue,
                    BasicSalary: input.BasicSalary,
                    Shift: shiftUpper,
                    DateHired: input.DateHired,
                    WorkingDays: workingDaysStr,
                    HasSss: input.HasSss,
                    SssAmount: input.SssAmount,
                    HasPhilHealth: input.HasPhilHealth,
                    PhilHealthAmount: input.PhilHealthAmount,
                    HasPagIbig: input.HasPagIbig,
                    PagIbigAmount: input.PagIbigAmount,
                    HasCashBond: input.HasCashBond,
                    CashBondAmount: input.CashBondAmount,
                    HasOthers: input.HasOthers,
                    OthersAmount: input.OthersAmount,
                    HasWithholdingTax: input.HasWithholdingTax,
                    WithholdingTaxAmount: input.WithholdingTaxAmount));

            LastResult = result;

            if (result.IsSuccess)
            {
                SavedUser = result.Data;
                SetBusy(false);
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (result.ErrorCode == ServiceErrorCode.SessionInvalidated
                || result.ErrorCode == ServiceErrorCode.Forbidden
                || result.ErrorCode == ServiceErrorCode.CompanyRevoked)
            {
                SetBusy(false);
                DialogResult = DialogResult.Abort;
                Close();
                return;
            }

            ShowError(string.IsNullOrWhiteSpace(result.Message)
                ? DefaultSubmitErrorMessage
                : result.Message);
        }
        catch (Exception)
        {
            ShowError(DefaultSubmitErrorMessage);
        }
        finally
        {
            if (!IsDisposed && _isSubmitting)
            {
                SetBusy(false);
            }
        }
    }

    private void SetBusy(bool busy)
    {
        _isSubmitting = busy;
        _txtCode.Enabled = !busy && _isEdit;
        _txtName.Enabled = !busy;
        _txtEmail.Enabled = !busy;
        _cboRole.Enabled = !busy;
        _chkActive.Enabled = !busy;
        _chkCompanies.Enabled = !busy;
        _payrollFields.SetBusy(busy);
        _btnCancel.Enabled = !busy;
        _btnPrimary.Enabled = !busy;
        _btnPrimary.Text = busy ? _busyText : _primaryText;
    }

    private void ShowError(string message)
    {
        _lblErrorBanner.Text = string.IsNullOrWhiteSpace(message) ? DefaultSubmitErrorMessage : message;
        _errorBanner.Visible = true;
    }

    private void ClearError()
    {
        _payrollFields.ClearErrors();
        if (!_errorBanner.Visible && string.IsNullOrEmpty(_lblErrorBanner.Text))
        {
            return;
        }

        _errorBanner.Visible = false;
        _lblErrorBanner.Text = string.Empty;
    }

    private static Panel MakeField(string label, Control input)
    {
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 2, 4, 6), Height = input is CheckedListBox ? 142 : 62 };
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
/// Admin-only modal for reassigning an EMPLOYEE, SUPERVISOR, or ADMIN to one or more active companies.
/// </summary>
public sealed class ReassignEmployeeCompanyModal : BaseModalForm
{
    private readonly CheckedListBox _chkCompanies;
    private readonly CheckBox _chkKeepInactive;
    private readonly IReadOnlyList<CompanyDto> _companies;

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

    public bool KeepInactive => _chkKeepInactive.Checked;

    public ReassignEmployeeCompanyModal(EmployeeDto employee, IReadOnlyList<CompanyDto> activeCompanies)
        : this(
            employee.EmployeeName,
            employee.EmployeeCode,
            employee.Role,
            employee.Status,
            employee.CompanyNames,
            employee.AssignedCompanies.Select(c => c.CompanyId).ToHashSet(),
            activeCompanies)
    {
    }

    public ReassignEmployeeCompanyModal(UserAccountDto user, IReadOnlyList<CompanyDto> activeCompanies)
        : this(
            user.FullName,
            user.EmployeeCode,
            user.Role,
            user.Status,
            user.AssignedCompanies.Count > 0 ? string.Join(", ", user.AssignedCompanies.Select(c => c.CompanyName)) : "Unassigned",
            user.AssignedCompanies.Select(c => c.CompanyId).ToHashSet(),
            activeCompanies)
    {
    }

    private ReassignEmployeeCompanyModal(
        string employeeName,
        string employeeCode,
        string role,
        string status,
        string currentCompaniesText,
        HashSet<long> currentCompanyIds,
        IReadOnlyList<CompanyDto> activeCompanies)
    {
        _companies = activeCompanies;
        Size = new Size(520, 410);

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
            Text = $"{employeeName} ({employeeCode}) · Current: {currentCompaniesText}",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            AutoSize = true,
            MaximumSize = new Size(460, 0),
            Margin = new Padding(0, 0, 0, 10)
        };

        var lbl = new Label
        {
            Text = "Target Active Companies *",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 6)
        };

        _chkCompanies = new CheckedListBox
        {
            Dock = DockStyle.Top,
            CheckOnClick = true,
            Height = 150,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            BorderStyle = BorderStyle.FixedSingle
        };

        for (int i = 0; i < _companies.Count; i++)
        {
            _chkCompanies.Items.Add(_companies[i].CompanyName, currentCompanyIds.Contains(_companies[i].CompanyId));
        }

        bool showKeepInactive = string.Equals(role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase)
            && string.Equals(status, "INACTIVE", StringComparison.OrdinalIgnoreCase);

        _chkKeepInactive = new CheckBox
        {
            Text = "Keep employee INACTIVE after reassignment",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            AutoSize = true,
            Checked = false,
            Visible = showKeepInactive,
            Margin = new Padding(0, 12, 0, 0)
        };

        body.Controls.Add(lblInfo, 0, 0);
        body.Controls.Add(lbl, 0, 1);
        body.Controls.Add(_chkCompanies, 0, 2);
        body.Controls.Add(_chkKeepInactive, 0, 3);

        var footer = AdminModalLayoutHelper.BuildFooterBar(this, "Reassign Company", () =>
        {
            if (SelectedCompanyIds.Count == 0)
            {
                MessageBox.Show(this, "Select at least one active company.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
