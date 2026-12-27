using System.Globalization;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// What the active company deducts from one employee: contributions and tax, loans and cash bond, and the company categories
/// that apply. Every amount comes from the payroll of the current cutoff, so it is the amount payroll uses.
/// </summary>
public sealed class EmployeeDeductionsPanel : UserControl
{
    private const string Choose = "Choose...";
    private const string NotAvailable = "Not available";

    private sealed class SettingRow
    {
        public required string Type { get; init; }
        public required FilterDropdown Mode { get; init; }
        public required AppTextBox Amount { get; init; }
        public required Label Error { get; init; }
        public required Label Employee { get; init; }
        public required Label Employer { get; init; }
        public DeductionSettingDto? Saved { get; set; }

        /// <summary>Kept while another choice is shown, so going back to a custom amount brings it back.</summary>
        public string LastAmount { get; set; } = string.Empty;

        public string? SelectedMode => DeductionModes.All.FirstOrDefault(m => DeductionModes.Label(Type, m) == Mode.SelectedItem);

        public void ShowError(string? message)
        {
            Error.Text = message ?? string.Empty;
            Error.Visible = message is not null;
            Amount.ErrorMessage = SelectedMode == DeductionModes.Custom ? Error.Text : string.Empty;
        }
    }

    private readonly long _employeeId;
    private readonly SectionCard _settingsCard;
    private readonly SectionCard _categoriesCard;
    private readonly TableLayoutPanel _grid;
    private readonly List<SettingRow> _rows = [];
    private readonly AppButton _save;
    private readonly Label _status;
    private bool _showing;
    private int _sheetRequest;

    public EmployeeDeductionsPanel(long employeeId)
    {
        _employeeId = employeeId;
        Dock = DockStyle.Top;
        BackColor = AppTheme.Colors.SurfaceWhite;

        _grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 5,
            BackColor = Color.Transparent
        };
        float[] widths = [18f, 24f, 22f, 18f, 18f];
        foreach (float width in widths)
        {
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
        }
        _grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
        string[] headers = ["Deduction", "How it is deducted", "Monthly amount (₱)", "This cutoff", "Employer pays"];
        for (int i = 0; i < headers.Length; i++)
        {
            _grid.Controls.Add(
                UiKit.Text(headers[i], AppTheme.Typography.Label(), AppTheme.Colors.TextSecondary, i < 3 ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleRight), i, 0);
        }
        foreach (string type in DeductionTypes.All)
        {
            AddRow(type);
        }

        _status = UiKit.Text(ScreenLoader.LoadingText, AppTheme.Typography.Body(), AppTheme.Colors.TextMuted);
        _save = UiKit.Button("Save Deductions", AppButtonVariant.CompactAction, SaveAsync);
        _save.Margin = new Padding(0, 6, 0, 0);
        _save.Anchor = AnchorStyles.Right;
        _save.TabIndex = 100;
        _grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
        _grid.Controls.Add(_status, 0, 9);
        _grid.SetColumnSpan(_status, 3);
        _grid.Controls.Add(_save, 3, 9);
        _grid.SetColumnSpan(_save, 2);

        _settingsCard = new SectionCard
        {
            Dock = DockStyle.Top,
            Title = "Contributions and tax",
            Subtitle = ScreenLoader.LoadingText
        };
        _settingsCard.BodyHost.Controls.Add(_grid);

        var loans = new LoanListControl(employeeId);
        loans.Changed += (_, _) => LoadAmounts();
        var loansCard = new SectionCard
        {
            Dock = DockStyle.Top,
            Height = 290,
            Title = "Loans and cash bond",
            Subtitle = "Deducted only by this company until fully collected."
        };
        loansCard.SetHeaderAction(UiKit.Button("+ Add", AppButtonVariant.SecondaryOutline, loans.AddAsync));
        loansCard.BodyHost.Controls.Add(loans);

        _categoriesCard = new SectionCard
        {
            Dock = DockStyle.Top,
            Title = "Company allowances and deductions",
            Subtitle = "View only. Change them in Payroll Configuration."
        };
        ShowCategories(null, ScreenLoader.LoadingText);

        // Docked from the top, so the last one added is shown first.
        Controls.AddRange([_categoriesCard, Gap(), loansCard, Gap(), _settingsCard]);
        loansCard.TabIndex = 1;
        _categoriesCard.TabIndex = 2;
        _settingsCard.TabIndex = 0;
        _grid.SizeChanged += (_, _) => FitHeight();
        FitHeight();

        SetEnabled(false);
        LoadSettings();
        LoadAmounts();
    }

    private static Panel Gap() => new() { Dock = DockStyle.Top, Height = 14, BackColor = AppTheme.Colors.SurfaceWhite };

    /// <summary>The cards grow when a message is shown under a field.</summary>
    private void FitHeight()
    {
        _settingsCard.Height = _grid.Height + 100;
        Height = Controls.Cast<Control>().Sum(c => c.Height);
    }

    private void AddRow(string type)
    {
        int at = 1 + _rows.Count * 2;
        string name = DeductionTypes.Label(type);
        FilterDropdown mode = UiKit.Dropdown(DeductionModes.All.Select(m => DeductionModes.Label(type, m)));
        mode.Height = 36;
        mode.Margin = new Padding(0, 4, 14, 0);
        mode.SetAccessibleName($"{name}: how it is deducted");
        mode.TabIndex = at * 2;

        var amount = new AppTextBox
        {
            ShowLabel = false,
            BoxHeight = 36,
            Dock = DockStyle.Top,
            Height = 36,
            Margin = new Padding(0, 4, 14, 0),
            CornerRadius = AppTheme.Radii.InputLarge,
            DefaultBorderColor = AppTheme.Colors.BorderInput,
            InputMode = Services.Validation.AppInputMode.Money,
            ValidateOnBlur = false,
            TabIndex = at * 2 + 1
        };
        amount.SetAccessibleName($"{name}: monthly amount in pesos");

        Label error = UiKit.Text(string.Empty, AppTheme.Typography.Validation(), AppTheme.Colors.ErrorText);
        error.AutoSize = true;
        error.Visible = false;
        error.Padding = new Padding(0, 2, 0, 4);

        var row = new SettingRow
        {
            Type = type,
            Mode = mode,
            Amount = amount,
            Error = error,
            Employee = UiKit.Text(string.Empty, AppTheme.Typography.BodyMedium(), AppTheme.Colors.TextDark, ContentAlignment.MiddleRight),
            Employer = UiKit.Text(string.Empty, AppTheme.Typography.Body(), AppTheme.Colors.TextSecondary, ContentAlignment.MiddleRight)
        };
        mode.SelectedItemChanged += (_, _) =>
        {
            ShowAmountBox(row);
            row.ShowError(null);
            _status.Text = "Not saved yet.";
        };
        amount.TextChanged += (_, _) =>
        {
            if (_showing)
            {
                return;
            }
            row.LastAmount = amount.Text;
            row.ShowError(null);
            _status.Text = "Not saved yet.";
        };
        _rows.Add(row);

        _grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
        _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _grid.Controls.Add(UiKit.Text(name, AppTheme.Typography.BodyMedium(), AppTheme.Colors.TextDark), 0, at);
        _grid.Controls.Add(mode, 1, at);
        _grid.Controls.Add(amount, 2, at);
        _grid.Controls.Add(row.Employee, 3, at);
        _grid.Controls.Add(row.Employer, 4, at);
        _grid.Controls.Add(error, 1, at + 1);
        _grid.SetColumnSpan(error, 4);
    }

    private void ShowAmountBox(SettingRow row)
    {
        bool custom = row.SelectedMode == DeductionModes.Custom;
        _showing = true;
        row.Amount.Text = custom ? row.LastAmount : string.Empty;
        row.Amount.PlaceholderText = custom ? "0.00" : string.Empty;
        row.Amount.Enabled = custom && _save.Enabled;
        row.Amount.BoxFillColor = custom ? AppTheme.Colors.SurfaceWhite : AppTheme.Colors.SurfaceMuted;
        _showing = false;
    }

    private void SetEnabled(bool enabled)
    {
        _save.Enabled = enabled;
        foreach (SettingRow row in _rows)
        {
            row.Mode.Enabled = enabled;
            ShowAmountBox(row);
        }
    }

    private void LoadSettings() => ScreenLoader.Run(
        this,
        () => AppServices.LoadForActiveCompanyAsync((token, company) => AppServices.DeductionSettings.GetAsync(token, company, _employeeId)),
        result =>
        {
            if (result.Data is { } settings)
            {
                Show(settings);
                SetEnabled(true);
                _status.Text = settings.Any(s => s.Mode is null)
                    ? "Choose a setting for each one. Payroll cannot be approved without them."
                    : "A change applies to every payroll that is not approved yet.";
                return;
            }
            SetEnabled(false);
            _status.Text = result.Message;
        });

    private void Show(IReadOnlyList<DeductionSettingDto> settings)
    {
        foreach (SettingRow row in _rows)
        {
            DeductionSettingDto saved = settings.First(s => s.Type == row.Type);
            row.Saved = saved;
            row.LastAmount = saved.CustomAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
            IEnumerable<string> labels = DeductionModes.All.Select(m => DeductionModes.Label(row.Type, m));
            row.Mode.SetItems(
                saved.Mode is null ? labels.Prepend(Choose) : labels,
                saved.Mode is null ? Choose : DeductionModes.Label(row.Type, saved.Mode));
            ShowAmountBox(row);
            row.ShowError(null);
        }
    }

    private void LoadAmounts()
    {
        int request = ++_sheetRequest;
        ScreenLoader.Run(
            this,
            () => AppServices.LoadForActiveCompanyAsync((token, company) => AppServices.PayrollRuns.GetAsync(token, company)),
            result =>
            {
                if (request == _sheetRequest)
                {
                    ShowAmounts(result);
                }
            });
    }

    private void ShowAmounts(ServiceResult<PayrollSheet> result)
    {
        PayrollSheet? sheet = result.Data;
        PayrollResult? pay = sheet?.Rows.FirstOrDefault(r => r.Employee.DatabaseId == _employeeId)?.Pay;
        _settingsCard.Subtitle = (sheet, pay) switch
        {
            (null, _) => $"Amounts are not available. {result.Message}",
            (_, null) => $"Not in the payroll of {sheet.Period.Label}.",
            ({ State: PayrollState.Open }, _) => $"{sheet.Period.Label}  ·  Estimate until approved",
            _ => $"Approved for {sheet.Period.Label}"
        };

        decimal Sum(string code) => pay!.Lines.Where(l => l.Code == code).Sum(l => l.Amount);
        foreach (SettingRow row in _rows)
        {
            (string employee, string? employer) = row.Type switch
            {
                DeductionTypes.Sss => (PayrollItemCodes.SssEmployee, PayrollItemCodes.SssEmployer),
                DeductionTypes.PhilHealth => (PayrollItemCodes.PhilHealthEmployee, PayrollItemCodes.PhilHealthEmployer),
                DeductionTypes.PagIbig => (PayrollItemCodes.PagIbigEmployee, PayrollItemCodes.PagIbigEmployer),
                _ => (PayrollItemCodes.Tax, (string?)null)
            };
            row.Employee.Text = pay is null ? NotAvailable
                : row.Type == DeductionTypes.Tax && pay.IsTaxPending ? "Pending"
                : UiKit.Peso(Sum(employee));
            row.Employer.Text = employer is null ? "None" : pay is null ? NotAvailable : UiKit.Peso(Sum(employer));
        }
        ShowCategories(pay, NotAvailable);
    }

    private void ShowCategories(PayrollResult? pay, string otherwise)
    {
        List<PayLine> items = pay?.Lines
            .Where(l => l.Kind != PayLineKind.Employer && PayrollItemCodes.IsCompanyItem(l.Code))
            .ToList() ?? [];
        (string, string, bool)[] lines = items.Count > 0
            ? items.Select(l => (l.Label, l.Kind == PayLineKind.Earning ? $"+ {UiKit.Peso(l.Amount)}" : UiKit.Peso(-l.Amount), false)).ToArray()
            : [(pay is null ? otherwise : "None apply to this cutoff.", string.Empty, false)];
        foreach (Control old in _categoriesCard.BodyHost.Controls.Cast<Control>().ToArray())
        {
            old.Dispose();
        }
        _categoriesCard.BodyHost.Controls.Add(UiKit.Lines(lines, 28f));
        _categoriesCard.Height = 100 + lines.Length * 28;
        FitHeight();
    }

    private async Task SaveAsync()
    {
        var input = new List<DeductionSettingInput>();
        bool valid = true;
        foreach (SettingRow row in _rows)
        {
            string? mode = row.SelectedMode;
            decimal? amount = mode == DeductionModes.Custom && UiKit.TryParseNumber(row.Amount.Text, out decimal typed) ? typed : null;
            string? error = EmployeeDeductionSettingsService.Check(row.Type, mode, amount);
            row.ShowError(error);
            valid &= error is null;
            input.Add(new DeductionSettingInput(row.Type, mode, amount, row.Saved?.UpdatedAt));
        }
        if (!valid)
        {
            _status.Text = "Nothing was saved. Fix the marked rows first.";
            return;
        }

        SetEnabled(false);
        _status.Text = "Saving...";
        var result = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.DeductionSettings.SaveAsync(token, company, _employeeId, input));
        if (IsDisposed)
        {
            return;
        }
        SetEnabled(true);
        if (result.Data is { } saved)
        {
            Show(saved);
            _status.Text = "Saved. It applies to every payroll that is not approved yet.";
            LoadAmounts();
            return;
        }

        _status.Text = "Nothing was saved.";
        if (result.ErrorCode == ServiceErrorCode.Conflict)
        {
            if (ConfirmModal.Show(FindForm(), "Not Saved", result.Message, "Reload"))
            {
                LoadSettings();
                LoadAmounts();
            }
        }
        else if (_rows.FirstOrDefault(r => result.Message.StartsWith(DeductionTypes.Label(r.Type) + ": ", StringComparison.Ordinal)) is { } refused)
        {
            refused.ShowError(result.Message[(DeductionTypes.Label(refused.Type).Length + 2)..]);
        }
        else
        {
            AppServices.HandleAuthorizationFailure(result, FindForm());
        }
    }
}
