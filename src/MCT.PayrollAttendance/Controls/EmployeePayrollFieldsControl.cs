using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Forms.Validation;

namespace MCT.PayrollAttendance.Controls;

/// <summary>
/// Shared payroll and statutory benefit fields control used by AddEmployeeModal and UserAccountEditorModal.
/// </summary>
public sealed class EmployeePayrollFieldsControl : UserControl
{
    private readonly AppTextBox _txtSalary;
    private readonly FilterDropdown _cmbShift;
    private readonly DateTimePicker _dtpDateHired;
    private readonly Label _lblDateHiredError;
    private readonly Label _lblWorkingDaysError;
    private readonly CheckBox _chkSss;
    private readonly CheckBox _chkPhilHealth;
    private readonly CheckBox _chkPagIbig;
    private readonly CheckBox _chkCashBond;
    private readonly CheckBox _chkOthers;
    private readonly CheckBox _chkWithholdingTax;
    private readonly AppTextBox _txtSssAmount;
    private readonly AppTextBox _txtPhilHealthAmount;
    private readonly AppTextBox _txtPagIbigAmount;
    private readonly AppTextBox _txtCashBondAmount;
    private readonly AppTextBox _txtOthersAmount;
    private readonly AppTextBox _txtWithholdingTaxAmount;
    private readonly bool[] _workingDays = [false, true, true, true, true, true, false];
    private readonly List<Panel> _dayButtons = new(7);
    private bool _isBusy;

    public event EventHandler? FieldsChanged;

    public string BasicSalaryText => _txtSalary.Text;
    public string SelectedShift => _cmbShift.SelectedItem;
    public DateOnly DateHired => DateOnly.FromDateTime(_dtpDateHired.Value.Date);
    public bool[] WorkingDays => (bool[])_workingDays.Clone();
    public bool HasSss => _chkSss.Checked;
    public string SssAmountText => _txtSssAmount.Text;
    public bool HasPhilHealth => _chkPhilHealth.Checked;
    public string PhilHealthAmountText => _txtPhilHealthAmount.Text;
    public bool HasPagIbig => _chkPagIbig.Checked;
    public string PagIbigAmountText => _txtPagIbigAmount.Text;
    public bool HasCashBond => _chkCashBond.Checked;
    public string CashBondAmountText => _txtCashBondAmount.Text;
    public bool HasOthers => _chkOthers.Checked;
    public string OthersAmountText => _txtOthersAmount.Text;
    public bool HasWithholdingTax => _chkWithholdingTax.Checked;
    public string WithholdingTaxAmountText => _txtWithholdingTaxAmount.Text;

    public EmployeePayrollFieldsControl()
    {
        BackColor = Color.Transparent;
        AutoSize = true;
        Dock = DockStyle.Top;

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _txtSalary = CreateField("Basic Salary (PHP)", "25000");
        _txtSalary.TextChanged += (_, _) => FieldsChanged?.Invoke(this, EventArgs.Empty);

        _cmbShift = CreateDropdown(["Morning", "Night"]);
        _cmbShift.SelectedItemChanged += (_, _) => FieldsChanged?.Invoke(this, EventArgs.Empty);

        _dtpDateHired = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Font = AppTheme.Typography.Body(),
            Value = DateTime.Today
        };
        _dtpDateHired.ValueChanged += (_, _) => FieldsChanged?.Invoke(this, EventArgs.Empty);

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

        grid.Controls.Add(_txtSalary, 0, 0);
        grid.Controls.Add(WrapLabeled("Shift", _cmbShift), 1, 0);

        grid.Controls.Add(dateHiredPanel, 0, 1);
        grid.SetColumnSpan(dateHiredPanel, 2);

        var workingDaysSection = BuildWorkingDaysSection();
        grid.Controls.Add(workingDaysSection, 0, 2);
        grid.SetColumnSpan(workingDaysSection, 2);

        _chkSss = CreateBenefitCheckBox("SSS", false);
        _chkPhilHealth = CreateBenefitCheckBox("PhilHealth", false);
        _chkPagIbig = CreateBenefitCheckBox("Pag-IBIG", false);
        _chkCashBond = CreateBenefitCheckBox("CashBond", false);
        _chkOthers = CreateBenefitCheckBox("Others", false);
        _chkWithholdingTax = CreateBenefitCheckBox("Withholding Tax", false);

        _txtSssAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");
        _txtPhilHealthAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");
        _txtPagIbigAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");
        _txtCashBondAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");
        _txtOthersAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");
        _txtWithholdingTaxAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "0.00");

        WireBenefitToggle(_chkSss, _txtSssAmount);
        WireBenefitToggle(_chkPhilHealth, _txtPhilHealthAmount);
        WireBenefitToggle(_chkPagIbig, _txtPagIbigAmount);
        WireBenefitToggle(_chkCashBond, _txtCashBondAmount);
        WireBenefitToggle(_chkOthers, _txtOthersAmount);
        WireBenefitToggle(_chkWithholdingTax, _txtWithholdingTaxAmount);

        var benefitsSection = BuildBenefitsSection();
        grid.Controls.Add(benefitsSection, 0, 3);
        grid.SetColumnSpan(benefitsSection, 2);

        Controls.Add(grid);

        LoadDefaults();
    }

    public void LoadDefaults()
    {
        _txtSalary.Text = string.Empty;
        _cmbShift.SelectedItem = "Morning";
        _dtpDateHired.Value = DateTime.Today;
        SetWorkingDays([false, true, true, true, true, true, false]);
        SetBenefitState(_chkSss, _txtSssAmount, false, 0m);
        SetBenefitState(_chkPhilHealth, _txtPhilHealthAmount, false, 0m);
        SetBenefitState(_chkPagIbig, _txtPagIbigAmount, false, 0m);
        SetBenefitState(_chkCashBond, _txtCashBondAmount, false, 0m);
        SetBenefitState(_chkOthers, _txtOthersAmount, false, 0m);
        SetBenefitState(_chkWithholdingTax, _txtWithholdingTaxAmount, false, 0m);
    }

    public void LoadValues(
        decimal basicSalary,
        string shift,
        DateTime dateHired,
        bool[]? workingDays,
        bool hasSss, decimal sssAmount,
        bool hasPhilHealth, decimal philHealthAmount,
        bool hasPagIbig, decimal pagIbigAmount,
        bool hasCashBond, decimal cashBondAmount,
        bool hasOthers, decimal othersAmount,
        bool hasWithholdingTax, decimal withholdingTaxAmount)
    {
        _txtSalary.Text = basicSalary > 0m ? basicSalary.ToString("0.##") : string.Empty;
        _cmbShift.SelectedItem = shift.Equals("Night", StringComparison.OrdinalIgnoreCase) ? "Night" : "Morning";
        _dtpDateHired.Value = dateHired == default ? DateTime.Today : dateHired;
        SetWorkingDays(workingDays);

        SetBenefitState(_chkSss, _txtSssAmount, hasSss, sssAmount);
        SetBenefitState(_chkPhilHealth, _txtPhilHealthAmount, hasPhilHealth, philHealthAmount);
        SetBenefitState(_chkPagIbig, _txtPagIbigAmount, hasPagIbig, pagIbigAmount);
        SetBenefitState(_chkCashBond, _txtCashBondAmount, hasCashBond, cashBondAmount);
        SetBenefitState(_chkOthers, _txtOthersAmount, hasOthers, othersAmount);
        SetBenefitState(_chkWithholdingTax, _txtWithholdingTaxAmount, hasWithholdingTax, withholdingTaxAmount);
    }

    public void ApplyValidationErrors(EmployeeFormValidationResult validation)
    {
        _txtSalary.ErrorMessage = validation.BasicSalaryError ?? string.Empty;
        _txtSssAmount.ErrorMessage = validation.SssAmountError ?? string.Empty;
        _txtPhilHealthAmount.ErrorMessage = validation.PhilHealthAmountError ?? string.Empty;
        _txtPagIbigAmount.ErrorMessage = validation.PagIbigAmountError ?? string.Empty;
        _txtCashBondAmount.ErrorMessage = validation.CashBondAmountError ?? string.Empty;
        _txtOthersAmount.ErrorMessage = validation.OthersAmountError ?? string.Empty;
        _txtWithholdingTaxAmount.ErrorMessage = validation.WithholdingTaxAmountError ?? string.Empty;
        ShowInlineError(_lblDateHiredError, validation.DateHiredError);
        ShowInlineError(_lblWorkingDaysError, validation.WorkingDaysError);
    }

    public void ClearErrors()
    {
        _txtSalary.ErrorMessage = string.Empty;
        _txtSssAmount.ErrorMessage = string.Empty;
        _txtPhilHealthAmount.ErrorMessage = string.Empty;
        _txtPagIbigAmount.ErrorMessage = string.Empty;
        _txtCashBondAmount.ErrorMessage = string.Empty;
        _txtOthersAmount.ErrorMessage = string.Empty;
        _txtWithholdingTaxAmount.ErrorMessage = string.Empty;
        ShowInlineError(_lblDateHiredError, null);
        ShowInlineError(_lblWorkingDaysError, null);
    }

    public void SetBusy(bool busy)
    {
        _isBusy = busy;
        _txtSalary.Enabled = !busy;
        _cmbShift.Enabled = !busy;
        _dtpDateHired.Enabled = !busy;
        _chkSss.Enabled = !busy;
        _chkPhilHealth.Enabled = !busy;
        _chkPagIbig.Enabled = !busy;
        _chkCashBond.Enabled = !busy;
        _chkOthers.Enabled = !busy;
        _chkWithholdingTax.Enabled = !busy;
        _txtSssAmount.Enabled = !busy && _chkSss.Checked;
        _txtPhilHealthAmount.Enabled = !busy && _chkPhilHealth.Checked;
        _txtPagIbigAmount.Enabled = !busy && _chkPagIbig.Checked;
        _txtCashBondAmount.Enabled = !busy && _chkCashBond.Checked;
        _txtOthersAmount.Enabled = !busy && _chkOthers.Checked;
        _txtWithholdingTaxAmount.Enabled = !busy && _chkWithholdingTax.Checked;
    }

    private void SetWorkingDays(bool[]? days)
    {
        if (days is { Length: 7 })
        {
            Array.Copy(days, _workingDays, 7);
        }
        else
        {
            Array.Copy(new[] { false, true, true, true, true, true, false }, _workingDays, 7);
        }

        foreach (var btn in _dayButtons)
        {
            btn.Invalidate();
        }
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
                if (_isBusy) return;
                _workingDays[dayIndex] = !_workingDays[dayIndex];
                circleBtn.Invalidate();
                ShowInlineError(_lblWorkingDaysError, null);
                FieldsChanged?.Invoke(this, EventArgs.Empty);
            };

            _dayButtons.Add(circleBtn);
            row.Controls.Add(circleBtn);
        }

        panel.Controls.Add(row, 0, 1);
        panel.Controls.Add(_lblWorkingDaysError, 0, 2);
        return panel;
    }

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
        cols.Controls.Add(BuildBenefitColumn(_chkWithholdingTax, _txtWithholdingTaxAmount, rightPad: 0), 2, 1);

        card.Controls.Add(cols);
        panel.Controls.Add(card, 0, 1);
        return panel;
    }

    private void WireBenefitToggle(CheckBox chk, AppTextBox txt)
    {
        chk.CheckedChanged += (_, _) =>
        {
            txt.Enabled = !_isBusy && chk.Checked;
            if (!chk.Checked)
            {
                txt.Text = "0.00";
                txt.ErrorMessage = string.Empty;
            }
            FieldsChanged?.Invoke(this, EventArgs.Empty);
        };
        txt.TextChanged += (_, _) => FieldsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void SetBenefitState(CheckBox chk, AppTextBox txt, bool isChecked, decimal amount)
    {
        chk.Checked = isChecked;
        txt.Enabled = isChecked;
        txt.Text = isChecked ? amount.ToString("0.##") : "0.00";
        txt.ErrorMessage = string.Empty;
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

    private static void ShowInlineError(Label label, string? error)
    {
        label.Text = error ?? string.Empty;
        label.Visible = !string.IsNullOrWhiteSpace(error);
    }
}
