using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Corrects one day's clock times (AM, PM, and OT) and required remarks.
/// Upserts on virtual Unconfirmed days, reconciles Projected days, and prompts before reopening an Approved cutoff.
/// </summary>
public sealed class EditAttendanceModal : SaveModal
{
    public EditAttendanceModal(AttendanceRecord record)
    {
        Size = new Size(600, 660);
        MinimumSize = new Size(560, 620);

        AppTextBox amIn = TimeField("AM In", record.AmIn, "e.g. 08:00");
        AppTextBox amOut = TimeField("AM Out", record.AmOut, "e.g. 12:00");
        AppTextBox pmIn = TimeField("PM In", record.PmIn, "e.g. 13:00");
        AppTextBox pmOut = TimeField("PM Out", record.PmOut, "e.g. 17:00");
        AppTextBox otIn = TimeField("OT In (Optional)", record.OtIn, "e.g. 18:00");
        AppTextBox otOut = TimeField("OT Out (Optional)", record.OtOut, "e.g. 20:00");
        AppTextBox reason = UiKit.Field("Reason / Remarks (Required)", record.Remarks, "e.g. Forgot to clock out");
        reason.MaxLength = 250;

        amIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "AM In", out _);
        amOut.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "AM Out", out _);
        pmIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "PM In", out _);
        pmOut.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "PM Out", out _);
        otIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "OT In", out _);
        otOut.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "OT Out", out _);
        reason.CustomValidator = raw => string.IsNullOrWhiteSpace(raw) ? "Remarks / reason is required." : null;

        string stateTag = record.IsVirtualUnconfirmed ? " [Unconfirmed Day]" : record.IsProjected ? " [Projected]" : string.Empty;
        Label employee = UiKit.Text(
            $"{record.EmployeeName} ({record.EmployeeId})  ·  {record.FormattedDate}{stateTag}",
            AppTheme.Typography.CreateFont(11f, FontStyle.Bold),
            AppTheme.Colors.TextDark);
        employee.Height = 32;
        employee.Margin = new Padding(6, 0, 6, 0);

        Label hint = UiKit.Text(
            "Enter AM/PM punches and optional OT In/Out. Leave all six blank to record Absent.",
            AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            AppTheme.Colors.TextSecondary);
        hint.Height = 28;
        hint.Margin = new Padding(6, 0, 6, 0);

        Build(
            record.IsVirtualUnconfirmed ? "Record Daily Attendance" : "Adjust Daily Attendance",
            "Save Attendance",
            UiKit.FormGrid(
                (employee, null),
                (amIn, amOut),
                (pmIn, pmOut),
                (otIn, otOut),
                (hint, null),
                (reason, null)),
            async () =>
            {
                bool valid = amIn.Validate() & amOut.Validate() & pmIn.Validate() & pmOut.Validate()
                    & otIn.Validate() & otOut.Validate() & reason.Validate();
                if (!valid)
                {
                    return false;
                }

                FieldValidationRules.ValidateOptionalTime(amIn.Text, "AM In", out var aTs);
                FieldValidationRules.ValidateOptionalTime(amOut.Text, "AM Out", out var bTs);
                FieldValidationRules.ValidateOptionalTime(pmIn.Text, "PM In", out var cTs);
                FieldValidationRules.ValidateOptionalTime(pmOut.Text, "PM Out", out var dTs);
                FieldValidationRules.ValidateOptionalTime(otIn.Text, "OT In", out var eTs);
                FieldValidationRules.ValidateOptionalTime(otOut.Text, "OT Out", out var fTs);

                AdjustAttendanceRequest BuildReq(bool confirmReopen) => new(
                    record.EmployeeId,
                    DateOnly.FromDateTime(record.Date),
                    aTs.HasValue ? TimeOnly.FromTimeSpan(aTs.Value) : null,
                    bTs.HasValue ? TimeOnly.FromTimeSpan(bTs.Value) : null,
                    cTs.HasValue ? TimeOnly.FromTimeSpan(cTs.Value) : null,
                    dTs.HasValue ? TimeOnly.FromTimeSpan(dTs.Value) : null,
                    reason.Text.Trim(),
                    eTs.HasValue ? TimeOnly.FromTimeSpan(eTs.Value) : null,
                    fTs.HasValue ? TimeOnly.FromTimeSpan(fTs.Value) : null,
                    ConfirmReopenApproved: confirmReopen);

                var result = await AppServices.ForActiveCompanyAsync(
                    (token, company) => AppServices.Attendance.AdjustDailyAttendanceAsync(token, company, BuildReq(false)));

                if (!result.IsSuccess && result.ErrorCode == ServiceErrorCode.ApprovedCutoffConfirmationRequired)
                {
                    if (!ConfirmModal.Show(
                        this,
                        "Reopen Approved Payroll?",
                        result.Message + "\n\nProceeding will return the payroll to FOR REVIEW and remove scheduled deduction entries until re-approved.",
                        "Reopen and Save",
                        isDestructive: true))
                    {
                        return false;
                    }

                    result = await AppServices.ForActiveCompanyAsync(
                        (token, company) => AppServices.Attendance.AdjustDailyAttendanceAsync(token, company, BuildReq(true)));
                }

                return !AppServices.HandleAuthorizationFailure(result, this);
            });
    }

    private static AppTextBox TimeField(string label, TimeSpan? value, string placeholder) =>
        UiKit.Field(label, value?.ToString(@"hh\:mm") ?? string.Empty, placeholder);
}
