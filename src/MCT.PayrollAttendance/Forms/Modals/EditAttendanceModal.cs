using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Corrects one day's clock times. Late, undertime, overtime, and status are always recomputed from the times.
/// </summary>
public sealed class EditAttendanceModal : SaveModal
{
    public EditAttendanceModal(AttendanceRecord record)
    {
        Size = new Size(580, 580);
        MinimumSize = new Size(540, 550);
        AppTextBox amIn = TimeField("AM In", record.AmIn, "e.g. 08:00");
        AppTextBox amOut = TimeField("AM Out", record.AmOut, "e.g. 12:00");
        AppTextBox pmIn = TimeField("PM In", record.PmIn, "e.g. 13:00");
        AppTextBox pmOut = TimeField("PM Out", record.PmOut, "e.g. 17:00");
        AppTextBox reason = UiKit.Field("Reason for the change", placeholder: "e.g. Forgot to clock out");
        reason.MaxLength = 250;

        amIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "AM In", out _);
        amOut.CustomValidator = raw =>
        {
            string? err = FieldValidationRules.ValidateOptionalTime(raw, "AM Out", out var outTs);
            if (err is not null) return err;
            if (outTs.HasValue && FieldValidationRules.ValidateOptionalTime(amIn.Text, "AM In", out var inTs) is null && inTs.HasValue && outTs.Value <= inTs.Value)
            {
                return "AM Out must be after AM In.";
            }
            return null;
        };
        pmIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "PM In", out _);
        pmOut.CustomValidator = raw =>
        {
            string? err = FieldValidationRules.ValidateOptionalTime(raw, "PM Out", out var outTs);
            if (err is not null) return err;
            if (outTs.HasValue && FieldValidationRules.ValidateOptionalTime(pmIn.Text, "PM In", out var inTs) is null && inTs.HasValue && outTs.Value <= inTs.Value)
            {
                return "PM Out must be after PM In.";
            }
            return null;
        };

        Label employee = UiKit.Text($"{record.EmployeeName} ({record.EmployeeId})  ·  {record.FormattedDate}",
            AppTheme.Typography.CreateFont(11f, FontStyle.Bold), AppTheme.Colors.TextDark);
        employee.Height = 32;
        employee.Margin = new Padding(6, 0, 6, 0);
        Label hint = UiKit.Text("Full day: AM In and PM Out. Half day: one pair. Absent: leave all four blank.",
            AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular), AppTheme.Colors.TextSecondary);
        hint.Height = 28;
        hint.Margin = new Padding(6, 0, 6, 0);

        Build("Adjust Attendance", "Save Adjustment",
            UiKit.FormGrid((employee, null), (amIn, amOut), (pmIn, pmOut), (hint, null), (reason, null)),
            async () =>
            {
                bool valid = amIn.Validate() & amOut.Validate() & pmIn.Validate() & pmOut.Validate() & reason.Validate();
                if (!valid)
                {
                    return false;
                }
                FieldValidationRules.ValidateOptionalTime(amIn.Text, "AM In", out var aTs);
                FieldValidationRules.ValidateOptionalTime(amOut.Text, "AM Out", out var bTs);
                FieldValidationRules.ValidateOptionalTime(pmIn.Text, "PM In", out var cTs);
                FieldValidationRules.ValidateOptionalTime(pmOut.Text, "PM Out", out var dTs);
                var request = new AdjustAttendanceRequest(
                    record.EmployeeId,
                    DateOnly.FromDateTime(record.Date),
                    aTs.HasValue ? TimeOnly.FromTimeSpan(aTs.Value) : null,
                    bTs.HasValue ? TimeOnly.FromTimeSpan(bTs.Value) : null,
                    cTs.HasValue ? TimeOnly.FromTimeSpan(cTs.Value) : null,
                    dTs.HasValue ? TimeOnly.FromTimeSpan(dTs.Value) : null,
                    reason.Text);
                var result = await AppServices.ForActiveCompanyAsync(
                    (token, company) => AppServices.Attendance.AdjustAsync(token, company, request));
                return !AppServices.HandleAuthorizationFailure(result, this);
            });
    }

    private static AppTextBox TimeField(string label, TimeSpan? value, string placeholder) =>
        UiKit.Field(label, value?.ToString(@"hh\:mm") ?? string.Empty, placeholder);
}
