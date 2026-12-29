using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>Records that a cash bond was given back in full. The money itself is paid outside payroll.</summary>
public sealed class ReturnBondModal : SaveModal
{
    public ReturnBondModal(LoanDto bond)
    {
        Size = new Size(640, 405);
        ApplyModalSize(ModalSize.Medium);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        AntdUI.DatePicker date = UiKit.DatePicker(today);
        date.AccessibleName = "Date returned";
        date.MaxDate = DateTime.Today;
        AppTextBox note = UiKit.Field("Note (optional)", placeholder: "e.g. Paid in cash on the last day");
        note.AccessibleName = "Note";
        note.MaxLength = 250;
        Label message = UiKit.Text(
            $"{bond.EmployeeName} gets back the full {UiKit.Peso(bond.Held)}. This only records the return, and it cannot be undone. Payroll does not pay it out.",
            AppTheme.Typography.Body(), AppTheme.Colors.TextPrimary);
        message.Height = 62;
        message.Margin = new Padding(6, 0, 6, 6);

        Build("Record Cash Bond Return", "Record Return",
            UiKit.FormGrid((message, null), (UiKit.Labeled("Date returned", date), null), (note, null)),
            async () =>
            {
                if (!note.Validate())
                {
                    return false;
                }
                var result = await AppServices.ForActiveCompanyAsync((token, company) =>
                    AppServices.Loans.ReturnBondAsync(token, company, bond.DeductionId, UiKit.ValueOf(date), note.Text));
                return !AppServices.HandleAuthorizationFailure(result, this);
            });
    }
}
