using System.Globalization;
using System.Text.Json;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Payroll Configuration for the supervisor's active company. Every change is dated: a cutoff uses the values
/// in effect on its first day, so approved payrolls never change.
/// </summary>
public class PayrollConfigControl : UserControl
{
    private const int HistoryPageSize = 10;

    private sealed class HolidayRow
    {
        public required HolidayDto Source { get; init; }
        public required string Date { get; init; }
        public required string Day { get; init; }
        public required string Name { get; init; }
        public required string Type { get; init; }
        public required AntdUI.CellLink Edit { get; init; }
        public required AntdUI.CellLink Remove { get; init; }
    }

    private sealed class ItemRow
    {
        public required PayrollItemDto Source { get; init; }
        public required string Name { get; init; }
        public required string Kind { get; init; }
        public required string Amount { get; init; }
        public required string When { get; init; }
        public required string Who { get; init; }
        public required string From { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Edit { get; init; }
        public required AntdUI.CellLink Stop { get; init; }
    }

    private sealed class HistoryRow
    {
        public required ConfigurationHistoryDto Source { get; init; }
        public required string When { get; init; }
        public required string Who { get; init; }
        public required string Area { get; init; }
        public required string Change { get; init; }
    }

    private static readonly (string Type, string Label, string Code)[] ContributionTypes =
    [
        ("SSS", "SSS", PayrollItemCodes.SssEmployee),
        ("PHILHEALTH", "PhilHealth", PayrollItemCodes.PhilHealthEmployee),
        ("PAGIBIG", "Pag-IBIG", PayrollItemCodes.PagIbigEmployee)
    ];

    private readonly Dictionary<string, (AppButton Button, Func<Task<Control>> Build)> _tabs = [];
    private readonly FlowLayoutPanel _tabBar;
    private readonly Panel _host;
    private string _contributionType = "SSS";
    private int _holidayYear = DateTime.Today.Year;

    // Every database trip is slow over the internet, so tabs share what was loaded for a short time.
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, (long LoadedAt, Task Load)> _cache = [];
    private readonly SemaphoreSlim _oneLoadAtATime = new(1, 1);
    private int _selection;
    private int _pending;

    public PayrollConfigControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, 16);

        _tabBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 0, 0, 6)
        };
        void AddTab(string label, Func<Task<Control>> build)
        {
            AppButton button = UiKit.Button(label, AppButtonVariant.SecondaryOutline, () => SelectTab(label), 34);
            button.Margin = new Padding(0, 0, 8, 6);
            _tabs[label] = (button, build);
            _tabBar.Controls.Add(button);
        }

        AddTab("Salary", () => BuildSettingsAsync("Salary", SettingSection.Salary, "Salary Rules",
            "How monthly pay becomes a daily and hourly rate."));
        AddTab("Schedule", () => BuildSettingsAsync("Schedule", SettingSection.Schedule, "Cutoffs and Paydays",
            "Two cutoffs a month. Changes start on the 1st of a month."));
        AddTab("Attendance", () => BuildSettingsAsync("Attendance", SettingSection.Attendance, "Shift, Overtime, Late, and Undertime",
            "Shift hours are applied when attendance is imported or adjusted."));
        AddTab("Premium Pay", () => BuildSettingsAsync("Premium Pay", SettingSection.Premium, "Holiday, Rest Day, and Night Pay",
            "Holidays pay the normal rate until you raise them here."));
        AddTab("Holidays", BuildHolidaysAsync);
        AddTab("Allowances & Deductions", BuildItemsAsync);
        AddTab("Contributions", BuildContributionsAsync);
        AddTab("Tax", BuildTaxAsync);
        AddTab("History", BuildHistoryAsync);

        _host = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        Controls.Add(_host);
        Controls.Add(_tabBar);
        if (FilterDropdown.CreateSupervisorCompanyFilter(this) is { } company)
        {
            Panel bar = UiKit.ActionBar(null, company);
            bar.Height = 44;
            Controls.Add(bar);
        }
        SelectTab("Salary");
        PreloadOtherTabs();
    }

    public IReadOnlyCollection<string> TabNames => _tabs.Keys;

    /// <summary>True while a tab or its data is still loading.</summary>
    public bool IsBusy => _pending > 0;

    public async void SelectTab(string label)
    {
        // Changing a button's style also changes its size, and each size change would lay out the whole page again.
        _tabBar.SuspendLayout();
        foreach (var (key, tab) in _tabs)
        {
            AppButtonVariant variant = key == label ? AppButtonVariant.CompactAction : AppButtonVariant.SecondaryOutline;
            if (tab.Button.Variant != variant)
            {
                tab.Button.Variant = variant;
                tab.Button.Height = 34;
            }
        }
        _tabBar.ResumeLayout();

        int selection = ++_selection;
        _pending++;
        try
        {
            Task<Control> build = _tabs[label].Build();
            if (!build.IsCompleted)
            {
                ShowPage(UiKit.Text("Loading...", AppTheme.Typography.Body(), AppTheme.Colors.TextMuted, ContentAlignment.MiddleCenter));
            }
            Control page = await build;
            if (IsDisposed || selection != _selection)
            {
                // The user already moved on to another tab or page.
                page.Dispose();
                return;
            }
            ShowPage(page);
        }
        finally
        {
            _pending--;
        }
    }

    private void ShowPage(Control page)
    {
        Control[] old = _host.Controls.Cast<Control>().ToArray();
        page.Dock = DockStyle.Fill;
        _host.SuspendLayout();
        _host.Controls.Clear();
        _host.Controls.Add(page);
        _host.ResumeLayout();
        foreach (Control control in old)
        {
            control.Dispose();
        }
    }

    /// <summary>Loads without freezing the window, and reuses a recent successful result.</summary>
    private Task<ServiceResult<T>> LoadAsync<T>(string what, Func<string?, long, Task<ServiceResult<T>>> call)
    {
        string key = $"{AppSession.ActiveCompanyId}:{what}";
        if (_cache.TryGetValue(key, out var saved)
            && Environment.TickCount64 - saved.LoadedAt < CacheTime.TotalMilliseconds
            && saved.Load is Task<ServiceResult<T>> recent
            && (!recent.IsCompleted || (recent.IsCompletedSuccessfully && recent.Result.IsSuccess)))
        {
            return recent;
        }

        Task<ServiceResult<T>> load = Task.Run(async () =>
        {
            await _oneLoadAtATime.WaitAsync();
            try
            {
                return await AppServices.ForActiveCompanyAsync(call);
            }
            finally
            {
                _oneLoadAtATime.Release();
            }
        });
        _cache[key] = (Environment.TickCount64, load);
        return load;
    }

    private Task<ServiceResult<CompanySettingsDto>> LoadSettingsAsync() =>
        LoadAsync("settings", (token, company) => AppServices.Configuration.GetSettingsAsync(token, company));

    private Task<ServiceResult<CompanyItemsDto>> LoadItemsAsync() =>
        LoadAsync("items", (token, company) => AppServices.Configuration.ListItemsAsync(token, company));

    private Task<ServiceResult<GovernmentRatesDto>> LoadRatesAsync() =>
        LoadAsync("rates", (token, company) => AppServices.Configuration.GetGovernmentRatesAsync(token, company));

    private Task<ServiceResult<IReadOnlyList<HolidayDto>>> LoadHolidaysAsync()
    {
        int year = _holidayYear;
        return LoadAsync($"holidays {year}", (token, company) => AppServices.Configuration.ListHolidaysAsync(token, company, year));
    }

    private Task<ServiceResult<IReadOnlyList<ConfigurationHistoryDto>>> LoadHistoryAsync() =>
        LoadAsync("history", (token, company) => AppServices.Configuration.GetHistoryAsync(token, company));

    /// <summary>Gets the other tabs ready one at a time, so opening them is instant.</summary>
    private async void PreloadOtherTabs()
    {
        _pending++;
        try
        {
            foreach (Func<Task> load in new Func<Task>[] { LoadSettingsAsync, LoadItemsAsync, LoadRatesAsync, LoadHolidaysAsync, LoadHistoryAsync })
            {
                if (IsDisposed)
                {
                    return;
                }
                await load();
            }
        }
        catch (Exception ex)
        {
            // Opening the tab loads again and shows the problem there.
            System.Diagnostics.Trace.TraceWarning($"Configuration preload failed: {ex.Message}");
        }
        finally
        {
            _pending--;
        }
    }

    /// <summary>Opens a tab with fresh data after something was changed.</summary>
    private void Reload(string tab)
    {
        _cache.Clear();
        SelectTab(tab);
    }

    private static Control Failed(string message) => new EmptyState
    {
        Title = "Configuration is not available",
        Description = message,
        ActionText = string.Empty
    };

    /// <summary>Shows a failure, or refreshes the tab after a successful change.</summary>
    private bool Finish<T>(ServiceResult<T> result, string tab, string? message = null)
    {
        _cache.Clear();
        if (AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            return false;
        }
        Reload(tab);
        if (message is not null)
        {
            UiKit.Info(this, message, "Configuration Saved");
        }
        return true;
    }

    private static FlowLayoutPanel SaveBar(DateTimePicker effective, params Control[] actions)
    {
        Label label = UiKit.Text("Effective from", AppTheme.Typography.Label(), AppTheme.Colors.TextSecondary);
        label.Dock = DockStyle.None;
        label.Size = new Size(112, 32);
        effective.Dock = DockStyle.None;
        effective.Margin = new Padding(0, 4, 12, 0);
        FlowLayoutPanel bar = UiKit.Row([label, effective, .. actions]);
        bar.Dock = DockStyle.Bottom;
        bar.Padding = new Padding(0, 10, 0, 0);
        return bar;
    }

    private static DateOnly NextMonth()
    {
        DateTime today = DateTime.Today;
        return new DateOnly(today.Year, today.Month, 1).AddMonths(1);
    }

    // Salary, Schedule, Attendance, Premium Pay
    private async Task<Control> BuildSettingsAsync(string tab, SettingSection section, string title, string subtitle)
    {
        var loaded = await LoadSettingsAsync();
        if (loaded.Data is not { } data)
        {
            return Failed(loaded.Message);
        }

        var card = new SectionCard { Title = title, Subtitle = subtitle };
        List<SettingDto> settings = data.Settings.Where(s => s.Definition.Section == section).ToList();
        var inputs = new Dictionary<string, Control>();
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = Color.Transparent
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        for (int i = 0; i < settings.Count; i++)
        {
            if (i % 2 == 0)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 116f));
            }
            grid.Controls.Add(SettingCell(settings[i], inputs), i % 2, i / 2);
        }

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = AppTheme.Colors.SurfaceWhite };
        scroll.Controls.Add(grid);

        DateTimePicker effective = UiKit.DatePicker(section == SettingSection.Schedule ? NextMonth() : data.EarliestEffectiveDate);
        AppButton save = UiKit.Button("Save Changes", AppButtonVariant.CompactAction, async () =>
        {
            var values = new Dictionary<string, decimal>();
            foreach (SettingDto setting in settings)
            {
                if (!TryRead(setting.Definition, inputs[setting.Definition.Key], out decimal value))
                {
                    UiKit.Warn(this, setting.Definition.Kind == SettingKind.TimeOfDay
                        ? $"{setting.Definition.Label}: enter a time such as 8:00 AM or 17:00."
                        : $"{setting.Definition.Label}: enter a number.");
                    return;
                }
                values[setting.Definition.Key] = value;
            }

            DateOnly from = UiKit.ValueOf(effective);
            if (!ConfirmModal.Show(FindForm(), "Save Configuration",
                $"Apply these rules to {AppSession.ActiveCompanyName} from {UiKit.Date(from)}? Payrolls already approved keep their amounts.",
                confirmText: "Save Changes"))
            {
                return;
            }
            var result = await AppServices.ForActiveCompanyAsync(
                (token, company) => AppServices.Configuration.SaveSettingsAsync(token, company, section, values, from));
            Finish(result, tab, result.Data ? $"The new rules apply from {UiKit.Date(from)}." : "Nothing was changed.");
        });

        card.BodyHost.Controls.Add(scroll);
        card.BodyHost.Controls.Add(SaveBar(effective, save));
        return card;
    }

    private static Panel SettingCell(SettingDto setting, Dictionary<string, Control> inputs)
    {
        SettingDefinition def = setting.Definition;
        var cell = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 18, 4), BackColor = Color.Transparent };
        string help = setting.UpcomingFrom is { } from
            ? $"Changes to {Format(def, setting.UpcomingValue!.Value)} on {UiKit.Date(from)}. {def.Help}"
            : def.Help;
        Label note = UiKit.Text(help, AppTheme.Typography.CreateFont(9f, FontStyle.Regular),
            setting.UpcomingFrom is null ? AppTheme.Colors.TextMuted : AppTheme.Colors.PrimaryDeep, ContentAlignment.TopLeft);

        Control input;
        Control box;
        if (def.Kind == SettingKind.YesNo)
        {
            input = UiKit.Dropdown(["Yes", "No"], setting.Value == 1m ? "Yes" : "No");
            box = UiKit.Labeled(def.Label, input);
            box.Dock = DockStyle.Top;
            box.Height = 66;
        }
        else
        {
            input = box = new AppTextBox
            {
                LabelText = def.Label,
                Text = Format(def, setting.Value),
                Dock = DockStyle.Top,
                Height = 62,
                BoxHeight = 38
            };
        }
        inputs[def.Key] = input;
        cell.Controls.Add(note);
        cell.Controls.Add(box);
        return cell;
    }

    private static string Format(SettingDefinition def, decimal value) => def.Kind switch
    {
        SettingKind.YesNo => value == 1m ? "Yes" : "No",
        SettingKind.TimeOfDay => TimeOnly.MinValue.AddMinutes((double)value).ToString("h:mm tt", CultureInfo.InvariantCulture),
        _ => value.ToString("0.####", CultureInfo.InvariantCulture)
    };

    private static bool TryRead(SettingDefinition def, Control input, out decimal value)
    {
        if (input is FilterDropdown yesNo)
        {
            value = yesNo.SelectedItem == "Yes" ? 1m : 0m;
            return true;
        }
        if (def.Kind == SettingKind.TimeOfDay)
        {
            bool ok = UiKit.TryParseTime(input.Text, out TimeOnly time);
            value = time.Hour * 60 + time.Minute;
            return ok;
        }
        return UiKit.TryParseNumber(input.Text, out value);
    }

    // Holidays
    private async Task<Control> BuildHolidaysAsync()
    {
        var loaded = await LoadHolidaysAsync();
        if (loaded.Data is not { } holidays)
        {
            return Failed(loaded.Message);
        }

        var card = new SectionCard
        {
            Title = "Holidays",
            Subtitle = "Holiday pay rates are set in Premium Pay. The default is normal pay."
        };
        FilterDropdown year = UiKit.Dropdown(
            Enumerable.Range(DateTime.Today.Year - 1, 3).Select(y => y.ToString(CultureInfo.InvariantCulture)),
            _holidayYear.ToString(CultureInfo.InvariantCulture));
        year.Dock = DockStyle.None;
        year.Size = new Size(120, 36);
        year.SelectedItemChanged += (_, value) =>
        {
            _holidayYear = int.Parse(value, CultureInfo.InvariantCulture);
            BeginInvoke(() => SelectTab("Holidays"));
        };

        void Edit(HolidayDto? holiday)
        {
            var date = _holidayYear == DateTime.Today.Year ? DateOnly.FromDateTime(DateTime.Today) : new DateOnly(_holidayYear, 1, 1);
            using var modal = new HolidayModal(holiday, date);
            if (modal.ShowDialog(FindForm()) == DialogResult.OK)
            {
                Reload("Holidays");
            }
        }
        card.SetHeaderAction(UiKit.Row(year, UiKit.Button("+ Add Holiday", AppButtonVariant.CompactAction, () => Edit(null))));

        if (holidays.Count == 0)
        {
            var empty = new EmptyState
            {
                Title = $"No holidays in {_holidayYear}",
                Description = "Add the holidays announced for this company's calendar.",
                ActionText = "Add Holiday"
            };
            empty.ActionClicked += (_, _) => Edit(null);
            card.BodyHost.Controls.Add(empty);
            return card;
        }

        AntdUI.Table table = MctTableHelper.CreateTable(rowHeight: 38, headerHeight: 36);
        table.Columns =
        [
            new AntdUI.Column("Date", "DATE", AntdUI.ColumnAlign.Left) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Day", "DAY", AntdUI.ColumnAlign.Left) { Width = "14%", Ellipsis = true },
            new AntdUI.Column("Name", "HOLIDAY", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Type", "TYPE", AntdUI.ColumnAlign.Left) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Edit", "", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Remove", "", AntdUI.ColumnAlign.Center) { Width = "10%" }
        ];
        table.DataSource = holidays.Select(h => new HolidayRow
        {
            Source = h,
            Date = UiKit.Date(h.Date),
            Day = h.Date.DayOfWeek.ToString(),
            Name = h.Name,
            Type = h.Type == HolidayType.Regular ? "Regular" : "Special",
            Edit = new AntdUI.CellLink("edit", "Edit"),
            Remove = new AntdUI.CellLink("remove", "Remove")
        }).ToList();
        table.CellButtonClick += async (_, e) =>
        {
            if (e.Record is not HolidayRow row)
            {
                return;
            }
            if (e.Btn.Id == "edit")
            {
                Edit(row.Source);
            }
            else if (ConfirmModal.Show(FindForm(), "Remove Holiday", $"Remove {row.Name} on {row.Date}?", "Remove", isDestructive: true))
            {
                Finish(await AppServices.ForActiveCompanyAsync((token, company) =>
                    AppServices.Configuration.DeleteHolidayAsync(token, company, row.Source.HolidayId)), "Holidays");
            }
        };
        card.BodyHost.Controls.Add(table);
        return card;
    }

    // Allowances & Deductions
    private async Task<Control> BuildItemsAsync()
    {
        var loaded = await LoadItemsAsync();
        if (loaded.Data is not { } data)
        {
            return Failed(loaded.Message);
        }

        var card = new SectionCard
        {
            Title = "Allowances & Deductions",
            Subtitle = $"Categories added here are visible only in {AppSession.ActiveCompanyName}."
        };

        async Task EditAsync(PayrollItemDto? item)
        {
            var people = await AppServices.ForActiveCompanyAsync((token, company) =>
                AppServices.Employees.ListAsync(token, companyIdFilter: company, isActiveCompanyContext: true));
            if (AppServices.HandleAuthorizationFailure(people, FindForm()))
            {
                return;
            }
            // Someone already selected stays listed even if inactive, so saving does not silently drop them.
            List<EmployeeDto> choices = people.Data!
                .Where(e => e.Status == "ACTIVE" || item?.EmployeeIds.Contains(e.EmployeeId) == true)
                .ToList();
            using var modal = new PayItemModal(item, data.EarliestEffectiveDate, choices);
            if (modal.ShowDialog(FindForm()) == DialogResult.OK)
            {
                Reload("Allowances & Deductions");
            }
        }
        card.SetHeaderAction(UiKit.Button("+ Add Category", AppButtonVariant.CompactAction, () => EditAsync(null)));

        if (data.Items.Count == 0)
        {
            var empty = new EmptyState
            {
                Title = "No allowances or deductions yet",
                Description = "Add categories such as rice allowance, transportation, or uniform.",
                ActionText = "Add Category"
            };
            empty.ActionClicked += async (_, _) => await EditAsync(null);
            card.BodyHost.Controls.Add(empty);
            return card;
        }

        AntdUI.Table table = MctTableHelper.CreateTable(rowHeight: 38, headerHeight: 36);
        table.Columns =
        [
            new AntdUI.Column("Name", "NAME", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Kind", "TYPE", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Amount", "AMOUNT", AntdUI.ColumnAlign.Left) { Width = "13%", Ellipsis = true },
            new AntdUI.Column("When", "WHEN", AntdUI.ColumnAlign.Left) { Width = "14%", Ellipsis = true },
            new AntdUI.Column("Who", "WHO", AntdUI.ColumnAlign.Left) { Width = "13%", Ellipsis = true },
            new AntdUI.Column("From", "STARTS", AntdUI.ColumnAlign.Left) { Width = "12%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "13%" },
            new AntdUI.Column("Edit", "", AntdUI.ColumnAlign.Center) { Width = "7%" },
            new AntdUI.Column("Stop", "", AntdUI.ColumnAlign.Center) { Width = "7%" }
        ];
        table.DataSource = data.Items.Select(i => new ItemRow
        {
            Source = i,
            Name = i.Name,
            Kind = i.IsEarning ? "Allowance" : "Deduction",
            Amount = i.CalcMethod == "PERCENT_BASIC" ? $"{i.Amount * 100m:0.##}% of basic" : UiKit.Peso(i.Amount),
            When = PayItemModal.LabelOf(PayItemModal.Frequencies, i.Frequency),
            Who = i.Eligibility == "SELECTED" ? $"{i.EmployeeIds.Count} selected" : PayItemModal.LabelOf(PayItemModal.Eligibilities, i.Eligibility),
            From = UiKit.Date(i.EffectiveFrom),
            Status = MctTableHelper.CreateStatusTag(i.Status),
            Edit = new AntdUI.CellLink("edit", "Edit"),
            Stop = new AntdUI.CellLink("stop", i.Status == "Ended" ? string.Empty : "Stop")
        }).ToList();
        table.CellButtonClick += async (_, e) =>
        {
            if (e.Record is not ItemRow row)
            {
                return;
            }
            if (e.Btn.Id == "edit")
            {
                await EditAsync(row.Source);
            }
            else if (row.Source.Status != "Ended" && ConfirmModal.Show(FindForm(), "Stop Category",
                $"Stop {row.Name} after the current cutoff? Past payrolls keep it.", "Stop", isDestructive: true))
            {
                Finish(await AppServices.ForActiveCompanyAsync((token, company) =>
                    AppServices.Configuration.StopItemAsync(token, company, row.Source.ItemTypeId)), "Allowances & Deductions");
            }
        };
        card.BodyHost.Controls.Add(table);
        return card;
    }

    // Contributions
    private async Task<Control> BuildContributionsAsync()
    {
        var loaded = await LoadRatesAsync();
        var items = await LoadItemsAsync();
        if (loaded.Data is not { } data || items.Data is not { } itemData)
        {
            return Failed(loaded.IsSuccess ? items.Message : loaded.Message);
        }

        var type = ContributionTypes.First(t => t.Type == _contributionType);
        var card = new SectionCard
        {
            Title = $"{type.Label} Contribution",
            Subtitle = $"Monthly shares by salary. Changes apply only to {AppSession.ActiveCompanyName}."
        };
        FilterDropdown typePicker = UiKit.Dropdown(ContributionTypes.Select(t => t.Label), type.Label);
        typePicker.Dock = DockStyle.None;
        typePicker.Size = new Size(150, 36);
        typePicker.SelectedItemChanged += (_, label) =>
        {
            _contributionType = ContributionTypes.First(t => t.Label == label).Type;
            BeginInvoke(() => SelectTab("Contributions"));
        };
        card.SetHeaderAction(typePicker);

        StyledDataGridView grid = RateGrid(
            ("Monthly salary from (₱)", false),
            ("Computed as", true),
            ("Employee share (% or ₱)", false),
            ("Employer share (% or ₱)", false));
        void Fill(ContributionRateVersion version)
        {
            grid.Rows.Clear();
            foreach (ContributionRateInput row in version.Rows)
            {
                decimal scale = row.RateType == "PERCENT" ? 100m : 1m;
                grid.Rows.Add(Number(row.SalaryFrom), row.RateType == "PERCENT" ? "Percent" : "Fixed amount",
                    Number(row.EmployeeShare * scale), Number(row.EmployerShare * scale));
            }
        }

        List<ContributionRateVersion> versions = data.Contributions.Where(v => v.Type == type.Type).ToList();
        FilterDropdown versionPicker = VersionPicker(versions, v => (v.EffectiveFrom, v.IsDefault), Fill);

        DateTimePicker effective = UiKit.DatePicker(NextMonth());
        AppButton save = UiKit.Button("Save Rates", AppButtonVariant.CompactAction, async () =>
        {
            if (!TryReadRows(grid, 4, out List<decimal[]> rows))
            {
                return;
            }
            var input = rows.Select(r =>
            {
                bool percent = r[1] == 1m;
                return new ContributionRateInput(r[0], percent ? "PERCENT" : "FIXED", percent ? r[2] / 100m : r[2], percent ? r[3] / 100m : r[3]);
            }).ToList();
            await SaveRatesAsync("Contributions", type.Label, effective,
                (token, company, from) => AppServices.Configuration.SaveContributionRatesAsync(token, company, type.Type, from, input));
        });

        ContributionFrequencyDto? current = itemData.ContributionFrequencies.FirstOrDefault(f => f.Code == type.Code);
        FilterDropdown frequency = UiKit.Dropdown(
            PayItemModal.Frequencies.Select(f => f.Label),
            PayItemModal.LabelOf(PayItemModal.Frequencies, current?.Frequency ?? "EVERY_PERIOD"));
        frequency.Dock = DockStyle.None;
        frequency.Size = new Size(180, 36);
        frequency.Margin = new Padding(0, 0, 8, 0);
        AppButton saveFrequency = UiKit.Button("Save Schedule", AppButtonVariant.SecondaryOutline, () => SaveRatesAsync(
            "Contributions", $"{type.Label} schedule", effective,
            (token, company, from) => AppServices.Configuration.SaveContributionFrequencyAsync(
                token, company, type.Code, PayItemModal.CodeOf(PayItemModal.Frequencies, frequency.SelectedItem), from)));

        card.BodyHost.Controls.Add(grid);
        card.BodyHost.Controls.Add(RateToolbar(versionPicker, grid, () => grid.Rows.Add("", "Percent", "", "")));
        Label deduct = UiKit.Text("Deduct", AppTheme.Typography.Label(), AppTheme.Colors.TextSecondary);
        deduct.Dock = DockStyle.None;
        deduct.Size = new Size(58, 32);
        card.BodyHost.Controls.Add(SaveBar(effective, save, deduct, frequency, saveFrequency));
        return card;
    }

    // Tax
    private async Task<Control> BuildTaxAsync()
    {
        var loaded = await LoadRatesAsync();
        if (loaded.Data is not { } data)
        {
            return Failed(loaded.Message);
        }

        var card = new SectionCard
        {
            Title = "Withholding Tax",
            Subtitle = "Semi-monthly table: base tax plus the rate on pay above each row's start."
        };
        StyledDataGridView grid = RateGrid(("Taxable pay from (₱)", false), ("Base tax (₱)", false), ("Rate on the excess (%)", false));
        FilterDropdown versionPicker = VersionPicker(data.TaxBrackets, v => (v.EffectiveFrom, v.IsDefault), version =>
        {
            grid.Rows.Clear();
            foreach (TaxBracketInput row in version.Rows)
            {
                grid.Rows.Add(Number(row.BracketFrom), Number(row.BaseTax), Number(row.Rate * 100m));
            }
        });
        DateTimePicker effective = UiKit.DatePicker(NextMonth());
        AppButton save = UiKit.Button("Save Tax Table", AppButtonVariant.CompactAction, async () =>
        {
            if (TryReadRows(grid, 3, out List<decimal[]> rows))
            {
                var input = rows.Select(r => new TaxBracketInput(r[0], r[1], r[2] / 100m)).ToList();
                await SaveRatesAsync("Tax", "Withholding tax", effective,
                    (token, company, from) => AppServices.Configuration.SaveTaxBracketsAsync(token, company, from, input));
            }
        });
        card.BodyHost.Controls.Add(grid);
        card.BodyHost.Controls.Add(RateToolbar(versionPicker, grid, () => grid.Rows.Add("", "", "")));
        card.BodyHost.Controls.Add(SaveBar(effective, save));
        return card;
    }

    private async Task SaveRatesAsync(
        string tab,
        string what,
        DateTimePicker effective,
        Func<string?, long, DateOnly, Task<ServiceResult<bool>>> save)
    {
        DateOnly from = UiKit.ValueOf(effective);
        if (ConfirmModal.Show(FindForm(), "Save " + what,
            $"Use this for {AppSession.ActiveCompanyName} from {UiKit.Date(from)}? Other companies and approved payrolls do not change.",
            confirmText: "Save"))
        {
            Finish(await AppServices.ForActiveCompanyAsync((token, company) => save(token, company, from)), tab,
                $"{what} saved. It applies from {UiKit.Date(from)}.");
        }
    }

    /// <summary>Lists every version and starts on the one in effect today: the company's own, or the starting rates.</summary>
    private static FilterDropdown VersionPicker<T>(IReadOnlyList<T> versions, Func<T, (DateOnly From, bool IsDefault)> key, Action<T> show)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        T? current = versions.Where(v => key(v).From <= today)
            .OrderBy(v => key(v).IsDefault)
            .ThenByDescending(v => key(v).From)
            .FirstOrDefault();
        string Name(T version) => $"{UiKit.Date(key(version).From)}{(key(version).IsDefault ? " (starting rates)" : string.Empty)}"
            + (Equals(version, current) ? " · in use" : string.Empty);

        FilterDropdown picker = UiKit.Dropdown(versions.Select(Name), current is null ? null : Name(current));
        picker.Dock = DockStyle.None;
        picker.Size = new Size(280, 36);
        picker.SelectedItemChanged += (_, name) => show(versions.First(v => Name(v) == name));
        if (current is not null)
        {
            show(current);
        }
        return picker;
    }

    private static FlowLayoutPanel RateToolbar(FilterDropdown versions, DataGridView grid, Action addRow)
    {
        AppButton add = UiKit.Button("+ Add Row", AppButtonVariant.SecondaryOutline, addRow);
        AppButton remove = UiKit.Button("Remove Row", AppButtonVariant.SecondaryOutline, () =>
        {
            if (grid.CurrentRow is { } row)
            {
                grid.Rows.Remove(row);
            }
        });
        versions.Margin = new Padding(0, 0, 10, 0);
        FlowLayoutPanel bar = UiKit.Row(versions, add, remove);
        bar.Dock = DockStyle.Top;
        bar.Padding = new Padding(0, 0, 0, 8);
        return bar;
    }

    private static StyledDataGridView RateGrid(params (string Header, bool IsMethod)[] columns)
    {
        var grid = new StyledDataGridView
        {
            Dock = DockStyle.Fill,
            SelectionMode = DataGridViewSelectionMode.CellSelect,
            EditMode = DataGridViewEditMode.EditOnEnter
        };
        grid.RowTemplate.Height = 36;
        foreach (var (header, isMethod) in columns)
        {
            DataGridViewColumn column = isMethod
                ? new DataGridViewComboBoxColumn { DataSource = new[] { "Percent", "Fixed amount" }, FlatStyle = FlatStyle.Flat }
                : new DataGridViewTextBoxColumn();
            column.HeaderText = header;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(column);
        }
        return grid;
    }

    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>Reads the table as numbers; the "Computed as" column becomes 1 for Percent and 0 for Fixed amount.</summary>
    private bool TryReadRows(DataGridView grid, int columns, out List<decimal[]> rows)
    {
        grid.EndEdit();
        rows = [];
        foreach (DataGridViewRow row in grid.Rows)
        {
            var values = new decimal[columns];
            for (int c = 0; c < columns; c++)
            {
                string? text = row.Cells[c].Value?.ToString();
                if (grid.Columns[c] is DataGridViewComboBoxColumn)
                {
                    values[c] = text == "Percent" ? 1m : 0m;
                }
                else if (!UiKit.TryParseNumber(text, out values[c]))
                {
                    UiKit.Warn(this, $"Row {row.Index + 1}, {grid.Columns[c].HeaderText}: enter a number.");
                    return false;
                }
            }
            rows.Add(values);
        }
        return true;
    }

    // History
    private async Task<Control> BuildHistoryAsync()
    {
        var loaded = await LoadHistoryAsync();
        if (loaded.Data is not { } history)
        {
            return Failed(loaded.Message);
        }

        var card = new SectionCard { Title = "Change History", Subtitle = "Who changed what. Double-click a row to read all of it." };
        if (history.Count == 0)
        {
            card.BodyHost.Controls.Add(new EmptyState
            {
                Title = "No changes yet",
                Description = "Every configuration change will be listed here.",
                ActionText = string.Empty
            });
            return card;
        }

        AntdUI.Table table = MctTableHelper.CreateTable(rowHeight: 38, headerHeight: 36);
        table.Columns =
        [
            new AntdUI.Column("When", "WHEN", AntdUI.ColumnAlign.Left) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Who", "WHO", AntdUI.ColumnAlign.Left) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Area", "AREA", AntdUI.ColumnAlign.Left) { Width = "17%", Ellipsis = true },
            new AntdUI.Column("Change", "CHANGE", AntdUI.ColumnAlign.Left) { Width = "48%", Ellipsis = true }
        ];
        table.CellDoubleClick += (_, e) =>
        {
            if (e.Record is HistoryRow row)
            {
                UiKit.Info(this, string.Join(Environment.NewLine, Changes(row.Source)), $"{row.Area} · {row.When} · {row.Who}");
            }
        };

        int pages = (int)Math.Ceiling(history.Count / (double)HistoryPageSize);
        var pagination = new PaginationBar { Dock = DockStyle.Bottom, Padding = new Padding(0, 6, 0, 0) };
        void Bind(int page)
        {
            List<ConfigurationHistoryDto> rows = history.Skip((page - 1) * HistoryPageSize).Take(HistoryPageSize).ToList();
            table.DataSource = rows.Select(h => new HistoryRow
            {
                Source = h,
                When = h.ChangedAt.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture),
                Who = h.ChangedBy,
                Area = AreaName(h.Area),
                Change = string.Join("; ", Changes(h))
            }).ToList();
            pagination.SetPageInfo(rows.Count, history.Count, page, pages, "changes");
        }
        pagination.PageChanged += (_, page) => Bind(page);
        Bind(1);
        card.BodyHost.Controls.Add(table);
        card.BodyHost.Controls.Add(pagination);
        return card;
    }

    private static string AreaName(string table) => table switch
    {
        "payroll_settings" => "Pay rules",
        "payroll_item_rules" => "Allowances & deductions",
        "contribution_rates" => "Contributions",
        "tax_brackets" => "Tax",
        "holidays" => "Holidays",
        _ => table
    };

    private static List<string> Changes(ConfigurationHistoryDto entry)
    {
        Dictionary<string, string> before = Values(entry.OldValues);
        Dictionary<string, string> after = Values(entry.NewValues);
        List<string> changes = [];
        foreach (string key in before.Keys.Union(after.Keys))
        {
            bool had = before.TryGetValue(key, out string? old);
            bool has = after.TryGetValue(key, out string? now);
            if (had && has && old == now && key is not ("name" or "type"))
            {
                continue;
            }
            string label = PayrollSettingCatalog.All.FirstOrDefault(d => d.Key == key)?.Label
                ?? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key.Replace('_', ' '));
            changes.Add((had, has) switch
            {
                (true, true) when old != now => $"{label}: {old} → {now}",
                (true, false) => $"{label}: {old} (removed)",
                _ => $"{label}: {now}"
            });
        }
        return changes;
    }

    private static Dictionary<string, string> Values(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        using var document = JsonDocument.Parse(json);
        return document.RootElement.ValueKind != JsonValueKind.Object
            ? []
            : document.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => Readable(p.Name, p.Value));
    }

    private static string Readable(string key, JsonElement value)
    {
        SettingDefinition? def = PayrollSettingCatalog.All.FirstOrDefault(d => d.Key == key);
        return value.ValueKind switch
        {
            JsonValueKind.Null => "none",
            JsonValueKind.True => "Yes",
            JsonValueKind.False => "No",
            JsonValueKind.Number when def is not null => Format(def, value.GetDecimal()),
            JsonValueKind.Array => $"{value.GetArrayLength()} row(s) " + string.Join(", ", value.EnumerateArray().Select(row =>
                row.ValueKind == JsonValueKind.Object ? "[" + string.Join(" | ", row.EnumerateObject().Select(p => p.Value.ToString())) + "]" : row.ToString())),
            _ => value.ToString()
        };
    }
}
