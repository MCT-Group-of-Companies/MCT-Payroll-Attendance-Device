using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Modal dialog for editing an employee's payroll entry, including advancing projected present days (e.g., 14th &amp; 15th) before cutoff.
/// </summary>
public class EditPayrollModal : BaseModalForm
{
    public sealed record PayrollEditResult(
        int AdvanceDays,
        decimal AdvancePay,
        decimal OvertimePay,
        decimal BonusPay,
        decimal OtherDeductions,
        decimal GrossPay,
        decimal Deductions,
        decimal NetPay,
        bool IsAdvanced,
        string Remarks);

    private readonly EmployeeRecord _employee;
    private readonly decimal _statutoryDeductions;
    private readonly decimal _dailyRate;

    private readonly AppTextBox _txtAdvanceDays;
    private readonly AppTextBox _txtOvertime;
    private readonly AppTextBox _txtBonus;
    private readonly AppTextBox _txtOtherDeductions;
    private readonly AppTextBox _txtRemarks;
    private readonly CheckBox _chkAdvanceRelease;

    private readonly Label _lblAdvancePay;
    private readonly Label _lblGrossPay;
    private readonly Label _lblTotalDeductions;
    private readonly Label _lblNetPay;

    public PayrollEditResult? Result { get; private set; }

    public EditPayrollModal(
        EmployeeRecord employee,
        decimal statutoryDeductions,
        int currentAdvanceDays,
        decimal currentOvertimePay,
        decimal currentBonusPay,
        decimal currentOtherDeductions,
        bool isAdvanced,
        string remarks)
    {
        _employee = employee;
        _statutoryDeductions = statutoryDeductions;
        _dailyRate = employee.BasicSalary > 0 ? Math.Round(employee.BasicSalary / 22m, 2) : 0m;

        Size = new Size(580, 640);
        MinimumSize = new Size(500, 540);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader("Edit & Advance Payroll", asBadge: false);

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Cancel",
            Size = new Size(110, 42)
        };
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var btnSave = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Save Changes",
            Size = new Size(150, 42),
            Margin = new Padding(12, 0, 0, 0)
        };
        btnSave.Click += (_, _) => HandleSave();

        var footer = BuildUnifiedFooter(btnCancel, btnSave);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 14, 24, 14)
        };

        // Employee Summary Card
        var empCard = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 68,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 0, 0, 12)
        };
        var lblEmpTitle = new Label
        {
            Dock = DockStyle.Top,
            Height = 24,
            Text = $"{employee.FullName} ({employee.EmployeeId})",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        var lblEmpSub = new Label
        {
            Dock = DockStyle.Top,
            Height = 20,
            Text = $"{employee.Company} · Basic: ₱{employee.BasicSalary:N2} · Daily Rate: ₱{_dailyRate:N2}/day",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        empCard.Controls.Add(lblEmpSub);
        empCard.Controls.Add(lblEmpTitle);

        // Input Grid
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = AppTheme.Colors.SurfaceModal
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _txtAdvanceDays = CreateField("Advance Present Days", "e.g. 2 (for 14th & 15th)");
        _txtAdvanceDays.Text = currentAdvanceDays.ToString();

        _txtOvertime = CreateField("Overtime Pay (PHP)", "0.00");
        _txtOvertime.Text = currentOvertimePay.ToString("0.00");

        _txtBonus = CreateField("Bonus / Adjustment (PHP)", "0.00");
        _txtBonus.Text = currentBonusPay.ToString("0.00");

        _txtOtherDeductions = CreateField("Attendance / Other Deductions", "0.00");
        _txtOtherDeductions.Text = currentOtherDeductions.ToString("0.00");

        _txtRemarks = CreateField("Remarks / Reason", "e.g. Present on 14 & 15 — early release");
        _txtRemarks.Text = remarks;

        _chkAdvanceRelease = new CheckBox
        {
            Text = "Mark as Advanced Payroll (early release)",
            Checked = isAdvanced,
            AutoSize = true,
            Font = AppTheme.Typography.BodyMedium(),
            ForeColor = AppTheme.Colors.PrimaryDeep,
            Cursor = Cursors.Hand,
            Margin = new Padding(6, 6, 6, 10),
            UseCompatibleTextRendering = true
        };

        grid.Controls.Add(_txtAdvanceDays, 0, 0);
        grid.Controls.Add(_txtOvertime, 1, 0);
        grid.Controls.Add(_txtBonus, 0, 1);
        grid.Controls.Add(_txtOtherDeductions, 1, 1);
        grid.Controls.Add(_txtRemarks, 0, 2);
        grid.SetColumnSpan(_txtRemarks, 2);
        grid.Controls.Add(_chkAdvanceRelease, 0, 3);
        grid.SetColumnSpan(_chkAdvanceRelease, 2);

        // Live Calculation Summary
        var summaryCard = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 132,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(6, 4, 6, 4)
        };

        var summaryGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        summaryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
        summaryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
        for (int i = 0; i < 4; i++) summaryGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 27f));

        _lblAdvancePay = CreateSummaryValue(AppTheme.Colors.PrimaryDeep, false);
        _lblGrossPay = CreateSummaryValue(AppTheme.Colors.TextDark, true);
        _lblTotalDeductions = CreateSummaryValue(AppTheme.Colors.ErrorText, false);
        _lblNetPay = CreateSummaryValue(AppTheme.Colors.StatusActiveFg, true);

        summaryGrid.Controls.Add(CreateSummaryLabel("Advance Pay (Projected Days)"), 0, 0);
        summaryGrid.Controls.Add(_lblAdvancePay, 1, 0);
        summaryGrid.Controls.Add(CreateSummaryLabel("Updated Gross Pay"), 0, 1);
        summaryGrid.Controls.Add(_lblGrossPay, 1, 1);
        summaryGrid.Controls.Add(CreateSummaryLabel("Total Deductions (Statutory + Other)"), 0, 2);
        summaryGrid.Controls.Add(_lblTotalDeductions, 1, 2);
        summaryGrid.Controls.Add(CreateSummaryLabel("Updated Net Pay"), 0, 3);
        summaryGrid.Controls.Add(_lblNetPay, 1, 3);

        summaryCard.Controls.Add(summaryGrid);

        body.Controls.Add(summaryCard);
        body.Controls.Add(grid);
        body.Controls.Add(empCard);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        _txtAdvanceDays.TextChanged += (_, _) =>
        {
            if (int.TryParse(_txtAdvanceDays.Text.Trim(), out int d) && d > 0)
            {
                _chkAdvanceRelease.Checked = true;
            }
            UpdateLivePreview();
        };
        _txtOvertime.TextChanged += (_, _) => UpdateLivePreview();
        _txtBonus.TextChanged += (_, _) => UpdateLivePreview();
        _txtOtherDeductions.TextChanged += (_, _) => UpdateLivePreview();

        UpdateLivePreview();
    }

    private static AppTextBox CreateField(string label, string placeholder) => new()
    {
        LabelText = label,
        PlaceholderText = placeholder,
        BoxFillColor = AppTheme.Colors.SurfaceWhite,
        DefaultBorderColor = AppTheme.Colors.BorderModal,
        CornerRadius = AppTheme.Radii.InputLarge,
        Dock = DockStyle.Fill,
        Height = 76,
        Margin = new Padding(6, 4, 6, 4)
    };

    private static Label CreateSummaryLabel(string text) => new()
    {
        Dock = DockStyle.Fill,
        Text = text,
        Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
        ForeColor = AppTheme.Colors.TextSecondary,
        TextAlign = ContentAlignment.MiddleLeft,
        UseCompatibleTextRendering = true
    };

    private static Label CreateSummaryValue(Color color, bool bold) => new()
    {
        Dock = DockStyle.Fill,
        Text = "₱0.00",
        Font = AppTheme.Typography.CreateFont(10f, bold ? FontStyle.Bold : FontStyle.Regular),
        ForeColor = color,
        TextAlign = ContentAlignment.MiddleRight,
        UseCompatibleTextRendering = true
    };

    private (int AdvanceDays, decimal AdvancePay, decimal Overtime, decimal Bonus, decimal OtherDed, decimal Gross, decimal TotalDed, decimal Net) ComputeValues()
    {
        int advDays = int.TryParse(_txtAdvanceDays.Text.Trim(), out int d) ? Math.Clamp(d, 0, 15) : 0;
        decimal overtime = decimal.TryParse(_txtOvertime.Text.Trim(), out decimal ot) ? Math.Max(0m, ot) : 0m;
        decimal bonus = decimal.TryParse(_txtBonus.Text.Trim(), out decimal bn) ? Math.Max(0m, bn) : 0m;
        decimal otherDed = decimal.TryParse(_txtOtherDeductions.Text.Trim(), out decimal od) ? Math.Max(0m, od) : 0m;

        decimal advPay = Math.Round(advDays * _dailyRate, 2);
        decimal gross = _employee.BasicSalary + _employee.Allowances + overtime + bonus + advPay;
        decimal tax = Math.Max(0m, Math.Round((gross - 20833m) * 0.15m, 2));
        decimal totalDed = _statutoryDeductions + tax + otherDed;
        decimal net = Math.Max(0m, gross - totalDed);
        return (advDays, advPay, overtime, bonus, otherDed, gross, totalDed, net);
    }

    private void UpdateLivePreview()
    {
        var (_, advPay, _, _, _, gross, totalDed, net) = ComputeValues();
        _lblAdvancePay.Text = $"+₱{advPay:N2}";
        _lblGrossPay.Text = $"₱{gross:N2}";
        _lblTotalDeductions.Text = $"-₱{totalDed:N2}";
        _lblNetPay.Text = $"₱{net:N2}";
    }

    private void HandleSave()
    {
        bool valid = true;
        if (!int.TryParse(_txtAdvanceDays.Text.Trim(), out int advDays) || advDays < 0 || advDays > 15)
        {
            _txtAdvanceDays.ErrorMessage = "Enter 0 to 15 days.";
            valid = false;
        }
        else
        {
            _txtAdvanceDays.ErrorMessage = string.Empty;
        }

        if (!decimal.TryParse(_txtOvertime.Text.Trim(), out decimal ot) || ot < 0)
        {
            _txtOvertime.ErrorMessage = "Enter valid amount.";
            valid = false;
        }
        else
        {
            _txtOvertime.ErrorMessage = string.Empty;
        }

        if (!decimal.TryParse(_txtBonus.Text.Trim(), out decimal bn) || bn < 0)
        {
            _txtBonus.ErrorMessage = "Enter valid amount.";
            valid = false;
        }
        else
        {
            _txtBonus.ErrorMessage = string.Empty;
        }

        if (!decimal.TryParse(_txtOtherDeductions.Text.Trim(), out decimal od) || od < 0)
        {
            _txtOtherDeductions.ErrorMessage = "Enter valid amount.";
            valid = false;
        }
        else
        {
            _txtOtherDeductions.ErrorMessage = string.Empty;
        }

        if (!valid)
        {
            return;
        }

        var vals = ComputeValues();
        Result = new PayrollEditResult(
            vals.AdvanceDays,
            vals.AdvancePay,
            vals.Overtime,
            vals.Bonus,
            vals.OtherDed,
            vals.Gross,
            vals.TotalDed,
            vals.Net,
            _chkAdvanceRelease.Checked,
            _txtRemarks.Text.Trim());

        DialogResult = DialogResult.OK;
        Close();
    }
}
