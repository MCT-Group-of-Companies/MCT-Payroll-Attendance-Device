using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;
using MCT.PayrollAttendance.Services.Validation;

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
        Size = new Size(620, 560);
        MinimumSize = new Size(560, 540);
        string Name(EmployeeDto e) => $"{e.EmployeeName} ({e.EmployeeCode})";
        FilterDropdown employee = UiKit.Dropdown(employees.Select(Name));
        FilterDropdown type = UiKit.Dropdown(Types.Select(t => t.Label));
        FilterDropdown start = UiKit.Dropdown(["This cutoff", "Next cutoff"]);
        AppTextBox description = UiKit.Field("Description (shown on the payslip)", placeholder: "e.g. Emergency cash advance");
        description.MaxLength = 150;

        AppTextBox amount = UiKit.Field("Deduct each payroll (₱)", placeholder: "500.00");
        amount.InputMode = AppInputMode.Money;
        amount.IsRequired = true;
        amount.MinValue = 0.01m;
        amount.MaxValue = PayrollConfigValidator.MaxMoneyValue;

        AppTextBox balance = UiKit.Field("Total to repay (₱)", placeholder: "2000.00");
        balance.InputMode = AppInputMode.Money;
        balance.IsRequired = true;
        balance.MinValue = 0.01m;
        balance.MaxValue = PayrollConfigValidator.MaxMoneyValue;
        balance.CustomValidator = raw =>
        {
            string? err = FieldValidationRules.ValidateMoney(raw, "Total to repay", 0.01m, PayrollConfigValidator.MaxMoneyValue, required: true, out decimal bal);
            if (err is not null) return err;
            if (decimal.TryParse(amount.Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal inst) && bal < inst)
            {
                return "Total to repay must be at least the per-payroll deduction.";
            }
            return null;
        };

        Build("Add Loan or Cash Advance", "Add",
            UiKit.FormGrid(
                (UiKit.Labeled("Employee", employee), null),
                (UiKit.Labeled("Type", type), UiKit.Labeled("First deduction", start)),
                (description, null),
                (balance, amount)),
            async () =>
            {
                bool valid = description.Validate() & amount.Validate() & balance.Validate();
                if (!valid)
                {
                    return false;
                }
                decimal.TryParse(balance.Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal total);
                decimal.TryParse(amount.Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal installment);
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
