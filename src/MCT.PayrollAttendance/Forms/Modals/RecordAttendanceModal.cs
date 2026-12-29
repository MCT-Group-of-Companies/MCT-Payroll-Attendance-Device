using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Payroll;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Records a manual daily attendance entry for an active employee in the active company and cutoff.
/// Confirms before overwriting an existing persisted row and enforces Approved reopen / Distributed locks.
/// </summary>
public sealed class RecordAttendanceModal : SaveModal
{
    public RecordAttendanceModal(
        PayrollPeriod period,
        IReadOnlyList<StagedEmployeeOption> activeEmployees,
        IReadOnlyCollection<AttendanceRecord> existingRecords)
    {
        Size = new Size(620, 700);
        MinimumSize = new Size(580, 660);
        ApplyModalSize(ModalSize.Large);

        List<string> employeeLabels = activeEmployees
            .Select(e => $"{e.EmployeeName} ({e.EmployeeCode})")
            .ToList();
        FilterDropdown ddEmployee = UiKit.Dropdown(employeeLabels, employeeLabels[0]);

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        DateOnly defaultDate = today < period.Start
            ? period.Start
            : (today > period.End ? period.End : today);
        AntdUI.DatePicker dtDate = UiKit.DatePicker(defaultDate);
        dtDate.MinDate = period.Start.ToDateTime(TimeOnly.MinValue);
        dtDate.MaxDate = period.End.ToDateTime(TimeOnly.MinValue);

        AppTextBox firstIn = UiKit.Field("1st Timezone In", string.Empty, "e.g. 08:00");
        AppTextBox firstOut = UiKit.Field("1st Timezone Out", string.Empty, "e.g. 12:00");
        AppTextBox secondIn = UiKit.Field("2nd Timezone In", string.Empty, "e.g. 13:00");
        AppTextBox secondOut = UiKit.Field("2nd Timezone Out", string.Empty, "e.g. 17:00");
        AppTextBox otIn = UiKit.Field("OT In (Optional)", string.Empty, "e.g. 18:00");
        AppTextBox otOut = UiKit.Field("OT Out (Optional)", string.Empty, "e.g. 20:00");
        AppTextBox reason = UiKit.Field("Reason / Remarks (Required)", string.Empty, "e.g. Manual attendance entry");
        reason.MaxLength = 250;

        firstIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "1st Timezone In", out _);
        firstOut.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "1st Timezone Out", out _);
        secondIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "2nd Timezone In", out _);
        secondOut.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "2nd Timezone Out", out _);
        otIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "OT In", out _);
        otOut.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "OT Out", out _);
        reason.CustomValidator = raw => string.IsNullOrWhiteSpace(raw) ? "Remarks / reason is required." : null;

        Label periodInfo = UiKit.Text(
            $"Cutoff: {period.Label}  ({period.Start:MMM d, yyyy} - {period.End:MMM d, yyyy})",
            AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            AppTheme.Colors.TextDark);
        periodInfo.Height = 28;
        periodInfo.Margin = new Padding(6, 0, 6, 0);

        Label hint = UiKit.Text(
            "Enter 1st Timezone and 2nd Timezone punches plus optional OT In/Out. Leave all six blank to record Absent.",
            AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            AppTheme.Colors.TextSecondary);
        hint.Height = 28;
        hint.Margin = new Padding(6, 0, 6, 0);

        var existingKeys = existingRecords
            .Where(r => !r.IsVirtualUnconfirmed)
            .Select(r => (r.EmployeeId.Trim().ToUpperInvariant(), DateOnly.FromDateTime(r.Date)))
            .ToHashSet();

        Build(
            "Record Attendance",
            "Save Attendance",
            UiKit.FormGrid(
                (periodInfo, null),
                (UiKit.Labeled("Employee", ddEmployee), UiKit.Labeled("Attendance Date", dtDate)),
                (firstIn, firstOut),
                (secondIn, secondOut),
                (otIn, otOut),
                (hint, null),
                (reason, null)),
            async () =>
            {
                bool valid = firstIn.Validate() & firstOut.Validate() & secondIn.Validate() & secondOut.Validate()
                    & otIn.Validate() & otOut.Validate() & reason.Validate();
                if (!valid)
                {
                    return false;
                }

                StagedEmployeeOption? chosen = activeEmployees.FirstOrDefault(
                    e => $"{e.EmployeeName} ({e.EmployeeCode})" == ddEmployee.SelectedItem);
                if (chosen is null)
                {
                    UiKit.Warn(this, "Select an active employee first.");
                    return false;
                }

                DateOnly selectedDate = UiKit.ValueOf(dtDate);
                if (existingKeys.Contains((chosen.EmployeeCode.Trim().ToUpperInvariant(), selectedDate)))
                {
                    if (!ConfirmModal.Show(
                        this,
                        "Overwrite Existing Attendance?",
                        $"An attendance record already exists for {chosen.EmployeeName} ({chosen.EmployeeCode}) on {selectedDate:MMM d, yyyy}.\n\nDo you want to overwrite it with these punches?",
                        "Overwrite",
                        isDestructive: true))
                    {
                        return false;
                    }
                }

                FieldValidationRules.ValidateOptionalTime(firstIn.Text, "1st Timezone In", out var aTs);
                FieldValidationRules.ValidateOptionalTime(firstOut.Text, "1st Timezone Out", out var bTs);
                FieldValidationRules.ValidateOptionalTime(secondIn.Text, "2nd Timezone In", out var cTs);
                FieldValidationRules.ValidateOptionalTime(secondOut.Text, "2nd Timezone Out", out var dTs);
                FieldValidationRules.ValidateOptionalTime(otIn.Text, "OT In", out var eTs);
                FieldValidationRules.ValidateOptionalTime(otOut.Text, "OT Out", out var fTs);

                AdjustAttendanceRequest BuildReq(bool confirmReopen) => new(
                    chosen.EmployeeCode,
                    selectedDate,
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
}
