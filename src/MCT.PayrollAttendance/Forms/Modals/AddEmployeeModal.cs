using System.Drawing.Drawing2D;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Validation;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Employees;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Modal dialog for adding or editing an employee record with async validation and persistence.
/// </summary>
public class AddEmployeeModal : BaseModalForm
{
    private readonly AppTextBox _txtFullName;
    private readonly AppTextBox _txtEmail;
    private readonly AppTextBox _txtSalary;
    private readonly FilterDropdown _cmbCompany;
    private readonly FilterDropdown _cmbShift;
    private readonly FilterDropdown _cmbStatus;
    private readonly DateTimePicker _dtpDateHired;
    private readonly CheckBox _chkSss;
    private readonly CheckBox _chkPhilHealth;
    private readonly CheckBox _chkPagIbig;
    private readonly CheckBox _chkCashBond;
    private readonly CheckBox _chkOthers;
    private readonly AppTextBox _txtSssAmount;
    private readonly AppTextBox _txtPhilHealthAmount;
    private readonly AppTextBox _txtPagIbigAmount;
    private readonly AppTextBox _txtCashBondAmount;
    private readonly AppTextBox _txtOthersAmount;
    private readonly Panel _errorBanner;
    private readonly Label _lblErrorBanner;
    private readonly Label _lblWorkingDaysError;
    private readonly Label _lblDateHiredError;
    private readonly AppButton _btnCancel;
    private readonly AppButton _btnSave;
    private readonly bool[] _workingDays = [false, true, true, true, true, true, false];
    private readonly string _nextEmployeeId;
    private readonly EmployeeRecord? _existingEmployee;
    private readonly bool _isEditMode;
    private readonly bool _lockCompany;
    private readonly Func<EmployeeFormInput, Task<ServiceResult<EmployeeDto>>>? _onSubmitAsync;
    private bool _isSubmitting;

    public EmployeeRecord? CreatedEmployee { get; private set; }
    public ServiceResult<EmployeeDto>? LastResult { get; private set; }

    public AddEmployeeModal(
        string nextEmployeeId,
        EmployeeRecord? existingEmployee = null,
        IReadOnlyList<string>? availableCompanies = null,
        bool lockCompany = false,
        Func<EmployeeFormInput, Task<ServiceResult<EmployeeDto>>>? onSubmitAsync = null)
    {
        _nextEmployeeId = existingEmployee?.EmployeeId ?? nextEmployeeId;
        _existingEmployee = existingEmployee;
        _isEditMode = existingEmployee is not null;
        _lockCompany = lockCompany;
        _onSubmitAsync = onSubmitAsync;

        if (existingEmployee?.WorkingDays is { Length: 7 } days)
        {
            Array.Copy(days, _workingDays, 7);
        }

        Size = new Size(780, 880);
        MinimumSize = new Size(660, 640);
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

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = AppTheme.Colors.SurfaceModal
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _txtFullName = CreateField("Full Name", "e.g. Juan Dela Cruz");
        _txtEmail = CreateField("Email Address (Optional)", "juan.delacruz@mct.com");
        _txtSalary = CreateField("Basic Salary (PHP)", "25000");

        string[] companies = availableCompanies is { Count: > 0 }
            ? availableCompanies.ToArray()
            : [];
        _cmbCompany = CreateDropdown(companies);
        _cmbShift = CreateDropdown(["Morning", "Night"]);
        _cmbStatus = CreateDropdown(_isEditMode
            ? ["Active", "Inactive", "Resigned", "Terminated"]
            : ["Active", "Inactive"]);

        _dtpDateHired = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Font = AppTheme.Typography.Body(),
            Value = DateTime.Today
        };
        var dateClipHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal
        };
        dateClipHost.Layout += (_, _) =>
        {
            _dtpDateHired.Location = new Point(-2, -2);
            _dtpDateHired.Size = new Size(dateClipHost.Width + 4, dateClipHost.Height + 4);
        };
        dateClipHost.Controls.Add(_dtpDateHired);

        var dateWrap = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceModal,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(10, 6, 10, 6)
        };
        dateWrap.Controls.Add(dateClipHost);

        _lblDateHiredError = CreateInlineErrorLabel();
        _lblWorkingDaysError = CreateInlineErrorLabel();

        var dateHiredPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 92,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(6, 4, 6, 4),
            BackColor = Color.Transparent
        };
        dateHiredPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
        dateHiredPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
        dateHiredPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
        dateHiredPanel.Controls.Add(new Label
        {
            Text = "Date Hired",
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        }, 0, 0);
        dateHiredPanel.Controls.Add(dateWrap, 0, 1);
        dateHiredPanel.Controls.Add(_lblDateHiredError, 0, 2);

        grid.Controls.Add(_txtFullName, 0, 0);
        grid.Controls.Add(_txtEmail, 1, 0);

        var companyWrap = WrapLabeled("Company", _cmbCompany);
        grid.Controls.Add(companyWrap, 0, 1);
        grid.Controls.Add(WrapLabeled("Shift", _cmbShift), 1, 1);

        grid.Controls.Add(_txtSalary, 0, 2);
        grid.Controls.Add(WrapLabeled("Status", _cmbStatus), 1, 2);

        grid.Controls.Add(dateHiredPanel, 0, 3);
        grid.SetColumnSpan(dateHiredPanel, 2);

        var workingDaysSection = BuildWorkingDaysSection();
        grid.Controls.Add(workingDaysSection, 0, 4);
        grid.SetColumnSpan(workingDaysSection, 2);

        _chkSss = CreateBenefitCheckBox("SSS", false);
        _chkPhilHealth = CreateBenefitCheckBox("PhilHealth", false);
        _chkPagIbig = CreateBenefitCheckBox("Pag-IBIG", false);
        _chkCashBond = CreateBenefitCheckBox("CashBond", false);
        _chkOthers = CreateBenefitCheckBox("Others", false);

        _txtSssAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");
        _txtPhilHealthAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");
        _txtPagIbigAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");
        _txtCashBondAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");
        _txtOthersAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");

        WireBenefitToggle(_chkSss, _txtSssAmount);
        WireBenefitToggle(_chkPhilHealth, _txtPhilHealthAmount);
        WireBenefitToggle(_chkPagIbig, _txtPagIbigAmount);
        WireBenefitToggle(_chkCashBond, _txtCashBondAmount);
        WireBenefitToggle(_chkOthers, _txtOthersAmount);

        var benefitsSection = BuildBenefitsSection();
        grid.Controls.Add(benefitsSection, 0, 5);
        grid.SetColumnSpan(benefitsSection, 2);

        body.Controls.Add(grid);
        body.Controls.Add(_errorBanner);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        if (existingEmployee is not null)
        {
            _txtFullName.Text = existingEmployee.FullName;
            _txtEmail.Text = existingEmployee.Email;
            _txtSalary.Text = existingEmployee.BasicSalary.ToString("0.##");
            _cmbCompany.SelectedItem = existingEmployee.Company;
            _cmbShift.SelectedItem = existingEmployee.Shift.Equals("Night", StringComparison.OrdinalIgnoreCase) ? "Night" : "Morning";
            _cmbStatus.SelectedItem = existingEmployee.Status;
            _dtpDateHired.Value = existingEmployee.DateHired;

            SetBenefitState(_chkSss, _txtSssAmount, existingEmployee.HasSss, existingEmployee.SssAmount ?? 0m);
            SetBenefitState(_chkPhilHealth, _txtPhilHealthAmount, existingEmployee.HasPhilHealth, existingEmployee.PhilHealthAmount ?? 0m);
            SetBenefitState(_chkPagIbig, _txtPagIbigAmount, existingEmployee.HasPagIbig, existingEmployee.PagIbigAmount ?? 0m);
            SetBenefitState(_chkCashBond, _txtCashBondAmount, existingEmployee.HasCashBond, existingEmployee.CashBondAmount ?? 0m);
            SetBenefitState(_chkOthers, _txtOthersAmount, existingEmployee.HasOthers, existingEmployee.OthersAmount ?? 0m);
        }
        else
        {
            _cmbShift.SelectedItem = "Morning";
            _cmbStatus.SelectedItem = "Active";
            _dtpDateHired.Value = DateTime.Today;
            SetBenefitState(_chkSss, _txtSssAmount, false, 0m);
            SetBenefitState(_chkPhilHealth, _txtPhilHealthAmount, false, 0m);
            SetBenefitState(_chkPagIbig, _txtPagIbigAmount, false, 0m);
            SetBenefitState(_chkCashBond, _txtCashBondAmount, false, 0m);
            SetBenefitState(_chkOthers, _txtOthersAmount, false, 0m);
        }

        if (_lockCompany)
        {
            _cmbCompany.Enabled = false;
        }
        else if (AppSession.IsSupervisor && !string.IsNullOrWhiteSpace(AppSession.ActiveCompanyName))
        {
            _cmbCompany.SetItems([AppSession.ActiveCompanyName], AppSession.ActiveCompanyName);
            _cmbCompany.Enabled = false;
        }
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

        EmployeeFormValidationResult validation = EmployeeFormValidator.Validate(
            rawFullName: _txtFullName.Text,
            rawEmail: _txtEmail.Text,
            selectedCompany: _cmbCompany.SelectedItem,
            selectedShift: _cmbShift.SelectedItem,
            selectedStatus: _cmbStatus.SelectedItem,
            rawBasicSalary: _txtSalary.Text,
            dateHired: DateOnly.FromDateTime(_dtpDateHired.Value.Date),
            workingDays: _workingDays,
            hasSss: _chkSss.Checked,
            rawSssAmount: _txtSssAmount.Text,
            hasPhilHealth: _chkPhilHealth.Checked,
            rawPhilHealthAmount: _txtPhilHealthAmount.Text,
            hasPagIbig: _chkPagIbig.Checked,
            rawPagIbigAmount: _txtPagIbigAmount.Text,
            hasCashBond: _chkCashBond.Checked,
            rawCashBondAmount: _txtCashBondAmount.Text,
            hasOthers: _chkOthers.Checked,
            rawOthersAmount: _txtOthersAmount.Text,
            isEditMode: _isEditMode);

        _txtFullName.ErrorMessage = validation.FullNameError ?? string.Empty;
        _txtEmail.ErrorMessage = validation.EmailError ?? string.Empty;
        _txtSalary.ErrorMessage = validation.BasicSalaryError ?? string.Empty;
        _txtSssAmount.ErrorMessage = validation.SssAmountError ?? string.Empty;
        _txtPhilHealthAmount.ErrorMessage = validation.PhilHealthAmountError ?? string.Empty;
        _txtPagIbigAmount.ErrorMessage = validation.PagIbigAmountError ?? string.Empty;
        _txtCashBondAmount.ErrorMessage = validation.CashBondAmountError ?? string.Empty;
        _txtOthersAmount.ErrorMessage = validation.OthersAmountError ?? string.Empty;
        ShowInlineError(_lblDateHiredError, validation.DateHiredError);
        ShowInlineError(_lblWorkingDaysError, validation.WorkingDaysError);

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
            CreatedEmployee = BuildRecord(_nextEmployeeId, input, _existingEmployee?.Allowances ?? 0m);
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
                CreatedEmployee = BuildRecord(result.Data.EmployeeCode, input, result.Data.ActiveAllowances);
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
        _txtFullName.Enabled = !busy;
        _txtEmail.Enabled = !busy;
        _txtSalary.Enabled = !busy;
        _cmbCompany.Enabled = !busy && !_lockCompany && !(AppSession.IsSupervisor && !string.IsNullOrWhiteSpace(AppSession.ActiveCompanyName));
        _cmbShift.Enabled = !busy;
        _cmbStatus.Enabled = !busy;
        _dtpDateHired.Enabled = !busy;
        _chkSss.Enabled = !busy;
        _chkPhilHealth.Enabled = !busy;
        _chkPagIbig.Enabled = !busy;
        _chkCashBond.Enabled = !busy;
        _chkOthers.Enabled = !busy;
        _txtSssAmount.Enabled = !busy && _chkSss.Checked;
        _txtPhilHealthAmount.Enabled = !busy && _chkPhilHealth.Checked;
        _txtPagIbigAmount.Enabled = !busy && _chkPagIbig.Checked;
        _txtCashBondAmount.Enabled = !busy && _chkCashBond.Checked;
        _txtOthersAmount.Enabled = !busy && _chkOthers.Checked;
        UseWaitCursor = busy;
    }

    private void ClearErrors()
    {
        _errorBanner.Visible = false;
        _lblErrorBanner.Text = string.Empty;
        _txtFullName.ErrorMessage = string.Empty;
        _txtEmail.ErrorMessage = string.Empty;
        _txtSalary.ErrorMessage = string.Empty;
        _txtSssAmount.ErrorMessage = string.Empty;
        _txtPhilHealthAmount.ErrorMessage = string.Empty;
        _txtPagIbigAmount.ErrorMessage = string.Empty;
        _txtCashBondAmount.ErrorMessage = string.Empty;
        _txtOthersAmount.ErrorMessage = string.Empty;
        ShowInlineError(_lblDateHiredError, null);
        ShowInlineError(_lblWorkingDaysError, null);
    }

    private void ShowBannerError(string message)
    {
        _lblErrorBanner.Text = message;
        _errorBanner.Visible = true;
    }

    private static void ShowInlineError(Label label, string? error)
    {
        label.Text = error ?? string.Empty;
        label.Visible = !string.IsNullOrWhiteSpace(error);
    }

    private static EmployeeRecord BuildRecord(string employeeCode, EmployeeFormInput input, decimal allowances) =>
        new(
            EmployeeId: employeeCode,
            Initials: EmployeeDirectoryService.ComputeInitials(input.FullName),
            FullName: input.FullName,
            Company: input.Company,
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
            OthersAmount: input.OthersAmount);

    private static Label CreateInlineErrorLabel() => new()
    {
        AutoSize = true,
        Font = AppTheme.Typography.CreateFont(8.5f, FontStyle.Bold),
        ForeColor = AppTheme.Colors.ErrorText,
        Dock = DockStyle.Fill,
        Visible = false,
        UseCompatibleTextRendering = true,
        UseMnemonic = false
    };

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

    private static FilterDropdown CreateDropdown(string[] items)
    {
        var dd = new FilterDropdown
        {
            Dock = DockStyle.Top,
            Height = 40
        };
        dd.SetItems(items);
        return dd;
    }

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

    private Control BuildWorkingDaysSection()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 96,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(6, 4, 6, 4),
            BackColor = Color.Transparent
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 50f));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));

        panel.Controls.Add(new Label
        {
            Text = "Working Days",
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        }, 0, 0);

        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 6, 0, 0),
            BackColor = Color.Transparent
        };

        string[] dayLetters = ["S", "M", "T", "W", "T", "F", "S"];
        for (int i = 0; i < 7; i++)
        {
            int dayIndex = i;
            var circleBtn = new Panel
            {
                Size = new Size(38, 38),
                BackColor = AppTheme.Colors.SurfaceModal,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, i == 6 ? 0 : 12, 0)
            };

            circleBtn.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                bool active = _workingDays[dayIndex];
                var rect = new Rectangle(1, 1, circleBtn.Width - 3, circleBtn.Height - 3);
                using var bgBrush = new SolidBrush(active ? AppTheme.Colors.Primary : AppTheme.Colors.SurfaceOffDay);
                using var fgBrush = new SolidBrush(active ? AppTheme.Colors.AccentChipText : AppTheme.Colors.TextMuted);
                using var font = AppTheme.Typography.CreateFont(11f, FontStyle.Bold);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                e.Graphics.FillEllipse(bgBrush, rect);
                e.Graphics.DrawString(dayLetters[dayIndex], font, fgBrush, rect, sf);
            };
            circleBtn.Click += (_, _) =>
            {
                if (_isSubmitting) return;
                _workingDays[dayIndex] = !_workingDays[dayIndex];
                circleBtn.Invalidate();
                ShowInlineError(_lblWorkingDaysError, null);
            };

            row.Controls.Add(circleBtn);
        }

        panel.Controls.Add(row, 0, 1);
        panel.Controls.Add(_lblWorkingDaysError, 0, 2);
        return panel;
    }

    private static AppTextBox CreateBenefitAmountBox(string label, string placeholder) => new()
    {
        LabelText = label,
        PlaceholderText = placeholder,
        BoxFillColor = AppTheme.Colors.SurfaceWhite,
        DefaultBorderColor = AppTheme.Colors.BorderModal,
        CornerRadius = AppTheme.Radii.InputLarge,
        Dock = DockStyle.Top,
        Height = 72,
        Margin = new Padding(0, 2, 0, 0)
    };

    private static void SetBenefitState(CheckBox chk, AppTextBox txt, bool isChecked, decimal amount)
    {
        chk.Checked = isChecked;
        txt.Enabled = isChecked;
        txt.Text = isChecked ? amount.ToString("0.##") : "0.00";
        txt.ErrorMessage = string.Empty;
    }

    private static void WireBenefitToggle(CheckBox chk, AppTextBox txt)
    {
        chk.CheckedChanged += (_, _) =>
        {
            txt.Enabled = chk.Checked;
            if (!chk.Checked)
            {
                txt.Text = "0.00";
                txt.ErrorMessage = string.Empty;
            }
        };
    }

    private static CheckBox CreateBenefitCheckBox(string text, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        AutoSize = true,
        Font = AppTheme.Typography.BodyMedium(),
        ForeColor = AppTheme.Colors.TextDark,
        Cursor = Cursors.Hand,
        Margin = new Padding(0, 0, 0, 4),
        UseCompatibleTextRendering = true
    };

    private Control BuildBenefitsSection()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 250,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(6, 6, 6, 4),
            BackColor = Color.Transparent
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        panel.Controls.Add(new Label
        {
            Text = "Statutory Benefits (Monthly PHP Amount)",
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        }, 0, 0);

        var card = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0, 4, 0, 0)
        };

        var cols = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 2,
            BackColor = Color.Transparent
        };
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
        cols.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        cols.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        cols.Controls.Add(BuildBenefitColumn(_chkSss, _txtSssAmount, rightPad: 8), 0, 0);
        cols.Controls.Add(BuildBenefitColumn(_chkPhilHealth, _txtPhilHealthAmount, rightPad: 8), 1, 0);
        cols.Controls.Add(BuildBenefitColumn(_chkPagIbig, _txtPagIbigAmount, rightPad: 0), 2, 0);
        cols.Controls.Add(BuildBenefitColumn(_chkCashBond, _txtCashBondAmount, rightPad: 8), 0, 1);
        cols.Controls.Add(BuildBenefitColumn(_chkOthers, _txtOthersAmount, rightPad: 8), 1, 1);

        card.Controls.Add(cols);
        panel.Controls.Add(card, 0, 1);
        return panel;
    }

    private static Control BuildBenefitColumn(CheckBox chk, AppTextBox txt, int rightPad)
    {
        var col = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 0, rightPad, 0)
        };
        txt.Dock = DockStyle.Top;
        chk.Dock = DockStyle.Top;
        col.Controls.Add(txt);
        col.Controls.Add(chk);
        return col;
    }
}
