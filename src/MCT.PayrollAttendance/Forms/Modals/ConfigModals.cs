using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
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
        Size = new Size(640, 360);
        ApplyModalSize(ModalSize.Medium);
        AntdUI.DatePicker date = UiKit.DatePicker(holiday?.Date ?? defaultDate);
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
        ("SELECTED", "Selected employees")
    ];

    private static readonly (string Code, string Label)[] Methods =
    [
        ("FIXED", "Fixed amount"),
        ("PERCENT_BASIC", "Percent of basic pay")
    ];

    internal static CheckedListBox PeopleList(IReadOnlyList<EmployeeDto> employees, IReadOnlyList<long>? selected)
    {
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
            people.Items.Add($"{e.EmployeeName} ({e.EmployeeCode})", selected?.Contains(e.EmployeeId) == true);
        }
        return people;
    }

    public static string LabelOf((string Code, string Label)[] options, string code) =>
        options.FirstOrDefault(o => o.Code == code).Label ?? code;

    public static string CodeOf((string Code, string Label)[] options, string label) => options.First(o => o.Label == label).Code;

    /// <summary>Null after OK means a payroll was approved in the meantime: nothing was saved and the start date moved.</summary>
    public ItemSaved? Saved { get; private set; }

    /// <param name="start">The day this change will start. The user sees it here and cannot choose it.</param>
    public PayItemModal(PayrollItemDto? item, DateOnly start, IReadOnlyList<EmployeeDto> employees)
    {
        Size = new Size(800, 600);
        ApplyModalSize(ModalSize.Large);
        AppTextBox name = UiKit.Field("Name", item?.Name ?? string.Empty, "e.g. Rice Allowance, Uniform");
        FilterDropdown kind = UiKit.Dropdown(["Allowance (adds pay)", "Deduction (reduces pay)"], item?.IsEarning == false ? "Deduction (reduces pay)" : null);
        kind.Enabled = item is null;
        FilterDropdown method = UiKit.Dropdown(Methods.Select(m => m.Label), LabelOf(Methods, item?.CalcMethod ?? "FIXED"));
        decimal shown = item is null ? 0m : item.CalcMethod == "PERCENT_BASIC" ? item.Amount * 100m : item.Amount;
        AppTextBox amount = UiKit.Field("Amount each time (₱ or %)", item is null ? string.Empty : shown.ToString("0.####"), "e.g. 500");
        FilterDropdown frequency = UiKit.Dropdown(Frequencies.Select(f => f.Label), LabelOf(Frequencies, item?.Frequency ?? "EVERY_PERIOD"));
        FilterDropdown eligibility = UiKit.Dropdown(Eligibilities.Select(e => e.Label), LabelOf(Eligibilities, item?.Eligibility ?? "ALL"));
        FilterDropdown taxable = UiKit.Dropdown(["Yes", "No"], item?.IsTaxable == false ? "No" : "Yes");
        DateOnly? end = item?.EffectiveTo >= start ? item.EffectiveTo : null;
        AntdUI.DatePicker to = UiKit.DatePicker(end, allowClear: true, placeholder: "No end date");
        to.MinDate = start.ToDateTime(TimeOnly.MinValue);
        Label starts = UiKit.Text(
            $"{(item is null ? "Starts" : "This change starts")} on {UiKit.Date(start)}. Approved payrolls stay the same.",
            AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular), AppTheme.Colors.TextSecondary);
        starts.Margin = new Padding(6, 4, 6, 4);

        CheckedListBox people = PeopleList(employees, item?.EmployeeIds);
        TableLayoutPanel peopleBox = UiKit.Labeled("Selected employees", UiKit.RoundedListCard(people, DockStyle.Top, height: 124));
        peopleBox.Height = 150;
        void ShowPeople()
        {
            bool show = eligibility.SelectedItem == "Selected employees";
            peopleBox.Visible = show;
            int targetH = show ? 740 : 600;
            MinimumSize = new Size(Width, targetH);
            Height = targetH;
        }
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
                (UiKit.Labeled("Ends on (optional)", to), starts)),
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
                    to.Value.HasValue ? DateOnly.FromDateTime(to.Value.Value.Date) : null,
                    people.CheckedIndices.Cast<int>().Select(i => employees[i].EmployeeId).ToList());
                var result = await AppServices.ForActiveCompanyAsync(
                    (token, company) => AppServices.Configuration.SaveItemAsync(token, company, request, start));
                Saved = result.Data;
                return !AppServices.HandleAuthorizationFailure(result, this) || result.ErrorCode == ServiceErrorCode.StartDateChanged;
            });
    }
}

/// <summary>
/// Adds a contribution besides SSS, PhilHealth, and Pag-IBIG, or changes who pays it. The rates of an existing one are
/// changed in the table on the Contributions tab.
/// </summary>
public sealed class ContributionModal : SaveModal
{
    private const string Percent = "Percent of monthly salary";
    private const string Fixed = "Fixed amount per month";

    /// <summary>Null after OK means a payroll was approved in the meantime: nothing was saved and the start date moved.</summary>
    public ItemSaved? Saved { get; private set; }

    /// <param name="start">The day this change will start. The user sees it here and cannot choose it.</param>
    public ContributionModal(CompanyContributionDto? contribution, DateOnly start, IReadOnlyList<EmployeeDto> employees)
    {
        bool isNew = contribution is null;
        Size = new Size(640, isNew ? 640 : 480);
        AppTextBox name = UiKit.Field("Name", contribution?.Name ?? string.Empty, "e.g. HMO, Provident Fund, Union Dues");
        FilterDropdown method = UiKit.Dropdown([Percent, Fixed], Percent);
        FilterDropdown frequency = UiKit.Dropdown(PayItemModal.Frequencies.Select(f => f.Label));
        AppTextBox employeeShare = UiKit.Field("Employee share (% or ₱)", string.Empty, "e.g. 2");
        AppTextBox employerShare = UiKit.Field("Employer share (% or ₱)", string.Empty, "0 if the company pays nothing");
        FilterDropdown eligibility = UiKit.Dropdown(
            PayItemModal.Eligibilities.Select(e => e.Label), PayItemModal.LabelOf(PayItemModal.Eligibilities, contribution?.Eligibility ?? "ALL"));
        FilterDropdown beforeTax = UiKit.Dropdown(["No", "Yes"], contribution?.IsBeforeTax == true ? "Yes" : "No");
        CheckedListBox people = PayItemModal.PeopleList(employees, contribution?.EmployeeIds);
        TableLayoutPanel peopleBox = UiKit.Labeled("Selected employees", people);
        peopleBox.Height = 150;
        void ShowPeople() => peopleBox.Visible = eligibility.SelectedItem == "Selected employees";
        eligibility.SelectedItemChanged += (_, _) => ShowPeople();
        ShowPeople();
        Label starts = UiKit.Text(
            $"{(isNew ? "Starts" : "This change starts")} on {UiKit.Date(start)}. Approved payrolls stay the same.",
            AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular), AppTheme.Colors.TextSecondary);
        starts.Margin = new Padding(6, 4, 6, 4);

        var rows = new List<(Control, Control?)> { (name, null) };
        if (isNew)
        {
            rows.Add((UiKit.Labeled("Computed as", method), UiKit.Labeled("Deduct", frequency)));
            rows.Add((employeeShare, employerShare));
        }
        rows.Add((UiKit.Labeled("Who", eligibility), UiKit.Labeled("Deduct before tax", beforeTax)));
        rows.Add((peopleBox, null));
        rows.Add((starts, null));

        Build(isNew ? "Add Contribution" : "Edit " + contribution!.Name, "Save", UiKit.FormGrid([.. rows]), async () =>
        {
            ContributionRateInput? rate = null;
            if (isNew)
            {
                bool okEmployee = TryRead(employeeShare, out decimal own);
                bool okEmployer = TryRead(employerShare, out decimal employer);
                if (!okEmployee || !okEmployer)
                {
                    return false;
                }
                bool percent = method.SelectedItem == Percent;
                rate = new ContributionRateInput(
                    0m, percent ? "PERCENT" : "FIXED", percent ? own / 100m : own, percent ? employer / 100m : employer);
            }
            var request = new SaveContributionRequest(
                contribution?.ItemTypeId,
                name.Text,
                PayItemModal.CodeOf(PayItemModal.Eligibilities, eligibility.SelectedItem),
                beforeTax.SelectedItem == "Yes",
                people.CheckedIndices.Cast<int>().Select(i => employees[i].EmployeeId).ToList(),
                PayItemModal.CodeOf(PayItemModal.Frequencies, frequency.SelectedItem),
                rate);
            var result = await AppServices.ForActiveCompanyAsync(
                (token, company) => AppServices.Configuration.SaveContributionAsync(token, company, request, start));
            Saved = result.Data;
            return !AppServices.HandleAuthorizationFailure(result, this) || result.ErrorCode == ServiceErrorCode.StartDateChanged;
        });
    }

    private static bool TryRead(AppTextBox box, out decimal value)
    {
        bool ok = UiKit.TryParseNumber(box.Text, out value);
        box.ErrorMessage = ok ? string.Empty : "Enter a number.";
        return ok;
    }
}

/// <summary>Adds or changes one of the company's shifts, and shows the paid hours while the user types.</summary>
public sealed class ShiftModal : SaveModal
{
    public ShiftSaved? Saved { get; private set; }

    public ShiftModal(ShiftDto? shift, IReadOnlyCollection<string> usedNames)
    {
        Size = new Size(560, 520);
        ApplyModalSize(ModalSize.Medium);
        ShiftTimes times = shift?.Times ?? ShiftTimes.Standard;
        string suggested = shift?.Name ?? NextName(usedNames);
        AppTextBox name = UiKit.Field("Shift name", suggested, suggested);
        AppTextBox start = UiKit.Field("Starts at", ShiftTimes.TimeText(times.Start), "e.g. 8:00 AM");
        AppTextBox end = UiKit.Field("Ends at", ShiftTimes.TimeText(times.End), "e.g. 5:00 PM");
        AppTextBox breakStart = UiKit.Field("Break starts at", ShiftTimes.TimeText(times.BreakStart), "e.g. 12:00 PM");
        AppTextBox breakMinutes = UiKit.Field("Break length (minutes)", $"{times.BreakMinutes}", "0 = no unpaid break");
        Label summary = UiKit.Text(string.Empty, AppTheme.Typography.CreateFont(10f, FontStyle.Bold), AppTheme.Colors.TextDark);
        summary.Height = 44;
        summary.Margin = new Padding(6, 4, 6, 0);
        Label effect = UiKit.Text(
            shift is { EmployeeCount: > 0 }
                ? $"New hours also apply to days already recorded for {shift.EmployeeCount} employee(s). Approved payrolls stay the same."
                : "Late, undertime, and overtime follow these hours.",
            AppTheme.Typography.CreateFont(9f, FontStyle.Regular), AppTheme.Colors.TextMuted);
        effect.Height = 40;
        effect.Margin = new Padding(6, 0, 6, 0);

        ShiftTimes? Read(out string problem)
        {
            problem = "Enter times such as 8:00 AM or 17:00.";
            if (!UiKit.TryParseTime(start.Text, out TimeOnly from) || !UiKit.TryParseTime(end.Text, out TimeOnly to))
            {
                return null;
            }
            if (!UiKit.TryParseNumber(breakMinutes.Text, out decimal minutes) || minutes != Math.Truncate(minutes)
                || minutes is < 0m or > ShiftTimes.LongestBreak)
            {
                problem = $"The break must be a whole number from 0 to {ShiftTimes.LongestBreak} minutes.";
                return null;
            }
            // Without a break its start does not matter.
            if (!UiKit.TryParseTime(breakStart.Text, out TimeOnly pause) && minutes > 0m)
            {
                return null;
            }
            var read = new ShiftTimes(MinuteOf(from), MinuteOf(to), MinuteOf(pause), (int)minutes);
            problem = read.Problem() ?? string.Empty;
            return problem.Length == 0 ? read : null;
        }

        void ShowSummary()
        {
            ShiftTimes? read = Read(out string problem);
            summary.ForeColor = read is null ? AppTheme.Colors.ErrorText : AppTheme.Colors.TextDark;
            summary.Text = read is { } ok
                ? $"Working hours: {ok.WorkingMinutes / 60m:0.##}{(ok.EndsNextDay ? " (ends the next day)" : string.Empty)}"
                : problem;
        }
        foreach (AppTextBox box in new[] { start, end, breakStart, breakMinutes })
        {
            box.TextChanged += (_, _) => ShowSummary();
        }
        ShowSummary();

        Build(shift is null ? "Add Shift" : "Edit Shift", "Save Shift",
            UiKit.FormGrid((name, null), (start, end), (breakStart, breakMinutes), (summary, null), (effect, null)),
            async () =>
            {
                if (Read(out string problem) is not { } read)
                {
                    UiKit.Warn(this, problem);
                    return false;
                }
                string chosen = string.IsNullOrWhiteSpace(name.Text) ? suggested : name.Text;
                var result = await AppServices.ForActiveCompanyAsync((token, company) =>
                    AppServices.Shifts.SaveAsync(token, company, new SaveShiftRequest(shift?.ShiftId, chosen, read)));
                Saved = result.Data;
                return !AppServices.HandleAuthorizationFailure(result, this);
            });
    }

    /// <summary>The first free "Shift 1", "Shift 2", and so on.</summary>
    public static string NextName(IReadOnlyCollection<string> usedNames) =>
        Enumerable.Range(1, usedNames.Count + 1)
            .Select(n => $"Shift {n}")
            .First(n => !usedNames.Contains(n, StringComparer.OrdinalIgnoreCase));

    private static int MinuteOf(TimeOnly time) => time.Hour * 60 + time.Minute;
}
