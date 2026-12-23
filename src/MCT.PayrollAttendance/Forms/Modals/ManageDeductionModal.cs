using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>Adds an employee loan, cash advance, or other amount that payroll deducts until it is paid.</summary>
public class ManageDeductionModal : SaveModal
{
    private static readonly (string Code, string Label)[] Types =
    [
        (PayrollItemCodes.Loan, "Employee Loan"),
        (PayrollItemCodes.CashAdvance, "Cash Advance"),
        (PayrollItemCodes.OtherDeduction, "Other Deduction")
    ];

    public ManageDeductionModal(IReadOnlyList<EmployeeDto> employees)
    {
        Size = new Size(620, 540);
        string Name(EmployeeDto e) => $"{e.EmployeeName} ({e.EmployeeCode})";
        FilterDropdown employee = UiKit.Dropdown(employees.Select(Name));
        FilterDropdown type = UiKit.Dropdown(Types.Select(t => t.Label));
        FilterDropdown start = UiKit.Dropdown(["This cutoff", "Next cutoff"]);
        AppTextBox description = UiKit.Field("Description (shown on the payslip)", placeholder: "e.g. Emergency cash advance");
        AppTextBox balance = UiKit.Field("Total to repay (₱)", placeholder: "2000.00");
        AppTextBox amount = UiKit.Field("Deduct each payroll (₱)", placeholder: "500.00");

        Build("Add Loan or Cash Advance", "Add",
            UiKit.FormGrid(
                (UiKit.Labeled("Employee", employee), null),
                (UiKit.Labeled("Type", type), UiKit.Labeled("First deduction", start)),
                (description, null),
                (balance, amount)),
            async () =>
            {
                bool hasBalance = UiKit.TryParseNumber(balance.Text, out decimal total);
                bool hasAmount = UiKit.TryParseNumber(amount.Text, out decimal installment);
                balance.ErrorMessage = hasBalance ? string.Empty : "Enter an amount.";
                amount.ErrorMessage = hasAmount ? string.Empty : "Enter an amount.";
                if (!hasBalance || !hasAmount)
                {
                    return false;
                }
                var request = new CreateLoanRequest(
                    employees.First(e => Name(e) == employee.SelectedItem).EmployeeId,
                    Types.First(t => t.Label == type.SelectedItem).Code,
                    description.Text,
                    total,
                    installment,
                    start.SelectedItem == "Next cutoff");
                var result = await AppServices.ForActiveCompanyAsync((token, company) => AppServices.Loans.CreateAsync(token, company, request));
                return !AppServices.HandleAuthorizationFailure(result, this);
            });
    }
}
