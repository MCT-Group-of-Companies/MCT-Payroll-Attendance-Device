using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Validation;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Employees;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Modal dialog for adding or editing an employee record with multi-company selection,
/// optional custom employee code on add, editable employee code on edit, withholding tax, and async validation/persistence.
/// </summary>
public class AddEmployeeModal : BaseModalForm
{
    private readonly AppTextBox _txtEmployeeCode;
    private readonly AppTextBox _txtFullName;
    private readonly AppTextBox _txtEmail;
    private readonly FilterDropdown _cmbStatus;
    private readonly CheckedListBox _chkCompanies;
    private readonly Label _lblCompanyError;
    private readonly EmployeePayrollFieldsControl _payrollFields;
    private readonly Panel _errorBanner;
    private readonly Label _lblErrorBanner;
    private readonly AppButton _btnCancel;
    private readonly AppButton _btnSave;
    private readonly string _nextEmployeeId;
    private readonly EmployeeRecord? _existingEmployee;
    private readonly bool _isEditMode;
    private readonly bool _lockCompany;
    private readonly IReadOnlyList<AssignedCompanyInfo> _availableCompanies;
    private readonly IReadOnlySet<long>? _supervisorAssignedCompanyIds;
    private readonly Func<EmployeeFormInput, Task<ServiceResult<EmployeeDto>>>? _onSubmitAsync;
    private bool _isSubmitting;

    public EmployeeRecord? CreatedEmployee { get; private set; }
    public ServiceResult<EmployeeDto>? LastResult { get; private set; }

    public AddEmployeeModal(
        string nextEmployeeId,
        EmployeeRecord? existingEmployee = null,
        IReadOnlyList<AssignedCompanyInfo>? availableCompanies = null,
        bool lockCompany = false,
        Func<EmployeeFormInput, Task<ServiceResult<EmployeeDto>>>? onSubmitAsync = null,
        IReadOnlyCollection<long>? supervisorAssignedCompanyIds = null,
        long? activeCompanyId = null)
    {
        _nextEmployeeId = existingEmployee?.EmployeeId ?? nextEmployeeId;
        _existingEmployee = existingEmployee;
        _isEditMode = existingEmployee is not null;
        _lockCompany = lockCompany;
        _onSubmitAsync = onSubmitAsync;
        _availableCompanies = availableCompanies ?? [];
        _supervisorAssignedCompanyIds = supervisorAssignedCompanyIds is not null
            ? new HashSet<long>(supervisorAssignedCompanyIds)
            : null;

        Size = new Size(780, 920);
        MinimumSize = new Size(660, 680);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader(_isEditMode ? "Edit Employee" : "Add Employee", asBadge: false);

        _btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Cancel",
            Size = new Size(110, 42)
        };
        _btnCancel.Click += (_, _) =>
        {
            if (_isSubmitting) return;
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _btnSave = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Save Employee",
            Size = new Size(160, 42),
            Margin = new Padding(12, 0, 0, 0)
        };
        _btnSave.Click += async (_, _) => await HandleSaveAsync();

        var footer = BuildUnifiedFooter(_btnCancel, _btnSave);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 16, 24, 16)
        };

        _errorBanner = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            MinimumSize = new Size(0, 38),
            BackColor = Color.FromArgb(254, 242, 242),
            Padding = new Padding(12, 8, 12, 8),
            Margin = new Padding(0, 0, 0, 12),
            Visible = false
        };
        _lblErrorBanner = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            MaximumSize = new Size(690, 0),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        _errorBanner.Controls.Add(_lblErrorBanner);

        var topGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = AppTheme.Colors.SurfaceModal
        };
        topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _txtEmployeeCode = CreateField(
            _isEditMode ? "Employee Code *" : "Employee Code (Optional)",
            _isEditMode ? "e.g. EMP-2026-001" : "Leave blank to auto-generate");
        _txtFullName = CreateField("Full Name *", "e.g. Juan Dela Cruz");
        _txtEmail = CreateField("Email Address (Optional)", "juan.delacruz@mct.com");

        _cmbStatus = new FilterDropdown { Dock = DockStyle.Top, Height = 40 };
        _cmbStatus.SetItems(_isEditMode
            ? ["Active", "Inactive", "Resigned", "Terminated"]
            : ["Active", "Inactive"]);

        _chkCompanies = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            Height = 96,
            Font = AppTheme.Typography.Body(),
            BorderStyle = BorderStyle.FixedSingle
        };

        _lblCompanyError = new Label
        {
            AutoSize = true,
            Font = AppTheme.Typography.CreateFont(8.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.ErrorText,
            Dock = DockStyle.Bottom,
            Visible = false,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };

        var companiesPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 142,
            Margin = new Padding(6, 4, 6, 4),
            BackColor = Color.Transparent
        };
        var lblCompanies = new Label
        {
            Text = "Assigned Companies *",
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Top,
            Height = 20
        };
        companiesPanel.Controls.Add(_chkCompanies);
        companiesPanel.Controls.Add(_lblCompanyError);
        companiesPanel.Controls.Add(lblCompanies);

        topGrid.Controls.Add(_txtEmployeeCode, 0, 0);
        topGrid.Controls.Add(WrapLabeled("Status", _cmbStatus), 1, 0);
        topGrid.Controls.Add(_txtFullName, 0, 1);
        topGrid.Controls.Add(_txtEmail, 1, 1);
        topGrid.Controls.Add(companiesPanel, 0, 2);
        topGrid.SetColumnSpan(companiesPanel, 2);

        _payrollFields = new EmployeePayrollFieldsControl();

        body.Controls.Add(_payrollFields);
        body.Controls.Add(topGrid);
        body.Controls.Add(_errorBanner);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        var existingCompanyIds = existingEmployee?.CompanyIds.ToHashSet() ?? [];
        for (int i = 0; i < _availableCompanies.Count; i++)
        {
            AssignedCompanyInfo company = _availableCompanies[i];
            bool isChecked = existingEmployee is not null
                ? existingCompanyIds.Contains(company.CompanyId)
                : (activeCompanyId.HasValue && company.CompanyId == activeCompanyId.Value);

            _chkCompanies.Items.Add(company.CompanyName, isChecked);
        }

        _chkCompanies.ItemCheck += OnCompanyItemCheck;

        if (existingEmployee is not null)
        {
            _txtEmployeeCode.Text = existingEmployee.EmployeeId;
            _txtEmployeeCode.Enabled = true;
            _txtFullName.Text = existingEmployee.FullName;
            _txtEmail.Text = existingEmployee.Email;
            _cmbStatus.SelectedItem = existingEmployee.Status;

            _payrollFields.LoadValues(
                existingEmployee.BasicSalary,
                existingEmployee.Shift,
                existingEmployee.DateHired,
                existingEmployee.WorkingDays,
                existingEmployee.HasSss, existingEmployee.SssAmount ?? 0m,
                existingEmployee.HasPhilHealth, existingEmployee.PhilHealthAmount ?? 0m,
                existingEmployee.HasPagIbig, existingEmployee.PagIbigAmount ?? 0m,
                existingEmployee.HasCashBond, existingEmployee.CashBondAmount ?? 0m,
                existingEmployee.HasOthers, existingEmployee.OthersAmount ?? 0m,
                existingEmployee.HasWithholdingTax, existingEmployee.WithholdingTaxAmount ?? 0m);
        }
        else
        {
            _txtEmployeeCode.Text = string.Empty;
            _txtEmployeeCode.Enabled = true;
            _cmbStatus.SelectedItem = "Active";
            _payrollFields.LoadDefaults();
        }

        if (_lockCompany)
        {
            _chkCompanies.Enabled = false;
        }
    }

    private void OnCompanyItemCheck(object? sender, ItemCheckEventArgs e)
    {
        if (_lockCompany)
        {
            e.NewValue = e.CurrentValue;
            return;
        }

        if (_supervisorAssignedCompanyIds is not null
            && e.Index >= 0
            && e.Index < _availableCompanies.Count
            && !_supervisorAssignedCompanyIds.Contains(_availableCompanies[e.Index].CompanyId))
        {
            e.NewValue = e.CurrentValue;
            return;
        }

        _lblCompanyError.Visible = false;
        _lblCompanyError.Text = string.Empty;
    }

    private IReadOnlyList<long> GetSelectedCompanyIds()
    {
        var ids = new List<long>();
        foreach (int idx in _chkCompanies.CheckedIndices)
        {
            if (idx >= 0 && idx < _availableCompanies.Count)
            {
                ids.Add(_availableCompanies[idx].CompanyId);
            }
        }
        return ids;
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

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_isSubmitting && keyData == Keys.Escape)
        {
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private async Task HandleSaveAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        ClearErrors();

        IReadOnlyList<long> selectedCompanyIds = GetSelectedCompanyIds();

        EmployeeFormValidationResult validation = EmployeeFormValidator.Validate(
            rawEmployeeCode: _txtEmployeeCode.Text,
            rawFullName: _txtFullName.Text,
            rawEmail: _txtEmail.Text,
            selectedCompanyIds: selectedCompanyIds,
            selectedShift: _payrollFields.SelectedShift,
            selectedStatus: _cmbStatus.SelectedItem,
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
            isEditMode: _isEditMode,
            requireEmployeeCode: _isEditMode,
            requireEmail: false);

        _txtEmployeeCode.ErrorMessage = validation.EmployeeCodeError ?? string.Empty;
        _txtFullName.ErrorMessage = validation.FullNameError ?? string.Empty;
        _txtEmail.ErrorMessage = validation.EmailError ?? string.Empty;
        _payrollFields.ApplyValidationErrors(validation);

        if (!string.IsNullOrWhiteSpace(validation.CompanyError))
        {
            _lblCompanyError.Text = validation.CompanyError;
            _lblCompanyError.Visible = true;
        }

        string? bannerMessage = validation.CompanyError ?? validation.ShiftError ?? validation.StatusError;
        if (!validation.IsValid || validation.Input is null)
        {
            if (!string.IsNullOrWhiteSpace(bannerMessage))
            {
                ShowBannerError(bannerMessage);
            }
            return;
        }

        EmployeeFormInput input = validation.Input;
        if (_onSubmitAsync is null)
        {
            var selectedCompanies = _availableCompanies
                .Where(c => input.CompanyIds.Contains(c.CompanyId))
                .ToList();
            CreatedEmployee = BuildRecord(
                string.IsNullOrWhiteSpace(input.EmployeeCode) ? _nextEmployeeId : input.EmployeeCode,
                input,
                selectedCompanies,
                _existingEmployee?.Allowances ?? 0m);
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        SetBusy(true);
        try
        {
            ServiceResult<EmployeeDto> result = await _onSubmitAsync(input);
            LastResult = result;

            if (result.IsSuccess && result.Data is not null)
            {
                CreatedEmployee = BuildRecord(
                    result.Data.EmployeeCode,
                    input,
                    result.Data.AssignedCompanies,
                    result.Data.ActiveAllowances);
                _isSubmitting = false;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (result.ErrorCode == ServiceErrorCode.SessionInvalidated
                || result.ErrorCode == ServiceErrorCode.Forbidden
                || result.ErrorCode == ServiceErrorCode.CompanyRevoked)
            {
                _isSubmitting = false;
                DialogResult = DialogResult.Abort;
                Close();
                return;
            }

            ShowBannerError(string.IsNullOrWhiteSpace(result.Message)
                ? "Unable to save employee changes."
                : result.Message);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or DbUpdateException)
        {
            ShowBannerError("Unable to save employee due to a database error. Please try again.");
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }
    }

    private void SetBusy(bool busy)
    {
        _isSubmitting = busy;
        _btnSave.Enabled = !busy;
        _btnSave.Text = busy ? "Saving..." : "Save Employee";
        _btnCancel.Enabled = !busy;
        _txtEmployeeCode.Enabled = !busy;
        _txtFullName.Enabled = !busy;
        _txtEmail.Enabled = !busy;
        _cmbStatus.Enabled = !busy;
        _chkCompanies.Enabled = !busy && !_lockCompany;
        _payrollFields.SetBusy(busy);
        UseWaitCursor = busy;
    }

    private void ClearErrors()
    {
        _errorBanner.Visible = false;
        _lblErrorBanner.Text = string.Empty;
        _txtEmployeeCode.ErrorMessage = string.Empty;
        _txtFullName.ErrorMessage = string.Empty;
        _txtEmail.ErrorMessage = string.Empty;
        _lblCompanyError.Visible = false;
        _lblCompanyError.Text = string.Empty;
        _payrollFields.ClearErrors();
    }

    private void ShowBannerError(string message)
    {
        _lblErrorBanner.Text = message;
        _errorBanner.Visible = true;
    }

    private static EmployeeRecord BuildRecord(
        string employeeCode,
        EmployeeFormInput input,
        IReadOnlyList<AssignedCompanyInfo> assignedCompanies,
        decimal allowances)
    {
        string companyNames = assignedCompanies.Count > 0
            ? string.Join(", ", assignedCompanies.Select(c => c.CompanyName))
            : "Unassigned";

        return new EmployeeRecord(
            EmployeeId: employeeCode,
            Initials: EmployeeDirectoryService.ComputeInitials(input.FullName),
            FullName: input.FullName,
            CompanyNames: companyNames,
            Shift: input.Shift,
            Status: input.Status,
            DateHired: input.DateHired.ToDateTime(TimeOnly.MinValue),
            Email: input.Email ?? string.Empty,
            BasicSalary: input.BasicSalary,
            Allowances: allowances,
            WorkingDays: (bool[])input.WorkingDays.Clone(),
            HasSss: input.HasSss,
            HasPhilHealth: input.HasPhilHealth,
            HasPagIbig: input.HasPagIbig,
            HasCashBond: input.HasCashBond,
            HasOthers: input.HasOthers,
            SssAmount: input.SssAmount,
            PhilHealthAmount: input.PhilHealthAmount,
            PagIbigAmount: input.PagIbigAmount,
            CashBondAmount: input.CashBondAmount,
            OthersAmount: input.OthersAmount,
            HasWithholdingTax: input.HasWithholdingTax,
            WithholdingTaxAmount: input.WithholdingTaxAmount,
            AssignedCompanies: assignedCompanies);
    }

    private static AppTextBox CreateField(string label, string placeholder) => new()
    {
        LabelText = label,
        PlaceholderText = placeholder,
        BoxFillColor = AppTheme.Colors.SurfaceModal,
        DefaultBorderColor = AppTheme.Colors.BorderModal,
        CornerRadius = AppTheme.Radii.InputLarge,
        Dock = DockStyle.Fill,
        Height = 76,
        Margin = new Padding(6, 4, 6, 4)
    };

    private static Control WrapLabeled(string label, Control input)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 76,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(6, 4, 6, 4),
            BackColor = Color.Transparent
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        panel.Controls.Add(new Label
        {
            Text = label,
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        }, 0, 0);
        panel.Controls.Add(input, 0, 1);
        return panel;
    }
}
