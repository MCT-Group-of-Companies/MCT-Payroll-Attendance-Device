using System.Globalization;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Operations;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Modal to add an Employee Loan, Cash Advance, or Other Company Deduction.
/// </summary>
public class ManageDeductionModal : BaseModalForm
{
    private readonly IReadOnlyList<EmployeeRecord> _employees;
    private readonly FilterDropdown _cmbEmployee;
    private readonly FilterDropdown _cmbCategory;
    private readonly AppTextBox _txtDescription;
    private readonly AppTextBox _txtAmount;
    private readonly AppTextBox _txtBalance;
    private readonly Label _lblError;

    public EmployeeDeductionItem? CreatedItem { get; private set; }

    public ManageDeductionModal()
    {
        Text = "Add Employee Deduction";
        Size = new Size(520, 480);
        Padding = new Padding(1);

        _employees = CompanyScopeLoader.LoadActiveCompanyEmployeesSync(Permission.ManageDeductions)
            .Where(e => e.Status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var header = BuildUnifiedHeader("Add Loan / Cash Advance / Deduction");

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Cancel",
            Size = new Size(110, 40)
        };
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var btnSave = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Add Deduction",
            Size = new Size(150, 40),
            Margin = new Padding(10, 0, 0, 0)
        };
        btnSave.Click += async (_, _) => await SaveAsync();

        var footer = BuildUnifiedFooter(btnCancel, btnSave);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 14, 24, 12)
        };

        _cmbEmployee = new FilterDropdown { Dock = DockStyle.Top, Height = 40 };
        _cmbEmployee.SetItems(_employees.Select(e => $"{e.FullName} ({e.EmployeeId})").ToArray());

        _cmbCategory = new FilterDropdown { Dock = DockStyle.Top, Height = 40 };
        _cmbCategory.SetItems(["Employee Loan", "Cash Advance", "Other Company Deduction"], "Employee Loan");

        _txtDescription = new AppTextBox
        {
            LabelText = "Description",
            PlaceholderText = "e.g. Emergency Cash Advance, SSS Loan, Uniform",
            Dock = DockStyle.Top,
            Height = 68,
            BoxHeight = 40
        };

        _txtAmount = new AppTextBox
        {
            LabelText = "Amount Per Payroll (PHP)",
            PlaceholderText = "500.00",
            Dock = DockStyle.Top,
            Height = 68,
            BoxHeight = 40
        };

        _txtBalance = new AppTextBox
        {
            LabelText = "Total Loan / Advance Balance (PHP)",
            PlaceholderText = "2000.00",
            Dock = DockStyle.Top,
            Height = 68,
            BoxHeight = 40
        };

        _lblError = new Label
        {
            Dock = DockStyle.Top,
            Height = 24,
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true
        };

        body.Controls.Add(_lblError);
        body.Controls.Add(_txtBalance);
        body.Controls.Add(_txtAmount);
        body.Controls.Add(_txtDescription);
        body.Controls.Add(WrapDropdown("Deduction Type", _cmbCategory));
        body.Controls.Add(WrapDropdown("Employee", _cmbEmployee));

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = btnSave;
    }

    private static Panel WrapDropdown(string label, FilterDropdown dd)
    {
        var p = new Panel { Dock = DockStyle.Top, Height = 68, BackColor = AppTheme.Colors.SurfaceModal };
        var lbl = new Label
        {
            Text = label,
            Dock = DockStyle.Top,
            Height = 22,
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true
        };
        p.Controls.Add(dd);
        p.Controls.Add(lbl);
        return p;
    }

    private async Task SaveAsync()
    {
        _lblError.Text = string.Empty;
        if (_employees.Count == 0)
        {
            _lblError.Text = "No active employees available.";
            return;
        }

        var emp = _employees.FirstOrDefault(e => $"{e.FullName} ({e.EmployeeId})" == _cmbEmployee.SelectedItem) ?? _employees[0];

        if (!decimal.TryParse(_txtAmount.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amount) || amount <= 0)
        {
            _lblError.Text = "Enter a valid positive amount per payroll.";
            return;
        }

        decimal.TryParse(_txtBalance.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal balance);

        var category = _cmbCategory.SelectedItem switch
        {
            "Employee Loan" => DeductionCategory.EmployeeLoan,
            "Cash Advance" => DeductionCategory.CashAdvance,
            _ => DeductionCategory.OtherCompanyDeduction
        };

        CreatedItem = DeductionStore.Shared.AddDeduction(
            emp,
            category,
            string.IsNullOrWhiteSpace(_txtDescription.Text) ? _cmbCategory.SelectedItem : _txtDescription.Text,
            amount,
            balance > 0 ? balance : amount);

        if (AppSession.ActiveCompanyId is long companyId)
        {
            var auditRes = await AppServices.Operations.RecordDeductionAddedAsync(
                AppSession.SessionToken,
                companyId,
                CreatedItem.DeductionId,
                emp.EmployeeId,
                emp.FullName,
                category.ToString(),
                CreatedItem.Description,
                CreatedItem.AmountPerPeriod,
                CreatedItem.TotalBalance);

            if (AppServices.HandleAuthorizationFailure(auditRes, this))
            {
                DeductionStore.Shared.RemoveDeduction(CreatedItem.DeductionId);
                CreatedItem = null;
                return;
            }
        }

        DialogResult = DialogResult.OK;
        Close();
    }
}
