using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>Cancel and Save footer with a body that only closes once the save succeeds.</summary>
public abstract class SaveModal : BaseModalForm
{
    protected void Build(string title, string saveText, Control body, Func<Task<bool>> save)
    {
        Text = title;
        body.Dock = DockStyle.Top;
        var host = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(22, 14, 22, 10)
        };
        host.Controls.Add(body);

        AppButton cancel = UiKit.Button("Cancel", AppButtonVariant.SecondaryOutline, () =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }, 42);
        AppButton ok = UiKit.Button(saveText, AppButtonVariant.PrimaryStandard, async () =>
        {
            if (await save())
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }, 42);

        Controls.Add(host);
        Controls.Add(BuildUnifiedFooter(cancel, ok));
        Controls.Add(BuildUnifiedHeader(title));
        AcceptButton = ok;
    }
}

public sealed class HolidayModal : SaveModal
{
    private static readonly string[] Types = ["Regular holiday", "Special holiday"];

    public HolidayModal(HolidayDto? holiday, DateOnly defaultDate)
    {
        Size = new Size(520, 400);
        DateTimePicker date = UiKit.DatePicker(holiday?.Date ?? defaultDate);
        date.Enabled = holiday is null;
        AppTextBox name = UiKit.Field("Holiday name", holiday?.Name ?? string.Empty, "e.g. Christmas Day");
        FilterDropdown type = UiKit.Dropdown(Types, Types[holiday?.Type == HolidayType.Special ? 1 : 0]);

        Build(holiday is null ? "Add Holiday" : "Edit Holiday", "Save Holiday",
            UiKit.FormGrid((name, null), (UiKit.Labeled("Date", date), UiKit.Labeled("Type", type))),
            async () =>
            {
                var result = await AppServices.ForActiveCompanyAsync((token, company) => AppServices.Configuration.SaveHolidayAsync(
                    token, company, UiKit.ValueOf(date), name.Text, type.SelectedItem == Types[1] ? HolidayType.Special : HolidayType.Regular));
                return !AppServices.HandleAuthorizationFailure(result, this);
            });
    }
}

/// <summary>Adds or changes one of the company's own allowance or deduction categories.</summary>
public sealed class PayItemModal : SaveModal
{
    public static readonly (string Code, string Label)[] Frequencies =
    [
        ("EVERY_PERIOD", "Every payroll"),
        ("FIRST_CUTOFF", "First cutoff only"),
        ("SECOND_CUTOFF", "Second cutoff only")
    ];

    public static readonly (string Code, string Label)[] Eligibilities =
    [
        ("ALL", "All employees"),
        ("MONTHLY", "Monthly staff"),
        ("DAILY", "Daily staff"),
        ("SELECTED", "Selected employees")
    ];

    private static readonly (string Code, string Label)[] Methods =
    [
        ("FIXED", "Fixed amount"),
        ("PERCENT_BASIC", "Percent of basic pay")
    ];

    public static string LabelOf((string Code, string Label)[] options, string code) =>
        options.FirstOrDefault(o => o.Code == code).Label ?? code;

    public static string CodeOf((string Code, string Label)[] options, string label) => options.First(o => o.Label == label).Code;

    public PayItemModal(PayrollItemDto? item, DateOnly earliest, IReadOnlyList<EmployeeDto> employees)
    {
        Size = new Size(640, 720);
        AppTextBox name = UiKit.Field("Name", item?.Name ?? string.Empty, "e.g. Rice Allowance, Uniform");
        FilterDropdown kind = UiKit.Dropdown(["Allowance (adds pay)", "Deduction (reduces pay)"], item?.IsEarning == false ? "Deduction (reduces pay)" : null);
        kind.Enabled = item is null;
        FilterDropdown method = UiKit.Dropdown(Methods.Select(m => m.Label), LabelOf(Methods, item?.CalcMethod ?? "FIXED"));
        decimal shown = item is null ? 0m : item.CalcMethod == "PERCENT_BASIC" ? item.Amount * 100m : item.Amount;
        AppTextBox amount = UiKit.Field("Amount each time (₱ or %)", item is null ? string.Empty : shown.ToString("0.####"), "e.g. 500");
        FilterDropdown frequency = UiKit.Dropdown(Frequencies.Select(f => f.Label), LabelOf(Frequencies, item?.Frequency ?? "EVERY_PERIOD"));
        FilterDropdown eligibility = UiKit.Dropdown(Eligibilities.Select(e => e.Label), LabelOf(Eligibilities, item?.Eligibility ?? "ALL"));
        FilterDropdown taxable = UiKit.Dropdown(["Yes", "No"], item?.IsTaxable == false ? "No" : "Yes");
        DateTimePicker from = UiKit.DatePicker(item is not null && item.EffectiveFrom > earliest ? item.EffectiveFrom : earliest);
        DateTimePicker to = UiKit.DatePicker(item?.EffectiveTo ?? earliest.AddYears(1));
        to.ShowCheckBox = true;
        to.Checked = item?.EffectiveTo is not null;

        var people = new CheckedListBox
        {
            Dock = DockStyle.Top,
            Height = 120,
            CheckOnClick = true,
            BorderStyle = BorderStyle.FixedSingle,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular)
        };
        foreach (EmployeeDto e in employees)
        {
            people.Items.Add($"{e.EmployeeName} ({e.EmployeeCode})", item?.EmployeeIds.Contains(e.EmployeeId) == true);
        }
        TableLayoutPanel peopleBox = UiKit.Labeled("Selected employees", people);
        peopleBox.Height = 150;
        void ShowPeople() => peopleBox.Visible = eligibility.SelectedItem == "Selected employees";
        eligibility.SelectedItemChanged += (_, _) => ShowPeople();
        TableLayoutPanel taxBox = UiKit.Labeled("Taxable", taxable);
        void ShowTax() => taxBox.Visible = kind.SelectedItem.StartsWith("Allowance", StringComparison.Ordinal);
        kind.SelectedItemChanged += (_, _) => ShowTax();
        ShowPeople();
        ShowTax();

        Build(item is null ? "Add Allowance or Deduction" : "Edit " + item.Name, "Save",
            UiKit.FormGrid(
                (name, null),
                (UiKit.Labeled("Type", kind), UiKit.Labeled("Computed as", method)),
                (amount, UiKit.Labeled("When", frequency)),
                (UiKit.Labeled("Who", eligibility), taxBox),
                (peopleBox, null),
                (UiKit.Labeled("Starts on", from), UiKit.Labeled("Ends on (optional)", to))),
            async () =>
            {
                if (!UiKit.TryParseNumber(amount.Text, out decimal value))
                {
                    amount.ErrorMessage = "Enter a number.";
                    return false;
                }
                amount.ErrorMessage = string.Empty;
                string calc = CodeOf(Methods, method.SelectedItem);
                var request = new SaveItemRequest(
                    item?.ItemTypeId,
                    name.Text,
                    kind.SelectedItem.StartsWith("Allowance", StringComparison.Ordinal),
                    CodeOf(Frequencies, frequency.SelectedItem),
                    calc,
                    calc == "PERCENT_BASIC" ? value / 100m : value,
                    CodeOf(Eligibilities, eligibility.SelectedItem),
                    taxable.SelectedItem == "Yes",
                    UiKit.ValueOf(from),
                    to.Checked ? UiKit.ValueOf(to) : null,
                    people.CheckedIndices.Cast<int>().Select(i => employees[i].EmployeeId).ToList());
                var result = await AppServices.ForActiveCompanyAsync(
                    (token, company) => AppServices.Configuration.SaveItemAsync(token, company, request));
                return !AppServices.HandleAuthorizationFailure(result, this);
            });
    }
}
