using System.Globalization;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>One employee's pay line by line. While the payroll is open, overtime, attendance deduction, bonus, and advance days can be edited.</summary>
public class EditPayrollModal : BaseModalForm
{
    private readonly PayrollSheet _sheet;
    private readonly PayrollRow _row;
    private readonly AppTextBox _txtOvertime;
    private readonly AppTextBox _txtAttendance;
    private readonly AppTextBox _txtBonus;
    private readonly AppTextBox _txtAdvanceDays;
    private readonly AppTextBox _txtRemarks;
    private readonly Panel _breakdown = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = AppTheme.Colors.SurfaceModal };

    public EditPayrollModal(PayrollSheet sheet, PayrollRow row)
    {
        _sheet = sheet;
        _row = row;
        bool canEdit = sheet.Preview is not null;
        Size = new Size(canEdit ? 880 : 540, 720);
        MinimumSize = new Size(canEdit ? 800 : 500, 660);

        // The computed amount is the placeholder; an empty box keeps following attendance.
        PayrollResult automatic = sheet.Preview?.Invoke(row, PayrollAdjustments.None) ?? row.Pay;
        _txtOvertime = UiKit.Field("Overtime pay (₱)", Amount(row.Edits.OvertimePay), $"Automatic: {automatic.OvertimePay:N2}");
        _txtOvertime.InputMode = AppInputMode.Money;
        _txtOvertime.MinValue = 0m;
        _txtOvertime.MaxValue = PayrollConfigValidator.MaxMoneyValue;

        _txtAttendance = UiKit.Field("Absence / late / undertime (₱)", Amount(row.Edits.AttendanceDeduction), $"Automatic: {automatic.AttendanceDeduction:N2}");
        _txtAttendance.InputMode = AppInputMode.Money;
        _txtAttendance.MinValue = 0m;
        _txtAttendance.MaxValue = PayrollConfigValidator.MaxMoneyValue;

        _txtBonus = UiKit.Field("Bonus or adjustment (₱)", row.Edits.Bonus == 0m ? string.Empty : Amount(row.Edits.Bonus), "0.00");
        _txtBonus.InputMode = AppInputMode.Money;
        _txtBonus.MinValue = 0m;
        _txtBonus.MaxValue = PayrollConfigValidator.MaxMoneyValue;

        _txtAdvanceDays = UiKit.Field("Days paid in advance", row.Edits.AdvanceDays == 0 ? string.Empty : $"{row.Edits.AdvanceDays}", "0");
        _txtAdvanceDays.InputMode = AppInputMode.Integer;
        _txtAdvanceDays.MinValue = 0m;
        _txtAdvanceDays.MaxValue = 31m;

        _txtRemarks = UiKit.Field("Reason", row.Edits.Remarks, "Why this was changed");
        _txtRemarks.MaxLength = 250;

        Label title = UiKit.Text($"{row.Employee.FullName} ({row.Employee.EmployeeId})\n{sheet.Period.Label}",
            AppTheme.Typography.CreateFont(11f, FontStyle.Bold), AppTheme.Colors.TextDark);
        title.Dock = DockStyle.Top;
        title.Height = 52;

        var body = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceModal, Padding = new Padding(24, 12, 24, 10) };
        body.Controls.Add(_breakdown);
        if (canEdit)
        {
            Label hint = UiKit.Text("Leave a box empty to use the automatic amount.",
                AppTheme.Typography.CreateFont(9f, FontStyle.Regular), AppTheme.Colors.TextMuted);
            hint.Dock = DockStyle.Top;
            hint.Height = 26;
            var left = new Panel { Dock = DockStyle.Left, Width = 370, AutoScroll = true, Padding = new Padding(0, 0, 24, 0), BackColor = AppTheme.Colors.SurfaceModal };
            left.Controls.Add(UiKit.FormGrid(
                (_txtOvertime, null), (_txtAttendance, null), (_txtBonus, null), (_txtAdvanceDays, null), (_txtRemarks, null)));
            left.Controls.Add(hint);
            body.Controls.Add(left);
            foreach (AppTextBox box in new[] { _txtOvertime, _txtAttendance, _txtBonus, _txtAdvanceDays })
            {
                box.TextChanged += (_, _) => ShowPay();
            }
        }
        body.Controls.Add(title);

        AppButton close = UiKit.Button(canEdit ? "Cancel" : "Close", AppButtonVariant.SecondaryOutline, () =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }, 42);
        Panel footer = canEdit
            ? BuildUnifiedFooter(
                close,
                UiKit.Button("Use Automatic Amounts", AppButtonVariant.SecondaryOutline, () => SaveAsync(PayrollAdjustments.None), 42),
                UiKit.Button("Save Changes", AppButtonVariant.PrimaryStandard, async () =>
                {
                    if (TryRead(true) is { } edits)
                    {
                        await SaveAsync(edits);
                    }
                }, 42))
            : BuildUnifiedFooter(close);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(BuildUnifiedHeader(canEdit ? "Edit Pay" : "Pay Breakdown"));
        ShowPay();
    }

    private static string Amount(decimal? value) => value?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;

    private PayrollAdjustments? TryRead(bool showErrors)
    {
        bool valid = true;
        decimal? Read(AppTextBox box, bool whole = false)
        {
            string text = box.Text.Trim();
            if (text.Length == 0)
            {
                box.ErrorMessage = string.Empty;
                return null;
            }
            bool ok = UiKit.TryParseNumber(text, out decimal value) && value >= 0m && (!whole || (value == Math.Truncate(value) && value <= 31m));
            box.ErrorMessage = ok || !showErrors ? string.Empty : whole ? "Enter a whole number from 0 to 31." : "Enter an amount of 0 or more.";
            valid &= ok;
            return ok ? value : null;
        }

        decimal? overtime = Read(_txtOvertime);
        decimal? attendance = Read(_txtAttendance);
        decimal? bonus = Read(_txtBonus);
        decimal days = Read(_txtAdvanceDays, whole: true) ?? 0m;
        if (showErrors)
        {
            valid &= _txtRemarks.Validate();
        }
        return valid
            ? new PayrollAdjustments(overtime, attendance, bonus ?? 0m, (int)Math.Min(days, 31m), _txtRemarks.Text.Trim())
            : null;
    }

    private void ShowPay()
    {
        PayrollResult pay = _sheet.Preview is null || TryRead(false) is not { } edits ? _row.Pay : _sheet.Preview(_row, edits);
        Control[] old = _breakdown.Controls.Cast<Control>().ToArray();
        _breakdown.SuspendLayout();
        _breakdown.Controls.Clear();
        _breakdown.Controls.Add(UiKit.Lines(
        [
            .. pay.Lines.Where(l => l.Kind == PayLineKind.Earning).Select(l => (l.Label, UiKit.Peso(l.Amount), false)),
            ("Gross Pay", UiKit.Peso(pay.GrossPay), true),
            .. pay.Lines.Where(l => l.Kind == PayLineKind.Deduction).Select(l => (l.Label, UiKit.Peso(-l.Amount), false)),
            .. pay.IsTaxPending ? new[] { ("Withholding Tax", "Pending", false) } : [],
            ("Total Deductions", UiKit.Peso(-pay.TotalDeductions), true),
            ("Net Pay", UiKit.Peso(pay.NetPay), true),
            .. pay.Lines.Where(l => l.Kind == PayLineKind.Employer).Select(l => (l.Label, UiKit.Peso(l.Amount), false))
        ]));
        _breakdown.ResumeLayout();
        foreach (Control control in old)
        {
            control.Dispose();
        }
    }

    private async Task SaveAsync(PayrollAdjustments edits)
    {
        var result = await AppServices.ForActiveCompanyAsync((token, company) => AppServices.PayrollRuns.SaveEditsAsync(
            token, company, _sheet.Period.Start, _row.Employee.DatabaseId ?? 0, edits));
        if (!AppServices.HandleAuthorizationFailure(result, this))
        {
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
