using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Corrects one day's clock times. Late, undertime, overtime, and status are always recomputed from the times.
/// </summary>
public sealed class EditAttendanceModal : SaveModal
{
    public EditAttendanceModal(AttendanceRecord record)
    {
        Size = new Size(560, 540);
        AppTextBox amIn = TimeField("AM In", record.AmIn, "e.g. 08:00");
        AppTextBox amOut = TimeField("AM Out", record.AmOut, "e.g. 12:00");
        AppTextBox pmIn = TimeField("PM In", record.PmIn, "e.g. 13:00");
        AppTextBox pmOut = TimeField("PM Out", record.PmOut, "e.g. 17:00");
        AppTextBox reason = UiKit.Field("Reason for the change", placeholder: "e.g. Forgot to clock out");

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
                if (!TryRead(amIn, out TimeOnly? a) | !TryRead(amOut, out TimeOnly? b)
                    | !TryRead(pmIn, out TimeOnly? c) | !TryRead(pmOut, out TimeOnly? d))
                {
                    return false;
                }
                var request = new AdjustAttendanceRequest(
                    record.EmployeeId, DateOnly.FromDateTime(record.Date), a, b, c, d, reason.Text);
                var result = await AppServices.ForActiveCompanyAsync(
                    (token, company) => AppServices.Attendance.AdjustAsync(token, company, request));
                return !AppServices.HandleAuthorizationFailure(result, this);
            });
    }

    private static AppTextBox TimeField(string label, TimeSpan? value, string placeholder) =>
        UiKit.Field(label, value?.ToString(@"hh\:mm") ?? string.Empty, placeholder);

    private static bool TryRead(AppTextBox box, out TimeOnly? time)
    {
        time = null;
        box.ErrorMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(box.Text))
        {
            return true;
        }
        if (UiKit.TryParseTime(box.Text, out TimeOnly parsed))
        {
            time = parsed;
            return true;
        }
        box.ErrorMessage = "Use a time like 08:00.";
        return false;
    }
}
