using System.Globalization;
using System.Text.Json;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Payroll Configuration for the supervisor's active company. A change starts with the first cutoff that is not
/// approved, so approved payrolls never change. The page shows that date; the user does not choose it.
/// </summary>
public class PayrollConfigControl : UserControl, IRefreshablePage
{
    private const int HistoryPageSize = 10;
    private const int SettingRowHeight = 116;
    private const int ShiftRowHeight = 38;
    private const int SaveBarHeight = 92;

    /// <summary>Title, subtitle, and padding of a card that sets its own height.</summary>
    private const int CardFrame = 94;

    private sealed class ShiftRow
    {
        public required ShiftDto Source { get; init; }
        public required string Name { get; init; }
        public required string Hours { get; init; }
        public required string Break { get; init; }
        public required string Working { get; init; }
        public required string Employees { get; init; }
        public required AntdUI.ICell Default { get; init; }
        public required AntdUI.CellLink Edit { get; init; }
        public required AntdUI.CellLink Remove { get; init; }
    }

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

    private const string AddContribution = "+ Add contribution...";

    private static readonly (string Type, string Label, string Code)[] ContributionTypes =
    [
        ("SSS", "SSS", PayrollItemCodes.SssEmployee),
        ("PHILHEALTH", "PhilHealth", PayrollItemCodes.PhilHealthEmployee),
        ("PAGIBIG", "Pag-IBIG", PayrollItemCodes.PagIbigEmployee)
    ];

    private readonly Dictionary<string, (AppButton Button, Func<Task<Control>> Build)> _tabs = [];
    private readonly FlowLayoutPanel _tabBar;
    private readonly Panel _host;
    private const string FirstTab = "Salary & Schedule";
    private string _contributionType = "SSS";
    private int _holidayYear = DateTime.Today.Year;

    // Every database trip is slow over the internet, so tabs share what was loaded for a short time.
    // After the first time, a tab still opens at once with what is here while newer data loads for the next visit.
    private static readonly TimeSpan FreshTime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(10);
    private readonly HashSet<string> _refreshing = [];
    private int _cacheGeneration;
    private readonly Dictionary<string, (long LoadedAt, Task Load)> _cache = [];
    private readonly SemaphoreSlim _oneLoadAtATime = new(1, 1);
    private int _selection;
    private int _pending;
    private string _openTab = FirstTab;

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
            AppButton button = UiKit.Button(label, AppButtonVariant.SecondaryOutline, () => SelectTab(label), 38);
            button.Margin = new Padding(0, 0, 8, 6);
            _tabs[label] = (button, build);
            _tabBar.Controls.Add(button);
        }

        AddTab(FirstTab, () => BuildSettingsAsync(FirstTab, SettingSection.Salary, FirstTab,
            "Everyone is paid by daily rate, twice a month."));
        AddTab("Attendance", BuildAttendanceAsync);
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
        if (FilterDropdown.CreateSupervisorCompanyFilter(this, height: 40) is { } company)
        {
            var topFilterBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 48,
                BackColor = AppTheme.Colors.SurfaceWhite,
                Padding = new Padding(0, 0, 0, 8)
            };
            company.Dock = DockStyle.Right;
            company.Margin = new Padding(0);
            topFilterBar.Controls.Add(company);
            Controls.Add(topFilterBar);
        }
        SelectTab(FirstTab);
        PreloadTabs();
    }

    /// <summary>Leaves the open tab alone, because it may hold values the user has not saved yet.</summary>
    public async Task RefreshDataAsync()
    {
        PreloadTabs();
        while (IsBusy && !IsDisposed)
        {
            await Task.Delay(50);
        }
    }

    /// <summary>Drops what was loaded before and builds the open tab again, including anything typed on it.</summary>
    public void ReloadOpenTab()
    {
        ClearCache();
        SelectTab(_openTab);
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
                tab.Button.Height = 38;
            }
        }
        _tabBar.ResumeLayout();

        int selection = ++_selection;
        _openTab = label;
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
            && Age(saved.LoadedAt) < CacheTime
            && saved.Load is Task<ServiceResult<T>> recent
            && (!recent.IsCompleted || (recent.IsCompletedSuccessfully && recent.Result.IsSuccess)))
        {
            if (recent.IsCompleted && Age(saved.LoadedAt) >= FreshTime)
            {
                RefreshCache(key, call);
            }
            return recent;
        }

        Task<ServiceResult<T>> load = StartLoad(call);
        _cache[key] = (Environment.TickCount64, load);
        return load;
    }

    private static TimeSpan Age(long loadedAt) => TimeSpan.FromMilliseconds(Environment.TickCount64 - loadedAt);

    private async void RefreshCache<T>(string key, Func<string?, long, Task<ServiceResult<T>>> call)
    {
        if (!_refreshing.Add(key))
        {
            return;
        }

        int generation = _cacheGeneration;
        long startedAt = Environment.TickCount64;
        _pending++;
        try
        {
            Task<ServiceResult<T>> load = StartLoad(call);
            // A save in the meantime makes this answer too old to keep.
            if ((await load).IsSuccess && generation == _cacheGeneration)
            {
                _cache[key] = (startedAt, load);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Configuration refresh failed: {ex.Message}");
        }
        finally
        {
            _pending--;
            _refreshing.Remove(key);
        }
    }

    private void ClearCache()
    {
        _cache.Clear();
        _cacheGeneration++;
    }

    private Task<ServiceResult<T>> StartLoad<T>(Func<string?, long, Task<ServiceResult<T>>> call) =>
        Task.Run(async () =>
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

    private Task<ServiceResult<CompanySettingsDto>> LoadSettingsAsync() =>
        LoadAsync("settings", (token, company) => AppServices.Configuration.GetSettingsAsync(token, company));

    private Task<ServiceResult<IReadOnlyList<ShiftDto>>> LoadShiftsAsync() =>
        LoadAsync("shifts", (token, company) => AppServices.Shifts.ListAsync(token, company));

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

    /// <summary>Gets every tab ready one at a time, so opening them is instant.</summary>
    private async void PreloadTabs()
    {
        _pending++;
        try
        {
            foreach (Func<Task> load in new Func<Task>[] { LoadSettingsAsync, LoadShiftsAsync, LoadItemsAsync, LoadRatesAsync, LoadHolidaysAsync, LoadHistoryAsync })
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
        ClearCache();
        SelectTab(tab);
        PreloadTabs();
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
        ClearCache();
        if (AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            if (result.ErrorCode == ServiceErrorCode.StartDateChanged)
            {
                // A payroll was approved in the meantime. Nothing was saved; show the new date before asking again.
                Reload(tab);
            }
            return false;
        }
        Reload(tab);
        if (message is not null)
        {
            UiKit.Info(this, message, "Configuration Saved");
        }
        return true;
    }

    /// <summary>The start date in words above the buttons. Nobody types one.</summary>
    private static FlowLayoutPanel SaveBar(string note, params Control[] actions)
    {
        Label label = UiKit.Text(note, AppTheme.Typography.Label(), AppTheme.Colors.TextSecondary);
        label.Dock = DockStyle.None;
        label.AutoSize = true;
        label.Margin = new Padding(0, 0, 0, 6);
        return new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = SaveBarHeight,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 8, 0, 6),
            Controls = { label, UiKit.Row(actions) }
        };
    }

    private static string StartNote(string what, DateOnly start, DateOnly today) =>
        $"{what} start on {UiKit.Date(start)}." + (start > today ? " Until then, the rules in use today apply." : string.Empty);

    // Salary & Schedule, Premium Pay
    private async Task<Control> BuildSettingsAsync(string tab, SettingSection section, string title, string subtitle)
    {
        var loaded = await LoadSettingsAsync();
        return loaded.Data is { } data ? SettingsCard(data, tab, section, title, subtitle) : Failed(loaded.Message);
    }

    private SectionCard SettingsCard(CompanySettingsDto data, string tab, SettingSection section, string title, string subtitle)
    {
        var card = new SectionCard { Title = title, Subtitle = subtitle };
        List<SettingDto> settings = data.Settings.Where(s => s.Definition.Section == section).ToList();
        bool sameStart = settings.Select(s => s.StartsOn).Distinct().Count() == 1;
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
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, SettingRowHeight));
            }
            grid.Controls.Add(SettingCell(settings[i], inputs, showStart: !sameStart), i % 2, i / 2);
        }

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = AppTheme.Colors.SurfaceWhite };
        scroll.Controls.Add(grid);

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

            string when = sameStart ? $"from {UiKit.Date(settings[0].StartsOn)}" : "from the dates shown under each field";
            if (!ConfirmModal.Show(FindForm(), "Save Configuration",
                $"Apply these rules to {AppSession.ActiveCompanyName} {when}? Payrolls already approved keep their amounts.",
                confirmText: "Save Changes"))
            {
                return;
            }
            var result = await AppServices.ForActiveCompanyAsync(
                (token, company) => AppServices.Configuration.SaveSettingsAsync(token, company, section, values, data.Starts));
            Finish(result, tab, SavedMessage(result.Data));
        });

        card.BodyHost.Controls.Add(scroll);
        card.BodyHost.Controls.Add(SaveBar(
            sameStart ? StartNote("Changes", settings[0].StartsOn, data.Starts.Today) : "Each change starts on the date shown under its field.",
            save));
        return card;
    }

    private static string SavedMessage(IReadOnlyDictionary<string, DateOnly>? starts) => starts switch
    {
        null or { Count: 0 } => "Nothing was changed.",
        _ when starts.Values.Distinct().Count() == 1 => $"Saved. Applies from {UiKit.Date(starts.Values.First())}.",
        _ => "Saved.\n\n" + string.Join("\n", starts.Select(s => $"{PayrollSettingCatalog.Get(s.Key).Label}: applies from {UiKit.Date(s.Value)}"))
    };

    private static Panel SettingCell(SettingDto setting, Dictionary<string, Control> inputs, bool showStart)
    {
        SettingDefinition def = setting.Definition;
        var cell = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 18, 4), BackColor = Color.Transparent };
        List<string> notes = [];
        if (setting.CurrentValue != setting.Value)
        {
            notes.Add($"{Format(def, setting.CurrentValue)} applies until {UiKit.Date(setting.StartsOn.AddDays(-1))}.");
        }
        if (setting.UpcomingFrom is { } from)
        {
            notes.Add($"Changes to {Format(def, setting.UpcomingValue!.Value)} on {UiKit.Date(from)}. Saving here cancels that.");
        }
        bool important = notes.Count > 0;
        if (showStart)
        {
            notes.Add($"Changes start on {UiKit.Date(setting.StartsOn)}.");
        }
        Label note = UiKit.Text(string.Join(" ", [.. notes, def.Help]), AppTheme.Typography.CreateFont(9f, FontStyle.Regular),
            important ? AppTheme.Colors.PrimaryDeep : AppTheme.Colors.TextMuted, ContentAlignment.TopLeft);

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
            var numBox = new AppTextBox
            {
                LabelText = def.Label,
                InputMode = def.Kind == SettingKind.TimeOfDay
                    ? AppInputMode.Time24h
                    : (def.WholeNumber ? AppInputMode.Integer : AppInputMode.Decimal),
                DecimalPlaces = def.WholeNumber ? 0 : 2,
                MinValue = def.Kind == SettingKind.TimeOfDay ? null : def.Min,
                MaxValue = def.Kind == SettingKind.TimeOfDay ? null : def.Max,
                IsRequired = true,
                RestoreDefaultOnBlur = true,
                SelectAllOnFocus = true,
                Dock = DockStyle.Top,
                Height = 76,
                BoxHeight = 38
            };
            numBox.SetTextAndDefault(Format(def, setting.Value));
            input = box = numBox;
        }
        inputs[def.Key] = input;
        cell.Controls.Add(note);
        cell.Controls.Add(box);
        return cell;
    }

    // Attendance: the shifts on top, the rules about them below
    private async Task<Control> BuildAttendanceAsync()
    {
        var loaded = await LoadSettingsAsync();
        var shifts = await LoadShiftsAsync();
        if (loaded.Data is not { } data || shifts.Data is not { } list)
        {
            return Failed(loaded.IsSuccess ? shifts.Message : loaded.Message);
        }

        SectionCard rules = SettingsCard(data, "Attendance", SettingSection.Attendance, "Overtime, Late, and Undertime",
            "Late, undertime, and overtime follow each employee's shift.");
        int rows = (data.Settings.Count(s => s.Definition.Section == SettingSection.Attendance) + 1) / 2;
        rules.Dock = DockStyle.Top;
        rules.Height = CardFrame + rows * SettingRowHeight + SaveBarHeight;

        var shiftsHost = new Panel { Dock = DockStyle.Top, Padding = new Padding(0, 0, 0, 14), BackColor = AppTheme.Colors.SurfaceWhite };
        ShowShifts(shiftsHost, list);
        var page = new Panel { AutoScroll = true, BackColor = AppTheme.Colors.SurfaceWhite };
        page.Controls.Add(rules);
        page.Controls.Add(shiftsHost);
        return page;
    }

    private void ShowShifts(Panel host, IReadOnlyList<ShiftDto> shifts)
    {
        var card = new SectionCard
        {
            Dock = DockStyle.Fill,
            Title = "Shifts",
            Subtitle = "Each employee works one shift, chosen in the Employees page."
        };

        // Only this card is loaded again, so rules typed below but not saved yet stay as they are.
        async Task DoneAsync<T>(ServiceResult<T> result, string message)
        {
            ClearCache();
            if (AppServices.HandleAuthorizationFailure(result, FindForm()))
            {
                return;
            }
            var fresh = await LoadShiftsAsync();
            if (!host.IsDisposed && fresh.Data is { } list)
            {
                ShowShifts(host, list);
            }
            PreloadTabs();
            UiKit.Info(this, message, "Shift Saved");
        }

        async Task EditAsync(ShiftDto? shift)
        {
            using var modal = new ShiftModal(shift, shifts.Select(s => s.Name).ToList());
            if (modal.ShowDialog(FindForm()) == DialogResult.OK && modal.Saved is { } saved)
            {
                await DoneAsync(ServiceResult<bool>.Ok(true), $"Shift saved.{saved.Recalculated.Summary}");
            }
        }
        card.SetHeaderAction(UiKit.Button("+ Add Shift", AppButtonVariant.CompactAction, () => EditAsync(null)));

        AntdUI.Table table = MctTableHelper.CreateTable(rowHeight: ShiftRowHeight, headerHeight: 36);
        table.Columns =
        [
            new AntdUI.Column("Name", "NAME", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Hours", "HOURS", AntdUI.ColumnAlign.Left) { Width = "21%", Ellipsis = true },
            new AntdUI.Column("Break", "BREAK", AntdUI.ColumnAlign.Left) { Width = "17%", Ellipsis = true },
            new AntdUI.Column("Working", "WORKING HOURS", AntdUI.ColumnAlign.Left) { Width = "12%", Ellipsis = true },
            new AntdUI.Column("Employees", "EMPLOYEES", AntdUI.ColumnAlign.Left) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Default", "DEFAULT", AntdUI.ColumnAlign.Center) { Width = "12%" },
            new AntdUI.Column("Edit", "", AntdUI.ColumnAlign.Center) { Width = "7%" },
            new AntdUI.Column("Remove", "", AntdUI.ColumnAlign.Center) { Width = "9%" }
        ];
        table.DataSource = shifts.Select(s => new ShiftRow
        {
            Source = s,
            Name = s.Name,
            Hours = s.Times.Hours,
            Break = s.Times.BreakMinutes == 0 ? "None" : $"{ShiftTimes.TimeText(s.Times.BreakStart)}, {s.Times.BreakMinutes} min",
            Working = (s.Times.WorkingMinutes / 60m).ToString("0.##", CultureInfo.InvariantCulture),
            Employees = s.EmployeeCount.ToString(CultureInfo.InvariantCulture),
            Default = s.IsDefault ? MctTableHelper.CreateStatusTag("Default") : new AntdUI.CellLink("default", "Make default"),
            Edit = new AntdUI.CellLink("edit", "Edit"),
            Remove = new AntdUI.CellLink("remove", "Remove")
        }).ToList();
        table.CellButtonClick += async (_, e) =>
        {
            if (e.Record is not ShiftRow { Source: var shift })
            {
                return;
            }
            switch (e.Btn.Id)
            {
                case "edit":
                    await EditAsync(shift);
                    break;
                case "default":
                    await DoneAsync(
                        await AppServices.ForActiveCompanyAsync((token, company) => AppServices.Shifts.SetDefaultAsync(token, company, shift.ShiftId)),
                        $"New employees now start on {shift.Name}. Current employees keep their shift.");
                    break;
                case "remove" when ConfirmModal.Show(FindForm(), "Remove Shift", $"Remove {shift.Name} ({shift.Times.Hours})?", "Remove", isDestructive: true):
                    await DoneAsync(
                        await AppServices.ForActiveCompanyAsync((token, company) => AppServices.Shifts.RemoveAsync(token, company, shift.ShiftId)),
                        $"{shift.Name} was removed.");
                    break;
            }
        };
        card.BodyHost.Controls.Add(table);

        Control[] old = host.Controls.Cast<Control>().ToArray();
        host.SuspendLayout();
        host.Controls.Clear();
        int bodyHeight = shifts.Count == 0 ? 84 : shifts.Count * ShiftRowHeight + 16;
        host.Height = CardFrame + 36 + bodyHeight + host.Padding.Bottom;
        host.Controls.Add(card);
        host.ResumeLayout();
        foreach (Control control in old)
        {
            control.Dispose();
        }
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
            using var modal = new PayItemModal(item, data.Starts.Cutoff, choices);
            if (modal.ShowDialog(FindForm()) == DialogResult.OK)
            {
                Reload("Allowances & Deductions");
                if (modal.Saved is { } saved)
                {
                    UiKit.Info(this, $"Saved. Applies from {UiKit.Date(saved.StartsOn)}.", "Configuration Saved");
                }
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

        // The company's own contributions follow the built-in ones. Their rates and schedule use the same code.
        List<(string Type, string Label, string Code)> types =
        [
            .. ContributionTypes,
            .. itemData.Contributions.Select(c => (c.Code, c.Status == "Ended" ? $"{c.Name} (stopped)" : c.Name, c.Code))
        ];
        var type = types.FirstOrDefault(t => t.Type == _contributionType, types[0]);
        _contributionType = type.Type;
        CompanyContributionDto? own = itemData.Contributions.FirstOrDefault(c => c.Code == type.Code);
        var card = new SectionCard
        {
            Title = $"{type.Label} Contribution",
            Subtitle = $"Percent is a share of the monthly salary. Fixed is the same pesos every month. Only for {AppSession.ActiveCompanyName}."
        };
        async Task EditAsync(CompanyContributionDto? contribution)
        {
            var people = await AppServices.ForActiveCompanyAsync((token, company) =>
                AppServices.Employees.ListAsync(token, companyIdFilter: company, isActiveCompanyContext: true));
            if (AppServices.HandleAuthorizationFailure(people, FindForm()))
            {
                return;
            }
            // Someone already selected stays listed even if inactive, so saving does not silently drop them.
            List<EmployeeDto> choices = people.Data!
                .Where(e => e.Status == "ACTIVE" || contribution?.EmployeeIds.Contains(e.EmployeeId) == true)
                .ToList();
            using var modal = new ContributionModal(contribution, itemData.Starts.Cutoff, choices);
            if (modal.ShowDialog(FindForm()) != DialogResult.OK)
            {
                return;
            }
            ClearCache();
            if (modal.Saved is { } saved)
            {
                // Open the one just saved.
                var fresh = await LoadItemsAsync();
                _contributionType = fresh.Data?.Contributions.FirstOrDefault(c => c.ItemTypeId == saved.ItemTypeId)?.Code ?? _contributionType;
                UiKit.Info(this, $"Saved. Applies from {UiKit.Date(saved.StartsOn)}.", "Configuration Saved");
            }
            Reload("Contributions");
        }
        FilterDropdown typePicker = UiKit.Dropdown(types.Select(t => t.Label).Append(AddContribution), type.Label);
        typePicker.Dock = DockStyle.None;
        typePicker.Size = new Size(200, 36);
        typePicker.SelectedItemChanged += (_, label) =>
        {
            if (label == AddContribution)
            {
                typePicker.SelectedItem = type.Label;
                BeginInvoke(async () => await EditAsync(null));
                return;
            }
            _contributionType = types.First(t => t.Label == label).Type;
            BeginInvoke(() => SelectTab("Contributions"));
        };
        card.SetHeaderAction(typePicker);

        // Beside the schedule, because the card's header has room for the dropdown only.
        var ownActions = new List<Control>();
        if (own is not null)
        {
            ownActions.Add(UiKit.Button("Edit Details", AppButtonVariant.SecondaryOutline, () => EditAsync(own)));
            if (own.Status != "Ended")
            {
                ownActions.Add(UiKit.Button("Stop", AppButtonVariant.SecondaryOutline, async () =>
                {
                    if (ConfirmModal.Show(FindForm(), "Stop Contribution",
                        $"Stop {own.Name} after the current cutoff? Past payrolls keep it.", "Stop", isDestructive: true))
                    {
                        Finish(await AppServices.ForActiveCompanyAsync((token, company) =>
                            AppServices.Configuration.StopItemAsync(token, company, own.ItemTypeId)), "Contributions");
                    }
                }));
            }
        }

        StyledDataGridView grid = RateGrid(
            ("Monthly salary from (₱)", false),
            ("Computed as", true),
            ("Employee share (% or ₱)", false),
            ("Employer share (% or ₱)", false));
        List<ContributionRateInput> loadedRows = [];
        void Fill(ContributionRateVersion version)
        {
            loadedRows = version.Rows.ToList();
            grid.Rows.Clear();
            foreach (ContributionRateInput row in version.Rows)
            {
                decimal scale = row.RateType == "PERCENT" ? 100m : 1m;
                grid.Rows.Add(Number(row.SalaryFrom), row.RateType == "PERCENT" ? "Percent" : "Fixed amount",
                    Number(row.EmployeeShare * scale), Number(row.EmployerShare * scale));
            }
        }

        List<ContributionRateVersion> versions = data.Contributions.Where(v => v.Type == type.Type).ToList();
        FilterDropdown versionPicker = VersionPicker(versions, data.Starts, v => (v.EffectiveFrom, v.IsDefault), Fill);

        ContributionFrequencyDto? current = itemData.ContributionFrequencies.FirstOrDefault(f => f.Code == type.Code);
        string savedFrequency = current?.Frequency ?? "EVERY_PERIOD";
        FilterDropdown frequency = UiKit.Dropdown(
            PayItemModal.Frequencies.Select(f => f.Label),
            PayItemModal.LabelOf(PayItemModal.Frequencies, savedFrequency));
        frequency.Dock = DockStyle.None;
        frequency.Size = new Size(200, 40);
        frequency.Margin = new Padding(0, 0, 10, 0);

        AppButton save = UiKit.Button("Save Changes", AppButtonVariant.CompactAction, async () =>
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
            string selectedFrequency = PayItemModal.CodeOf(PayItemModal.Frequencies, frequency.SelectedItem);
            bool ratesChanged = !input.SequenceEqual(loadedRows);
            bool scheduleChanged = !string.Equals(selectedFrequency, savedFrequency, StringComparison.OrdinalIgnoreCase);

            await SaveRatesAndScheduleAsync(
                tab: "Contributions",
                title: $"Save {type.Label} Changes",
                tableLabel: $"{type.Label} rates",
                tableChanged: ratesChanged,
                tableStart: data.Starts.Cutoff,
                saveTable: (token, company, start) => AppServices.Configuration.SaveContributionRatesAsync(token, company, type.Type, input, start),
                scheduleLabel: $"{type.Label} deduction schedule ({frequency.SelectedItem})",
                scheduleChanged: scheduleChanged,
                scheduleStart: itemData.Starts.Month,
                saveSchedule: (token, company, start) => AppServices.Configuration.SaveContributionFrequencyAsync(token, company, type.Code, selectedFrequency, start));
        });

        string note = $"New rates start on {UiKit.Date(data.Starts.Cutoff)}. A new schedule starts on {UiKit.Date(itemData.Starts.Month)}.";
        if (current is not null && current.CurrentFrequency != current.Frequency)
        {
            note += $" Until then: {PayItemModal.LabelOf(PayItemModal.Frequencies, current.CurrentFrequency).ToLowerInvariant()}.";
        }

        card.BodyHost.Controls.Add(grid);
        card.BodyHost.Controls.Add(RateToolbar(versionPicker, grid, () => grid.Rows.Add("", "Percent", "", "")));
        Label deduct = UiKit.Text("Deduct", AppTheme.Typography.Label(), AppTheme.Colors.TextSecondary, ContentAlignment.MiddleRight);
        deduct.Dock = DockStyle.None;
        deduct.Size = new Size(54, 40);
        deduct.Margin = new Padding(0, 0, 6, 0);
        card.BodyHost.Controls.Add(SaveBar(note, [deduct, frequency, save, .. ownActions]));
        return card;
    }

    // Tax
    private async Task<Control> BuildTaxAsync()
    {
        var loaded = await LoadRatesAsync();
        var items = await LoadItemsAsync();
        if (loaded.Data is not { } data || items.Data is not { } itemData)
        {
            return Failed(loaded.IsSuccess ? items.Message : loaded.Message);
        }

        var card = new SectionCard
        {
            Title = "Withholding Tax",
            Subtitle = "Table for each cutoff: base tax plus the rate on pay above each row's start."
        };
        StyledDataGridView grid = RateGrid(("Taxable pay from (₱)", false), ("Base tax (₱)", false), ("Rate on the excess (%)", false));
        List<TaxBracketInput> loadedRows = [];
        FilterDropdown versionPicker = VersionPicker(data.TaxBrackets, data.Starts, v => (v.EffectiveFrom, v.IsDefault), version =>
        {
            loadedRows = version.Rows.ToList();
            grid.Rows.Clear();
            foreach (TaxBracketInput row in version.Rows)
            {
                grid.Rows.Add(Number(row.BracketFrom), Number(row.BaseTax), Number(row.Rate * 100m));
            }
        });
        card.BodyHost.Controls.Add(grid);
        card.BodyHost.Controls.Add(RateToolbar(versionPicker, grid, () => grid.Rows.Add("", "", "")));
        ContributionFrequencyDto? current = itemData.ContributionFrequencies.FirstOrDefault(f => f.Code == PayrollItemCodes.Tax);
        string savedSchedule = current?.Frequency ?? "EVERY_PERIOD";
        FilterDropdown schedule = UiKit.Dropdown(
            TaxSchedules.Select(f => f.Label), PayItemModal.LabelOf(TaxSchedules, savedSchedule));
        schedule.SetAccessibleName("When withholding tax is deducted");
        schedule.Dock = DockStyle.None;
        schedule.Size = new Size(200, 40);
        schedule.Margin = new Padding(0, 0, 10, 0);

        AppButton save = UiKit.Button("Save Changes", AppButtonVariant.CompactAction, async () =>
        {
            if (!TryReadRows(grid, 3, out List<decimal[]> rows))
            {
                return;
            }
            var input = rows.Select(r => new TaxBracketInput(r[0], r[1], r[2] / 100m)).ToList();
            string selectedCode = PayItemModal.CodeOf(TaxSchedules, schedule.SelectedItem);
            bool tableChanged = !input.SequenceEqual(loadedRows);
            bool scheduleChanged = !string.Equals(selectedCode, savedSchedule, StringComparison.OrdinalIgnoreCase);

            await SaveRatesAndScheduleAsync(
                tab: "Tax",
                title: "Save Withholding Tax Changes",
                tableLabel: "Withholding tax table",
                tableChanged: tableChanged,
                tableStart: data.Starts.Cutoff,
                saveTable: (token, company, start) => AppServices.Configuration.SaveTaxBracketsAsync(token, company, input, start),
                scheduleLabel: $"Withholding tax schedule ({schedule.SelectedItem})",
                scheduleChanged: scheduleChanged,
                scheduleStart: itemData.Starts.Month,
                saveSchedule: (token, company, start) => AppServices.Configuration.SaveContributionFrequencyAsync(token, company, PayrollItemCodes.Tax, selectedCode, start),
                warning: scheduleChanged && selectedCode == "SECOND_CUTOFF" ? SecondCutoffTaxWarning : null);
        });

        string note = $"{StartNote("Changes", data.Starts.Cutoff, data.Starts.Today)} A new schedule starts on {UiKit.Date(itemData.Starts.Month)}.";
        if (current is not null && current.CurrentFrequency != current.Frequency)
        {
            note += $" Until then: {PayItemModal.LabelOf(TaxSchedules, current.CurrentFrequency).ToLowerInvariant()}.";
        }
        Label deduct = UiKit.Text("Deduct", AppTheme.Typography.Label(), AppTheme.Colors.TextSecondary, ContentAlignment.MiddleRight);
        deduct.Dock = DockStyle.None;
        deduct.Size = new Size(54, 40);
        deduct.Margin = new Padding(0, 0, 6, 0);
        card.BodyHost.Controls.Add(SaveBar(note, deduct, schedule, save));
        return card;
    }

    private static readonly (string Code, string Label)[] TaxSchedules =
    [
        ("EVERY_PERIOD", "Every payroll"),
        ("SECOND_CUTOFF", "Second cutoff only")
    ];

    private const string SecondCutoffTaxWarning =
        "Tax for the whole month will be taken on the second cutoff, so that payday will be lower. "
        + "Anyone who leaves before then will not be taxed automatically. Check this with your accountant.";

    private async Task SaveRatesAndScheduleAsync(
        string tab,
        string title,
        string tableLabel,
        bool tableChanged,
        DateOnly tableStart,
        Func<string?, long, DateOnly, Task<ServiceResult<DateOnly>>> saveTable,
        string scheduleLabel,
        bool scheduleChanged,
        DateOnly scheduleStart,
        Func<string?, long, DateOnly, Task<ServiceResult<DateOnly>>> saveSchedule,
        string? warning = null)
    {
        if (!tableChanged && !scheduleChanged)
        {
            UiKit.Info(this, "Nothing was changed.", title);
            return;
        }

        var lines = new List<string>();
        if (tableChanged)
        {
            lines.Add($"• {tableLabel} — applies starting {UiKit.Date(tableStart)}");
        }
        if (scheduleChanged)
        {
            lines.Add($"• {scheduleLabel} — applies starting {UiKit.Date(scheduleStart)}");
        }

        string prompt = (warning is null ? string.Empty : warning + "\n\n")
            + $"Apply the following change(s) to {AppSession.ActiveCompanyName}?\n\n"
            + string.Join("\n", lines)
            + "\n\nOther companies and approved payrolls do not change.";

        if (!ConfirmModal.Show(FindForm(), title, prompt, confirmText: "Save Changes"))
        {
            return;
        }

        var savedSummary = new List<string>();
        if (tableChanged)
        {
            var tableRes = await AppServices.ForActiveCompanyAsync((token, company) => saveTable(token, company, tableStart));
            if (!tableRes.IsSuccess)
            {
                Finish(tableRes, tab, string.Empty);
                return;
            }
            savedSummary.Add($"{tableLabel} saved (applies from {UiKit.Date(tableRes.Data)}).");
        }

        if (scheduleChanged)
        {
            var scheduleRes = await AppServices.ForActiveCompanyAsync((token, company) => saveSchedule(token, company, scheduleStart));
            if (!scheduleRes.IsSuccess)
            {
                if (savedSummary.Count > 0)
                {
                    ClearCache();
                    SelectTab(tab);
                    PreloadTabs();
                }
                Finish(scheduleRes, tab, string.Empty);
                return;
            }
            savedSummary.Add($"{scheduleLabel} saved (applies from {UiKit.Date(scheduleRes.Data)}).");
        }

        Finish(ServiceResult<bool>.Ok(true), tab, string.Join("\n", savedSummary));
    }

    /// <summary>Lists every version. Opens on the one a save would replace, and marks the one in use today.</summary>
    private static FilterDropdown VersionPicker<T>(
        IReadOnlyList<T> versions,
        RuleStarts starts,
        Func<T, (DateOnly From, bool IsDefault)> key,
        Action<T> show)
    {
        // The company's own rates win over the starting rates, however old they are.
        T? At(DateOnly date) => versions.Where(v => key(v).From <= date)
            .OrderBy(v => key(v).IsDefault)
            .ThenByDescending(v => key(v).From)
            .FirstOrDefault();
        T? current = At(starts.Today);
        T? opened = At(starts.Cutoff);
        string Name(T version) => $"{UiKit.Date(key(version).From)}{(key(version).IsDefault ? " (starting rates)" : string.Empty)}"
            + (Equals(version, current) ? " · in use" : string.Empty);

        List<string> labels = versions.Select(Name).ToList();
        var font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold);
        int width = Math.Clamp(
            labels.Select(l => TextRenderer.MeasureText(l, font).Width + 56).DefaultIfEmpty(320).Max(),
            320,
            460);

        FilterDropdown picker = UiKit.Dropdown(labels, opened is null ? null : Name(opened));
        picker.Dock = DockStyle.None;
        picker.Size = new Size(width, 40);
        picker.SelectedItemChanged += (_, name) => show(versions.First(v => Name(v) == name));
        if (opened is not null)
        {
            show(opened);
        }
        return picker;
    }

    private static Panel RateToolbar(FilterDropdown versions, DataGridView grid, Action addRow)
    {
        AppButton add = UiKit.Button("+ Add Row", AppButtonVariant.SecondaryOutline, addRow);
        AppButton remove = UiKit.Button("Remove Row", AppButtonVariant.SecondaryOutline, () =>
        {
            if (grid.CurrentRow is { } row)
            {
                grid.Rows.Remove(row);
            }
        });
        remove.Margin = new Padding(0);

        versions.Dock = DockStyle.Left;
        versions.Margin = new Padding(0);

        FlowLayoutPanel rightActions = UiKit.Row(add, remove);
        rightActions.Dock = DockStyle.Right;

        var bar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 48,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 0, 0, 8)
        };
        bar.Controls.Add(versions);
        bar.Controls.Add(rightActions);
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
        "shifts" => "Shifts",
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
            // Rules from before each shift had its own hours. Old changes still list them.
            JsonValueKind.Number when key is "shift_start" or "shift_end" or "break_start" => ShiftTimes.TimeText((int)value.GetDecimal()),
            JsonValueKind.Number when key == "move_weekend_pay_to_friday" => value.GetDecimal() == 1m ? "Yes" : "No",
            JsonValueKind.Array => $"{value.GetArrayLength()} row(s) " + string.Join(", ", value.EnumerateArray().Select(row =>
                row.ValueKind == JsonValueKind.Object ? "[" + string.Join(" | ", row.EnumerateObject().Select(p => p.Value.ToString())) + "]" : row.ToString())),
            _ => value.ToString()
        };
    }
}
