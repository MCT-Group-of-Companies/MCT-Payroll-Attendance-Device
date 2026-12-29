using System.Globalization;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// 4-tab Attendance and Timekeeping workspace:
/// Daily Attendance, Import and Clean, Summary Review, and Files and Adjustments.
/// </summary>
public class AttendanceTimekeepingControl : UserControl, IRefreshablePage
{
    private const int DailyPageSize = 5;
    private const int StagedPageSize = 6;

    private const string TabDaily = "Daily Attendance";
    private const string TabImportClean = "Import and Clean";
    private const string TabSummary = "Summary Review";
    private const string TabFilesAdj = "Files and Adjustments";

    private sealed class DailyRow
    {
        public required AttendanceRecord Source { get; init; }
        public required string Name { get; init; }
        public required string Date { get; init; }
        public required string Am { get; init; }
        public required string Pm { get; init; }
        public required string OtPunches { get; init; }
        public required string Late { get; init; }
        public required string Ot { get; init; }
        public required string Ut { get; init; }
        public required string Remarks { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private sealed class StagedRow
    {
        public required StagedAttendanceRowDto Source { get; init; }
        public required string Employee { get; init; }
        public required string Date { get; init; }
        public required string FirstTimezone { get; init; }
        public required string SecondTimezone { get; init; }
        public required string Ot { get; init; }
        public required string Late { get; init; }
        public required string Overtime { get; init; }
        public required string Undertime { get; init; }
        public required string TotalPresent { get; init; }
        public required string TotalAbsent { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private sealed class SummaryRow
    {
        public required string Employee { get; init; }
        public required string Scheduled { get; init; }
        public required string Actual { get; init; }
        public required string Projected { get; init; }
        public required string Absent { get; init; }
        public required string Late { get; init; }
        public required string Undertime { get; init; }
        public required string Overtime { get; init; }
        public required AntdUI.CellTag Unconfirmed { get; init; }
    }

    private sealed class FileHistoryRow
    {
        public required UploadedAttendanceFileDto Source { get; init; }
        public required string FileName { get; init; }
        public required string Period { get; init; }
        public required string Uploaded { get; init; }
        public required string Rows { get; init; }
        public required string Sizes { get; init; }
        public required string Compression { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.ICell Action { get; init; }
    }

    private sealed class AdjustmentRow
    {
        public required AttendanceAdjustmentDto Source { get; init; }
        public required string Employee { get; init; }
        public required string Date { get; init; }
        public required string Cutoff { get; init; }
        public required string Comparison { get; init; }
        public required string Delta { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required string Reason { get; init; }
        public required AntdUI.ICell Action { get; init; }
    }

    // Header & navigation
    private readonly FilterDropdown _periodPicker;
    private readonly Label _statusLabel;
    private readonly Dictionary<string, AppButton> _tabButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Panel> _tabPanels = new(StringComparer.Ordinal);
    private string _activeTab = TabDaily;

    // Data state
    private IReadOnlyList<PayrollPeriod> _periods = [];
    private PayrollPeriod? _selectedPeriod;
    private int _requestId;

    // Tab 1: Daily Attendance
    private readonly SearchInput _dailySearch;
    private readonly FilterDropdown _dailyStatusFilter;
    private readonly AntdUI.Table _dailyGrid;
    private readonly EmptyState _dailyEmpty;
    private readonly PaginationBar _dailyPagination;
    private IReadOnlyList<AttendanceRecord>? _dailyRecords;
    private int _dailyPage = 1;

    // Tab 2: Import and Clean
    private readonly FilterDropdown _draftSelector;
    private readonly RoundedPanel _duplicateBanner;
    private readonly Label _duplicateBannerLabel;
    private readonly RoundedPanel _skippedBanner;
    private readonly Label _skippedBannerLabel;
    private readonly Label _draftStatsLabel;
    private readonly FilterDropdown _stagedFilter;
    private readonly AppButton _btnOverwriteAll;
    private readonly AppButton _btnKeepAll;
    private readonly AppButton _btnCancelDraft;
    private readonly AppButton _btnCommitDraft;
    private readonly AntdUI.Table _stagedGrid;
    private readonly EmptyState _stagedEmpty;
    private readonly PaginationBar _stagedPagination;
    private IReadOnlyList<AttendanceDraftBatchDto> _draftBatches = [];
    private AttendanceDraftBatchDto? _activeDraft;
    private int _stagedPage = 1;
    private Form? _stagedHoverTooltip;
    private long? _stagedHoverImportId;

    // Tab 3: Summary Review
    private readonly RoundedPanel _unconfirmedBanner;
    private readonly Label _unconfirmedBannerLabel;
    private readonly AppTextBox _summarySearch;
    private readonly AntdUI.Table _summaryGrid;
    private readonly EmptyState _summaryEmpty;
    private AttendancePeriodSummaryDto? _periodSummary;

    // Tab 4: Files and Adjustments
    private readonly AntdUI.Table _filesGrid;
    private readonly EmptyState _filesEmpty;
    private readonly AntdUI.Table _adjustmentsGrid;
    private readonly EmptyState _adjustmentsEmpty;
    private IReadOnlyList<UploadedAttendanceFileDto> _uploadedFiles = [];
    private IReadOnlyList<AttendanceAdjustmentDto> _adjustments = [];

    public AttendanceTimekeepingControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Size = new Size(1100, 700);
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 6, 0, 10);

        // 1. Top Action Bar: row count on left; company filter, cutoff picker, and Import menu on right
        _periodPicker = new FilterDropdown { Size = new Size(220, 40), Margin = new Padding(0, 0, 10, 0) };
        _periodPicker.SetFontSize(10.5f);
        _periodPicker.SetItems([ScreenLoader.LoadingText], ScreenLoader.LoadingText);
        _periodPicker.SelectedItemChanged += (_, label) =>
        {
            PayrollPeriod? match = _periods.FirstOrDefault(p => p.Label == label);
            if (match is not null && match != _selectedPeriod)
            {
                _selectedPeriod = match;
                _dailyPage = 1;
                ReloadActivePeriodData();
            }
        };

        _statusLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Right,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextSecondary,
            TextAlign = ContentAlignment.MiddleRight,
            Padding = new Padding(8, 0, 0, 0),
            UseCompatibleTextRendering = true
        };

        var btnImport = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.Button,
            Text = "Import Attendance",
            LeadingIcon = AppButtonIcon.Import,
            ShowDropdownChevron = true,
            Size = new Size(222, 40),
            Font = AppTheme.Typography.CreateFont(11f, FontStyle.Bold),
            Margin = new Padding(0)
        };
        btnImport.Click += (_, _) => ShowImportMenu(btnImport);

        Panel actionBar = UiKit.ActionBar(
            null,
            FilterDropdown.CreateSupervisorCompanyFilter(this, height: 40),
            _periodPicker,
            btnImport);

        // 2. Pill Tab Bar (4 tabs on left, row count on right)
        var tabBarHost = new Panel
        {
            Dock = DockStyle.Top,
            Height = 48,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 2, AppTheme.Spacing.PagePadding, 6)
        };
        var tabFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };
        var tabFont = AppTheme.Typography.CreateFont(11f, FontStyle.Bold);
        foreach (string tabName in new[] { TabDaily, TabImportClean, TabSummary, TabFilesAdj })
        {
            int tabWidth = Math.Max(164, TextRenderer.MeasureText(tabName, tabFont).Width + 36);
            var btn = new AppButton
            {
                Variant = tabName == _activeTab ? AppButtonVariant.CompactAction : AppButtonVariant.SecondaryOutline,
                CornerRadius = AppTheme.Radii.Button,
                Text = tabName,
                Size = new Size(tabWidth, 38),
                Font = tabFont,
                Margin = new Padding(0, 0, 8, 0)
            };
            btn.Click += (_, _) => SelectTab(tabName);
            _tabButtons[tabName] = btn;
            tabFlow.Controls.Add(btn);
        }
        tabBarHost.Controls.Add(tabFlow);
        tabBarHost.Controls.Add(_statusLabel);

        // 3. Tab Panels Host
        var contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 4, AppTheme.Spacing.PagePadding, 0)
        };

        // --- TAB 1: DAILY ATTENDANCE ---
        (_dailySearch, _dailyStatusFilter, _dailyGrid, _dailyEmpty, _dailyPagination) = BuildDailyTab(out Panel dailyPanel);
        _tabPanels[TabDaily] = dailyPanel;

        // --- TAB 2: IMPORT AND CLEAN ---
        (_draftSelector, _duplicateBanner, _duplicateBannerLabel, _skippedBanner, _skippedBannerLabel,
            _draftStatsLabel, _stagedFilter,
            _btnOverwriteAll, _btnKeepAll, _btnCancelDraft, _btnCommitDraft,
            _stagedGrid, _stagedEmpty, _stagedPagination) = BuildImportCleanTab(out Panel importPanel);
        _tabPanels[TabImportClean] = importPanel;

        // --- TAB 3: SUMMARY REVIEW ---
        (_unconfirmedBanner, _unconfirmedBannerLabel, _summarySearch, _summaryGrid, _summaryEmpty) = BuildSummaryTab(out Panel summaryPanel);
        _tabPanels[TabSummary] = summaryPanel;

        // --- TAB 4: FILES AND ADJUSTMENTS ---
        (_filesGrid, _filesEmpty, _adjustmentsGrid, _adjustmentsEmpty) = BuildFilesAdjustmentsTab(out Panel filesPanel);
        _tabPanels[TabFilesAdj] = filesPanel;

        foreach (Panel p in _tabPanels.Values)
        {
            p.Dock = DockStyle.Fill;
            p.Visible = false;
            contentHost.Controls.Add(p);
        }
        _tabPanels[TabDaily].Visible = true;

        Controls.Add(contentHost);
        Controls.Add(tabBarHost);
        Controls.Add(actionBar);

        Disposed += (_, _) => DismissStagedTooltip();

        BindDailyGrid();
        _ = Reload();
    }

    public Task RefreshDataAsync() => Reload();

    private bool _filesLoaded;
    private bool _draftsLoaded;

    private void SelectTab(string tabName)
    {
        DismissStagedTooltip();
        _activeTab = tabName;
        foreach (var (name, btn) in _tabButtons)
        {
            btn.Variant = name == tabName ? AppButtonVariant.CompactAction : AppButtonVariant.SecondaryOutline;
            btn.Height = 38;
        }
        foreach (var (name, panel) in _tabPanels)
        {
            panel.Visible = name == tabName;
        }

        if (tabName == TabImportClean && !_draftsLoaded && _selectedPeriod is not null)
        {
            LoadDraftsOnly();
        }
        else if (tabName == TabImportClean && _draftsLoaded)
        {
            BindStagedGrid();
        }
        else if (tabName == TabSummary)
        {
            BindSummaryGrid();
        }
        else if (tabName == TabFilesAdj && !_filesLoaded && _selectedPeriod is not null)
        {
            LoadFilesAndAdjustmentsOnly();
        }
        else if (tabName == TabFilesAdj && _filesLoaded)
        {
            BindFilesAndAdjustments();
        }
    }

    private void LoadDraftsOnly()
    {
        int reqId = _requestId;
        ScreenLoader.Run(
            this,
            () => AppServices.LoadForActiveCompanyAsync((t, c) => AppServices.Attendance.ListDraftBatchesAsync(t, c)),
            res =>
            {
                if (reqId != _requestId || !res.IsSuccess || res.Data is null) return;
                _draftsLoaded = true;
                _draftBatches = res.Data;
                SyncActiveDraftSelection();
                UpdateHeaderBadges();
                BindStagedGrid();
            });
    }

    private void LoadFilesAndAdjustmentsOnly()
    {
        int reqId = _requestId;
        ScreenLoader.Run(
            this,
            async () =>
            {
                var files = await AppServices.LoadForActiveCompanyAsync((t, c) => AppServices.Attendance.ListUploadedFilesAsync(t, c));
                var adj = await AppServices.LoadForActiveCompanyAsync((t, c) => AppServices.Attendance.ListAdjustmentsAsync(t, c));
                return (files, adj);
            },
            res =>
            {
                if (reqId != _requestId) return;
                _filesLoaded = true;
                if (res.files.IsSuccess && res.files.Data is not null) _uploadedFiles = res.files.Data;
                if (res.adj.IsSuccess && res.adj.Data is not null) _adjustments = res.adj.Data;
                BindFilesAndAdjustments();
            });
    }

    private Task Reload()
    {
        int reqId = ++_requestId;
        DateOnly? requestedStart = _selectedPeriod?.Start;
        int failures = DataChanges.LoadFailures;
        _statusLabel.Text = "Loading...";

        return ScreenLoader.RunAsync(
            this,
            async () =>
            {
                var periodsRes = await AppServices.LoadForActiveCompanyAsync((t, c) => AppServices.PayrollRuns.ListPeriodsAsync(t, c));
                if (!periodsRes.IsSuccess || periodsRes.Data is null || periodsRes.Data.Count == 0)
                {
                    return (periodsRes, (PayrollPeriod?)null,
                        (ServiceResult<IReadOnlyList<AttendanceRecord>>?)null,
                        (ServiceResult<IReadOnlyList<AttendanceDraftBatchDto>>?)null,
                        (ServiceResult<AttendancePeriodSummaryDto>?)null,
                        (ServiceResult<IReadOnlyList<UploadedAttendanceFileDto>>?)null,
                        (ServiceResult<IReadOnlyList<AttendanceAdjustmentDto>>?)null);
                }

                PayrollPeriod activePeriod = requestedStart.HasValue
                    ? periodsRes.Data.FirstOrDefault(p => p.Start == requestedStart.Value) ?? periodsRes.Data[0]
                    : periodsRes.Data[0];

                var daily = await AppServices.LoadForActiveCompanyAsync((t, c) =>
                    AppServices.Attendance.ListDailyAttendanceAsync(t, c, activePeriod.Start, includeUnconfirmed: false, isActiveCompanyContext: true));
                var summary = await AppServices.LoadForActiveCompanyAsync((t, c) =>
                    AppServices.Attendance.GetAttendanceSummaryAsync(t, c, activePeriod.Start, isActiveCompanyContext: true));

                ServiceResult<IReadOnlyList<AttendanceDraftBatchDto>>? drafts = _activeTab == TabImportClean
                    ? await AppServices.LoadForActiveCompanyAsync((t, c) => AppServices.Attendance.ListDraftBatchesAsync(t, c))
                    : null;
                ServiceResult<IReadOnlyList<UploadedAttendanceFileDto>>? files = _activeTab == TabFilesAdj
                    ? await AppServices.LoadForActiveCompanyAsync((t, c) => AppServices.Attendance.ListUploadedFilesAsync(t, c))
                    : null;
                ServiceResult<IReadOnlyList<AttendanceAdjustmentDto>>? adj = _activeTab == TabFilesAdj
                    ? await AppServices.LoadForActiveCompanyAsync((t, c) => AppServices.Attendance.ListAdjustmentsAsync(t, c))
                    : null;

                return (periodsRes, (PayrollPeriod?)activePeriod, daily, drafts, summary, files, adj);
            },
            bundle =>
            {
                if (reqId != _requestId) return;

                // A failed reload keeps the records already on screen.
                if (_dailyRecords is not null && failures != DataChanges.LoadFailures)
                {
                    UpdateHeaderBadges();
                    return;
                }

                if (AppServices.HandleAuthorizationFailure(bundle.periodsRes, FindForm())
                    || bundle.periodsRes.Data is null
                    || bundle.periodsRes.Data.Count == 0
                    || bundle.Item2 is null)
                {
                    _periods = [];
                    _selectedPeriod = null;
                    _dailyRecords = [];
                    _periodPicker.SetItems(["No cutoffs"], "No cutoffs");
                    BindDailyGrid();
                    return;
                }

                _periods = bundle.periodsRes.Data;
                _selectedPeriod = bundle.Item2;
                _periodPicker.SetItems(_periods.Select(p => p.Label), _selectedPeriod.Label);

                if (bundle.Item3 is not null && !AppServices.HandleAuthorizationFailure(bundle.Item3, FindForm()) && bundle.Item3.Data is not null)
                {
                    _dailyRecords = bundle.Item3.Data;
                }
                else
                {
                    _dailyRecords ??= [];
                }
                _draftsLoaded = bundle.Item4 is not null;
                _filesLoaded = bundle.Item6 is not null;
                if (bundle.Item4 is { IsSuccess: true, Data: not null })
                {
                    _draftBatches = bundle.Item4.Data;
                    SyncActiveDraftSelection();
                }
                if (bundle.Item5 is { IsSuccess: true, Data: not null })
                {
                    _periodSummary = bundle.Item5.Data;
                }
                if (bundle.Item6 is { IsSuccess: true, Data: not null })
                {
                    _uploadedFiles = bundle.Item6.Data;
                }
                if (bundle.Item7 is { IsSuccess: true, Data: not null })
                {
                    _adjustments = bundle.Item7.Data;
                }

                UpdateHeaderBadges();
                BindDailyGrid();
                BindStagedGrid();
                BindSummaryGrid();
                BindFilesAndAdjustments();
            });
    }

    private void ReloadActivePeriodData()
    {
        if (_selectedPeriod is not { } period)
        {
            return;
        }

        int reqId = ++_requestId;
        _statusLabel.Text = "Loading...";

        ScreenLoader.Run(
            this,
            async () =>
            {
                var daily = await AppServices.LoadForActiveCompanyAsync((t, c) =>
                    AppServices.Attendance.ListDailyAttendanceAsync(t, c, period.Start, includeUnconfirmed: false, isActiveCompanyContext: true));
                var drafts = await AppServices.LoadForActiveCompanyAsync((t, c) =>
                    AppServices.Attendance.ListDraftBatchesAsync(t, c));
                var summary = await AppServices.LoadForActiveCompanyAsync((t, c) =>
                    AppServices.Attendance.GetAttendanceSummaryAsync(t, c, period.Start, isActiveCompanyContext: true));
                var files = await AppServices.LoadForActiveCompanyAsync((t, c) =>
                    AppServices.Attendance.ListUploadedFilesAsync(t, c));
                var adj = await AppServices.LoadForActiveCompanyAsync((t, c) =>
                    AppServices.Attendance.ListAdjustmentsAsync(t, c));

                return (daily, drafts, summary, files, adj);
            },
            bundle =>
            {
                if (reqId != _requestId) return;

                if (!AppServices.HandleAuthorizationFailure(bundle.Item1, FindForm()) && bundle.Item1.Data is not null)
                {
                    _dailyRecords = bundle.Item1.Data;
                }
                if (bundle.Item2.IsSuccess && bundle.Item2.Data is not null)
                {
                    _draftBatches = bundle.Item2.Data;
                    SyncActiveDraftSelection();
                }
                if (bundle.Item3.IsSuccess && bundle.Item3.Data is not null)
                {
                    _periodSummary = bundle.Item3.Data;
                }
                if (bundle.Item4.IsSuccess && bundle.Item4.Data is not null)
                {
                    _uploadedFiles = bundle.Item4.Data;
                }
                if (bundle.Item5.IsSuccess && bundle.Item5.Data is not null)
                {
                    _adjustments = bundle.Item5.Data;
                }

                UpdateHeaderBadges();
                BindDailyGrid();
                BindStagedGrid();
                BindSummaryGrid();
                BindFilesAndAdjustments();
            });
    }

    private void UpdateHeaderBadges()
    {
        int unconfirmed = _periodSummary?.TotalUnconfirmedDays ?? 0;
        int count = _dailyRecords?.Count ?? 0;
        _statusLabel.Text = $"{count} row(s)";

        SetTabLabel(TabImportClean, _draftBatches.Count > 0 ? $"{TabImportClean} ({_draftBatches.Count})" : TabImportClean);
        SetTabLabel(TabSummary, unconfirmed > 0 ? $"{TabSummary} ({unconfirmed}!)" : TabSummary);
    }

    private void SetTabLabel(string tabKey, string text)
    {
        if (_tabButtons.TryGetValue(tabKey, out AppButton? btn))
        {
            btn.Text = text;
            btn.Width = Math.Max(164, TextRenderer.MeasureText(text, btn.Font).Width + 36);
        }
    }

    // =========================================================================
    // Tab Builders
    // =========================================================================

    private (SearchInput, FilterDropdown, AntdUI.Table, EmptyState, PaginationBar) BuildDailyTab(out Panel panel)
    {
        panel = new Panel { BackColor = AppTheme.Colors.SurfaceWhite };

        var toolbar = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(0, 2, 0, 8), BackColor = AppTheme.Colors.SurfaceWhite };
        var search = new SearchInput { Dock = DockStyle.Fill, PlaceholderText = "Search employee name, code, remarks, or status..." };
        search.SearchTextChanged += (_, _) => { _dailyPage = 1; BindDailyGrid(); };

        var statusFilter = new FilterDropdown { Size = new Size(152, 40), Margin = new Padding(8, 0, 8, 0) };
        statusFilter.SetItems(["All", "Actual", "Projected", "Unconfirmed", "Early", "Late", "Half Day", "Absent", "Overtime Only"], "All");
        statusFilter.SelectedItemChanged += (_, _) => { _dailyPage = 1; BindDailyGrid(); };

        var btnRecord = UiKit.Button("Record Attendance", AppButtonVariant.CompactAction, OpenRecordAttendanceModalAsync);
        var btnProjected = UiKit.Button("Projected Days", AppButtonVariant.SecondaryOutline, OpenProjectedModal);
        var btnPostAdj = UiKit.Button("Post-Dist. Adjustment", AppButtonVariant.SecondaryOutline, () => OpenNewAdjustmentModal());

        var rightTools = UiKit.Row(statusFilter, btnRecord, btnProjected, btnPostAdj);
        rightTools.Dock = DockStyle.Right;
        toolbar.Controls.Add(search);
        toolbar.Controls.Add(rightTools);

        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        var grid = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 36);
        grid.Columns =
        [
            new AntdUI.Column("Name", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Date", "DATE", AntdUI.ColumnAlign.Center) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Am", "1ST TIMEZONE", AntdUI.ColumnAlign.Center) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Pm", "2ND TIMEZONE", AntdUI.ColumnAlign.Center) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("OtPunches", "OT IN / OUT", AntdUI.ColumnAlign.Center) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Late", "LATE", AntdUI.ColumnAlign.Center) { Width = "6%", Ellipsis = true },
            new AntdUI.Column("Ot", "OT", AntdUI.ColumnAlign.Center) { Width = "6%", Ellipsis = true },
            new AntdUI.Column("Ut", "UT", AntdUI.ColumnAlign.Center) { Width = "6%", Ellipsis = true },
            new AntdUI.Column("Remarks", "REMARKS", AntdUI.ColumnAlign.Left) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Action", "ACTION", AntdUI.ColumnAlign.Center) { Width = "6%" }
        ];
        grid.CellClick += (_, e) =>
        {
            if (e.Record is not DailyRow row) return;
            if (e.Column?.Key == "Action")
            {
                using var modal = new EditAttendanceModal(row.Source);
                if (modal.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    ReloadActivePeriodData();
                }
                return;
            }
            if (!row.Source.IsVirtualUnconfirmed)
            {
                using var details = new EmployeeAttendanceModal(
                    row.Source.Initials, row.Source.EmployeeName, row.Source.Company, row.Source.Role, row.Source.EmployeeId);
                details.ShowDialog(FindForm());
            }
        };

        var empty = new EmptyState
        {
            Title = "No attendance records",
            Description = "Upload a biometric Excel or CSV file, or adjust filters.",
            ActionText = string.Empty,
            Visible = false
        };
        empty.ActionClicked += (_, _) =>
        {
            search.Clear();
            statusFilter.SelectedItem = "All";
            _dailyPage = 1;
            BindDailyGrid();
        };
        gridHost.Controls.Add(grid);
        gridHost.Controls.Add(empty);

        var pagination = new PaginationBar { Dock = DockStyle.Bottom, Padding = new Padding(0, 6, 0, 0), TotalPages = 1, CurrentPage = 1 };
        pagination.PageChanged += (_, page) => { _dailyPage = page; BindDailyGrid(); };

        panel.Controls.Add(gridHost);
        panel.Controls.Add(toolbar);
        panel.Controls.Add(pagination);

        return (search, statusFilter, grid, empty, pagination);
    }

    private (FilterDropdown, RoundedPanel, Label, RoundedPanel, Label, Label, FilterDropdown, AppButton, AppButton, AppButton, AppButton, AntdUI.Table, EmptyState, PaginationBar)
        BuildImportCleanTab(out Panel panel)
    {
        panel = new Panel { BackColor = AppTheme.Colors.SurfaceWhite };

        var topRow = new Panel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(0, 2, 0, 6), BackColor = AppTheme.Colors.SurfaceWhite };
        var draftSelector = new FilterDropdown { Size = new Size(285, 40), Margin = new Padding(0, 0, 8, 0) };
        draftSelector.SetItems(["No active draft batches"], "No active draft batches");
        draftSelector.SelectedItemChanged += (_, label) =>
        {
            AttendanceDraftBatchDto? chosen = _draftBatches.FirstOrDefault(b => DraftLabel(b) == label);
            if (chosen is not null && chosen.AttendanceFileId != _activeDraft?.AttendanceFileId)
            {
                _activeDraft = chosen;
                _stagedPage = 1;
                BindStagedGrid();
            }
        };

        var stagedFilter = new FilterDropdown { Size = new Size(154, 40), Margin = new Padding(0, 0, 8, 0) };
        stagedFilter.SetItems(["All", "Errors", "Incomplete", "Conflicts", "Excluded"], "All");
        stagedFilter.SelectedItemChanged += (_, _) => { _stagedPage = 1; BindStagedGrid(); };

        var btnOverwriteAll = UiKit.Button("Overwrite All", AppButtonVariant.SecondaryOutline, () => BulkResolveConflictsAsync(AttendanceImportService.ConflictOverwrite));
        var btnKeepAll = UiKit.Button("Keep All", AppButtonVariant.SecondaryOutline, () => BulkResolveConflictsAsync(AttendanceImportService.ConflictKeep));
        var btnCancelDraft = UiKit.Button("Cancel Draft", AppButtonVariant.Danger, CancelActiveDraftAsync);
        var btnCommitDraft = UiKit.Button("Commit to Attendance", AppButtonVariant.CompactAction, CommitActiveDraftAsync);

        var leftControls = UiKit.Row(draftSelector, stagedFilter);
        leftControls.Dock = DockStyle.Left;
        var rightControls = UiKit.Row(btnOverwriteAll, btnKeepAll, btnCancelDraft, btnCommitDraft);
        rightControls.Dock = DockStyle.Right;
        topRow.Controls.Add(rightControls);
        topRow.Controls.Add(leftControls);

        var duplicateBanner = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 42,
            BackColor = Color.FromArgb(255, 247, 237),
            BorderColor = Color.FromArgb(245, 158, 11),
            BorderThickness = 1f,
            CornerRadius = 8,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(0, 0, 0, 6),
            Visible = false
        };
        var duplicateLabel = UiKit.Text(
            "Duplicate Override Active: this file matches a previously uploaded attendance batch.",
            AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            Color.FromArgb(180, 83, 9));
        duplicateBanner.Controls.Add(duplicateLabel);

        var skippedBanner = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            BackColor = AppTheme.Colors.SurfaceInput,
            BorderColor = AppTheme.Colors.PrimarySolid,
            BorderThickness = 1f,
            CornerRadius = 8,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(0, 0, 0, 6),
            Visible = false
        };
        var skippedLabel = UiKit.Text(
            string.Empty,
            AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            AppTheme.Colors.PrimaryDeep);
        skippedBanner.Controls.Add(skippedLabel);

        var statsLabel = new Label
        {
            Dock = DockStyle.Top,
            Height = 30,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
            UseCompatibleTextRendering = true
        };

        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        var grid = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 36);
        grid.Columns =
        [
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Date", "DATE", AntdUI.ColumnAlign.Center) { Width = "8%", Ellipsis = true },
            new AntdUI.Column("FirstTimezone", "1ST TIMEZONE", AntdUI.ColumnAlign.Center) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("SecondTimezone", "2ND TIMEZONE", AntdUI.ColumnAlign.Center) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Ot", "OT", AntdUI.ColumnAlign.Center) { Width = "8%", Ellipsis = true },
            new AntdUI.Column("Late", "LATE", AntdUI.ColumnAlign.Center) { Width = "6%", Ellipsis = true },
            new AntdUI.Column("Overtime", "OVERTIME", AntdUI.ColumnAlign.Center) { Width = "7%", Ellipsis = true },
            new AntdUI.Column("Undertime", "UNDERTIME", AntdUI.ColumnAlign.Center) { Width = "7%", Ellipsis = true },
            new AntdUI.Column("TotalPresent", "TOTAL PRESENT", AntdUI.ColumnAlign.Center) { Width = "8%", Ellipsis = true },
            new AntdUI.Column("TotalAbsent", "TOTAL ABSENT", AntdUI.ColumnAlign.Center) { Width = "8%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "8%" },
            new AntdUI.Column("Action", "CLEAN", AntdUI.ColumnAlign.Center) { Width = "5%" }
        ];
        grid.CellHover += (_, e) => HandleStagedCellHover(grid, e);
        grid.MouseLeave += (_, _) => DismissStagedTooltip();
        grid.CellClick += (_, e) =>
        {
            DismissStagedTooltip();
            if (e.Record is not StagedRow row || _activeDraft is null) return;
            if (e.Column?.Key == "Action")
            {
                using var modal = new StagedRowEditorModal(_activeDraft.AttendanceFileId, row.Source, _activeDraft.AvailableEmployees);
                if (modal.ShowDialog(FindForm()) == DialogResult.OK && modal.UpdatedBatch is not null)
                {
                    ReplaceActiveDraft(modal.UpdatedBatch);
                }
            }
        };

        var empty = new EmptyState
        {
            Title = "No draft imports pending",
            Description = "Click 'Import Attendance' in the top bar to upload and stage biometric or CSV attendance files.",
            ActionText = string.Empty,
            Visible = true
        };
        gridHost.Controls.Add(grid);
        gridHost.Controls.Add(empty);

        var pagination = new PaginationBar { Dock = DockStyle.Bottom, Padding = new Padding(0, 6, 0, 0), TotalPages = 1, CurrentPage = 1 };
        pagination.PageChanged += (_, page) => { _stagedPage = page; BindStagedGrid(); };

        panel.Controls.Add(gridHost);
        panel.Controls.Add(statsLabel);
        panel.Controls.Add(skippedBanner);
        panel.Controls.Add(duplicateBanner);
        panel.Controls.Add(topRow);
        panel.Controls.Add(pagination);

        return (draftSelector, duplicateBanner, duplicateLabel, skippedBanner, skippedLabel, statsLabel, stagedFilter,
            btnOverwriteAll, btnKeepAll, btnCancelDraft, btnCommitDraft, grid, empty, pagination);
    }

    private (RoundedPanel, Label, AppTextBox, AntdUI.Table, EmptyState) BuildSummaryTab(out Panel panel)
    {
        panel = new Panel { BackColor = AppTheme.Colors.SurfaceWhite };

        var banner = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            BackColor = Color.FromArgb(255, 247, 237),
            BorderColor = Color.FromArgb(245, 158, 11),
            BorderThickness = 1f,
            CornerRadius = 8,
            Padding = new Padding(14, 8, 14, 8),
            Visible = false
        };
        var bannerLabel = UiKit.Text(string.Empty, AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold), Color.FromArgb(180, 83, 9));
        banner.Controls.Add(bannerLabel);

        var searchHost = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(0, 4, 0, 6), BackColor = AppTheme.Colors.SurfaceWhite };
        var search = new AppTextBox
        {
            ShowLabel = false,
            Dock = DockStyle.Fill,
            Height = 40,
            BoxHeight = 40,
            PlaceholderText = "Filter employee summary by name or code..."
        };
        search.TextChanged += (_, _) => BindSummaryGrid();
        searchHost.Controls.Add(search);

        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        var grid = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 36);
        grid.Columns =
        [
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Scheduled", "SCHEDULED", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Actual", "ACTUAL DAYS", AntdUI.ColumnAlign.Center) { Width = "10%" },
            new AntdUI.Column("Projected", "PROJECTED", AntdUI.ColumnAlign.Center) { Width = "10%" },
            new AntdUI.Column("Absent", "ABSENCES", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Late", "LATE (MIN)", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Undertime", "UT (HR)", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Overtime", "OT (HR)", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Unconfirmed", "UNCONFIRMED", AntdUI.ColumnAlign.Center) { Width = "11%" }
        ];
        var empty = new EmptyState { Title = "No employee summary available", Description = "Active employees for this company will appear here.", ActionText = string.Empty, Visible = false };
        gridHost.Controls.Add(grid);
        gridHost.Controls.Add(empty);

        panel.Controls.Add(gridHost);
        panel.Controls.Add(searchHost);
        panel.Controls.Add(banner);

        return (banner, bannerLabel, search, grid, empty);
    }

    private (AntdUI.Table, EmptyState, AntdUI.Table, EmptyState) BuildFilesAdjustmentsTab(out Panel panel)
    {
        panel = new Panel { BackColor = AppTheme.Colors.SurfaceWhite };

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 48f));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 52f));

        // Card 1: Uploaded Attendance Files
        var filesCard = new SectionCard
        {
            Title = "Uploaded Attendance Files",
            Subtitle = "Uploaded biometric and CSV files kept for audit retrieval.",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 10)
        };
        var filesGrid = MctTableHelper.CreateTable(rowHeight: 36, headerHeight: 34);
        filesGrid.Columns =
        [
            new AntdUI.Column("FileName", "FILE NAME", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Period", "CUTOFF", AntdUI.ColumnAlign.Center) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Uploaded", "UPLOADED", AntdUI.ColumnAlign.Center) { Width = "14%", Ellipsis = true },
            new AntdUI.Column("Rows", "STAGED / SKIPPED", AntdUI.ColumnAlign.Center) { Width = "12%", Ellipsis = true },
            new AntdUI.Column("Sizes", "ORIG / STORED", AntdUI.ColumnAlign.Center) { Width = "13%", Ellipsis = true },
            new AntdUI.Column("Compression", "FORMAT", AntdUI.ColumnAlign.Center) { Width = "7%" },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "8%" },
            new AntdUI.Column("Action", "FILE", AntdUI.ColumnAlign.Center) { Width = "12%" }
        ];
        filesGrid.CellClick += async (_, e) =>
        {
            if (e.Record is FileHistoryRow row && e.Column?.Key == "Action" && row.Source.HasRetainedFile)
            {
                await DownloadRetainedFileAsync(row.Source);
            }
        };
        var filesEmpty = new EmptyState { Title = "No uploaded files yet", Description = "Uploaded biometric or CSV attendance files will appear here.", ActionText = string.Empty, Visible = false };
        filesCard.BodyHost.Controls.Add(filesGrid);
        filesCard.BodyHost.Controls.Add(filesEmpty);

        // Card 2: Post-Distribution Adjustments
        var adjCard = new SectionCard
        {
            Title = "Post-Distribution Attendance Adjustments",
            Subtitle = "Corrections for released cutoffs carried forward to the next open payroll.",
            Dock = DockStyle.Fill,
            Margin = new Padding(0)
        };
        adjCard.SetHeaderAction(UiKit.Button("+ New Adjustment", AppButtonVariant.CompactAction, () => OpenNewAdjustmentModal(), 32));

        var adjGrid = MctTableHelper.CreateTable(rowHeight: 36, headerHeight: 34);
        adjGrid.Columns =
        [
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Date", "DATE", AntdUI.ColumnAlign.Center) { Width = "10%" },
            new AntdUI.Column("Cutoff", "SOURCE CUTOFF", AntdUI.ColumnAlign.Center) { Width = "15%", Ellipsis = true },
            new AntdUI.Column("Comparison", "ORIG -> CORR", AntdUI.ColumnAlign.Center) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Delta", "PAY DELTA", AntdUI.ColumnAlign.Right) { Width = "10%" },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "10%" },
            new AntdUI.Column("Reason", "REASON", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Action", "ACTION", AntdUI.ColumnAlign.Center) { Width = "7%" }
        ];
        adjGrid.CellClick += async (_, e) =>
        {
            if (e.Record is AdjustmentRow row && e.Column?.Key == "Action" && row.Source.Status == "PENDING")
            {
                await VoidAdjustmentAsync(row.Source);
            }
        };
        var adjEmpty = new EmptyState { Title = "No post-distribution adjustments", Description = "Use '+ New Adjustment' to record pay deltas for Distributed payroll cutoffs.", ActionText = string.Empty, Visible = false };
        adjCard.BodyHost.Controls.Add(adjGrid);
        adjCard.BodyHost.Controls.Add(adjEmpty);

        split.Controls.Add(filesCard, 0, 0);
        split.Controls.Add(adjCard, 0, 1);
        panel.Controls.Add(split);

        return (filesGrid, filesEmpty, adjGrid, adjEmpty);
    }

    // =========================================================================
    // Actions
    // =========================================================================

    private void ShowImportMenu(Control anchor)
    {
        PopupMenuHelper.Show(
            anchor,
            new Point(0, anchor.Height + 4),
            ("Import Excel (.xls, .xlsx)", () => _ = UploadAttendanceFileAsync(
                "Excel Files (*.xls;*.xlsx)|*.xls;*.xlsx|All Attendance Files (*.xls;*.xlsx;*.csv)|*.xls;*.xlsx;*.csv",
                "Upload Biometric Excel Attendance File")),
            ("Import CSV (.csv)", () => _ = UploadAttendanceFileAsync(
                "CSV Files (*.csv)|*.csv|All Attendance Files (*.xls;*.xlsx;*.csv)|*.xls;*.xlsx;*.csv",
                "Upload CSV Attendance File")),
            ("Download CSV Template", DownloadCsvTemplate));
    }

    private async Task UploadAttendanceFileAsync(string? fileFilter = null, string? dialogTitle = null)
    {
        if (!AppSession.ActiveCompanyId.HasValue || _selectedPeriod is null)
        {
            UiKit.Warn(this, "Select an active company and payroll cutoff first.");
            return;
        }

        using var ofd = new OpenFileDialog
        {
            Title = dialogTitle ?? "Upload Biometric Excel or CSV Attendance File",
            Filter = fileFilter ?? "Attendance Files (*.xls;*.xlsx;*.csv)|*.xls;*.xlsx;*.csv|Excel Files (*.xls;*.xlsx)|*.xls;*.xlsx|CSV Files (*.csv)|*.csv"
        };
        if (ofd.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        DateOnly periodStart = _selectedPeriod.Start;
        var res = await AppServices.ForActiveCompanyAsync((token, company) =>
            AppServices.Attendance.UploadAndExtractAsync(token, company, periodStart, ofd.FileName, allowDuplicateOverride: false));

        if (!res.IsSuccess && res.ErrorCode == ServiceErrorCode.DuplicateFileDetected)
        {
            DuplicateFileInfo? dup = res.Data?.DuplicateInfo;
            string detail = dup is null
                ? res.Message
                : $"An identical file was already uploaded as '{dup.FileName}' ({dup.Status}) on {dup.UploadedAt.ToLocalTime():MMM d, yyyy h:mm tt}.\n\nDo you want to override duplicate detection and stage this upload anyway?";

            if (!ConfirmModal.Show(this, "Duplicate Attendance File Detected", detail, "Upload Anyway", isDestructive: true))
            {
                return;
            }

            res = await AppServices.ForActiveCompanyAsync((token, company) =>
                AppServices.Attendance.UploadAndExtractAsync(token, company, periodStart, ofd.FileName, allowDuplicateOverride: true));
        }

        if (AppServices.HandleAuthorizationFailure(res, FindForm()) || res.Data is null)
        {
            return;
        }

        _activeDraft = res.Data;
        _stagedPage = 1;
        SelectTab(TabImportClean);
        ReloadActivePeriodData();
    }

    private async Task BulkResolveConflictsAsync(string resolution)
    {
        if (_activeDraft is null) return;
        var res = await AppServices.ForActiveCompanyAsync((token, company) =>
            AppServices.Attendance.ApplyBatchConflictResolutionAsync(token, company, _activeDraft.AttendanceFileId, resolution));
        if (AppServices.HandleAuthorizationFailure(res, FindForm()) || res.Data is null)
        {
            return;
        }
        ReplaceActiveDraft(res.Data);
    }

    private async Task CommitActiveDraftAsync()
    {
        if (_activeDraft is null || !_activeDraft.CanCommit) return;

        long fileId = _activeDraft.AttendanceFileId;
        var res = await AppServices.ForActiveCompanyAsync((token, company) =>
            AppServices.Attendance.CommitDraftBatchAsync(token, company, fileId, confirmReopenApproved: false));

        if (!res.IsSuccess && res.ErrorCode == ServiceErrorCode.ApprovedCutoffConfirmationRequired)
        {
            if (!ConfirmModal.Show(
                this,
                "Reopen Approved Payroll?",
                res.Message + "\n\nConfirming will reopen the payroll to FOR REVIEW and remove scheduled deduction entries until re-approved.",
                "Reopen and Commit",
                isDestructive: true))
            {
                return;
            }

            res = await AppServices.ForActiveCompanyAsync((token, company) =>
                AppServices.Attendance.CommitDraftBatchAsync(token, company, fileId, confirmReopenApproved: true));
        }

        if (AppServices.HandleAuthorizationFailure(res, FindForm()) || res.Data is null)
        {
            return;
        }

        CommitBatchSummary s = res.Data;
        string reopenedNote = s.ReopenedPeriods.Count > 0
            ? $"\nReopened Approved cutoff(s): {string.Join(", ", s.ReopenedPeriods)}"
            : string.Empty;
        UiKit.Info(
            this,
            $"Committed {s.CommittedCount} row(s), kept {s.KeptCount} existing row(s), reconciled {s.ReconciledCount} projected row(s).{reopenedNote}",
            "Batch Committed");

        _activeDraft = null;
        SelectTab(TabDaily);
        ReloadActivePeriodData();
    }

    private async Task CancelActiveDraftAsync()
    {
        if (_activeDraft is null) return;
        if (!ConfirmModal.Show(
            this,
            "Cancel Draft Import?",
            $"Cancel draft batch '{_activeDraft.FileName}' and prune its {_activeDraft.ExtractedRowCount} staging row(s)? The retained original file remains available in Files history.",
            "Cancel Draft",
            isDestructive: true))
        {
            return;
        }

        long fileId = _activeDraft.AttendanceFileId;
        var res = await AppServices.ForActiveCompanyAsync((token, company) =>
            AppServices.Attendance.CancelDraftBatchAsync(token, company, fileId));
        if (AppServices.HandleAuthorizationFailure(res, FindForm()))
        {
            return;
        }

        _activeDraft = null;
        ReloadActivePeriodData();
    }

    private async Task OpenRecordAttendanceModalAsync()
    {
        if (!AppSession.ActiveCompanyId.HasValue || _selectedPeriod is null)
        {
            UiKit.Warn(this, "Select an active company and payroll cutoff first.");
            return;
        }

        var empResult = await AppServices.ForActiveCompanyAsync((token, company) =>
            AppServices.Employees.ListAsync(token, companyIdFilter: company, isActiveCompanyContext: true));
        if (AppServices.HandleAuthorizationFailure(empResult, FindForm()) || empResult.Data is null)
        {
            return;
        }

        List<StagedEmployeeOption> activeEmployees = empResult.Data
            .Where(e => string.Equals(e.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.EmployeeName, StringComparer.OrdinalIgnoreCase)
            .Select(e => new StagedEmployeeOption(e.EmployeeId, e.EmployeeCode, e.EmployeeName))
            .ToList();

        if (activeEmployees.Count == 0)
        {
            UiKit.Warn(this, "No active employees are assigned to the active company.");
            return;
        }

        using var modal = new RecordAttendanceModal(_selectedPeriod, activeEmployees, _dailyRecords ?? []);
        if (modal.ShowDialog(FindForm()) == DialogResult.OK)
        {
            ReloadActivePeriodData();
        }
    }

    private void OpenProjectedModal()
    {
        if (_selectedPeriod is null) return;
        List<StagedEmployeeOption> emps = (_periodSummary?.Employees ?? [])
            .Select(e => new StagedEmployeeOption(e.EmployeeId, e.EmployeeCode, e.EmployeeName))
            .ToList();
        if (emps.Count == 0)
        {
            UiKit.Warn(this, "No active employees are available for projected attendance.");
            return;
        }

        using var modal = new ProjectedAttendanceModal(_selectedPeriod, emps);
        if (modal.ShowDialog(FindForm()) == DialogResult.OK && modal.ResultSummary is { } summary)
        {
            UiKit.Info(
                this,
                $"Updated {summary.UpdatedCount} projected entry(ies). Skipped {summary.SkippedNonWorkingCount} non-working day(s) and {summary.SkippedActualCount} actual attendance row(s).",
                "Projected Attendance Updated");
            ReloadActivePeriodData();
        }
    }

    private void OpenNewAdjustmentModal(long? preselectEmpId = null, DateOnly? preselectDate = null)
    {
        if (_periods.Count == 0)
        {
            UiKit.Warn(this, "No payroll cutoffs available.");
            return;
        }

        List<StagedEmployeeOption> emps = (_periodSummary?.Employees ?? [])
            .Select(e => new StagedEmployeeOption(e.EmployeeId, e.EmployeeCode, e.EmployeeName))
            .ToList();
        if (emps.Count == 0)
        {
            UiKit.Warn(this, "No employees available.");
            return;
        }

        using var modal = new PostDistributionAdjustmentModal(_periods, emps, _selectedPeriod?.Start, preselectEmpId, preselectDate);
        if (modal.ShowDialog(FindForm()) == DialogResult.OK)
        {
            SelectTab(TabFilesAdj);
            ReloadActivePeriodData();
        }
    }

    private async Task DownloadRetainedFileAsync(UploadedAttendanceFileDto file)
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Save Original Uploaded Attendance File",
            FileName = file.FileName,
            Filter = "All Files (*.*)|*.*"
        };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var res = await AppServices.ForActiveCompanyAsync((token, company) =>
            AppServices.Attendance.DownloadOriginalFileAsync(token, company, file.AttendanceFileId, sfd.FileName));
        if (AppServices.HandleAuthorizationFailure(res, FindForm()))
        {
            return;
        }

        UiKit.Info(this, $"Original attendance file saved to:\n{sfd.FileName}", "Download Complete");
    }

    private async Task VoidAdjustmentAsync(AttendanceAdjustmentDto adj)
    {
        using var prompt = new VoidAdjustmentReasonModal(adj);
        if (prompt.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var res = await AppServices.ForActiveCompanyAsync((token, company) =>
            AppServices.Attendance.VoidAdjustmentAsync(token, company, adj.AdjustmentId, prompt.VoidReason));
        if (AppServices.HandleAuthorizationFailure(res, FindForm()))
        {
            return;
        }

        ReloadActivePeriodData();
    }

    private void DownloadCsvTemplate()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Save Biometrics Attendance CSV Template",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"attendance_template_{DateTime.Today:yyyyMMdd}.csv"
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, TabularAttendanceFileParser.GenerateSampleCsvTemplate());
        UiKit.Info(this, $"Sample attendance CSV template saved to:\n{dialog.FileName}", "Template Saved");
    }

    // =========================================================================
    // Data Binding
    // =========================================================================

    private void BindDailyGrid()
    {
        if (_dailyRecords is null)
        {
            _dailyGrid.Visible = false;
            _dailyEmpty.Visible = true;
            _dailyEmpty.Title = ScreenLoader.LoadingText;
            _dailyEmpty.Description = string.Empty;
            _dailyEmpty.ActionText = string.Empty;
            _dailyPagination.SetPageInfo(0, 0, 1, 1);
            return;
        }

        string q = _dailySearch.Text.Trim();
        string sf = _dailyStatusFilter.SelectedItem ?? "All";

        IEnumerable<AttendanceRecord> query = _dailyRecords;
        if (!string.IsNullOrEmpty(q))
        {
            query = query.Where(r =>
                r.EmployeeName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeId.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Location.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Status.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        if (!sf.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            query = sf.ToLowerInvariant() switch
            {
                "projected" => query.Where(r => r.IsProjected),
                "actual" => query.Where(r => !r.IsProjected && !r.IsVirtualUnconfirmed),
                "unconfirmed" => query.Where(r => r.IsUnconfirmed),
                _ => query.Where(r => r.Status.Equals(sf, StringComparison.OrdinalIgnoreCase))
            };
        }

        List<AttendanceRecord> filtered = query.ToList();
        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)DailyPageSize));
        _dailyPage = Math.Clamp(_dailyPage, 1, totalPages);
        List<AttendanceRecord> page = filtered.Skip((_dailyPage - 1) * DailyPageSize).Take(DailyPageSize).ToList();

        bool hasRows = page.Count > 0;
        _dailyGrid.DataSource = hasRows
            ? page.Select(rec => new DailyRow
            {
                Source = rec,
                Name = $"{rec.EmployeeName} ({rec.EmployeeId})",
                Date = rec.FormattedDate,
                Am = rec.ClockWindowAm,
                Pm = rec.ClockWindowPm,
                OtPunches = rec.ClockWindowOt,
                Late = FormatLateMinutes(rec.LateMinutes),
                Ot = rec.OvertimeDisplay,
                Ut = rec.UndertimeDisplay,
                Remarks = rec.Location,
                Status = MctTableHelper.CreateStatusTag(rec.IsProjected ? "Projected" : rec.Status),
                Action = new AntdUI.CellLink("adjust", "Adjust")
            }).ToList()
            : null;

        _dailyGrid.Visible = hasRows;
        _dailyEmpty.Visible = !hasRows;
        if (_dailyRecords.Count == 0)
        {
            _dailyEmpty.Title = "No attendance records yet";
            _dailyEmpty.Description = "Click 'Import Attendance' or 'Record Attendance' to add entries for this cutoff.";
            _dailyEmpty.ActionText = string.Empty;
        }
        else
        {
            _dailyEmpty.Title = "No matching attendance records";
            _dailyEmpty.Description = "Adjust your search text or status filter to view saved attendance records.";
            _dailyEmpty.ActionText = "Reset filters";
        }
        _dailyPagination.SetPageInfo(page.Count, filtered.Count, _dailyPage, totalPages);
    }

    private void SyncActiveDraftSelection()
    {
        if (_draftBatches.Count == 0)
        {
            _activeDraft = null;
            _draftSelector.SetItems(["No active draft batches"], "No active draft batches");
            return;
        }

        _activeDraft = _activeDraft is not null
            ? _draftBatches.FirstOrDefault(b => b.AttendanceFileId == _activeDraft.AttendanceFileId) ?? _draftBatches[0]
            : _draftBatches[0];
        _draftSelector.SetItems(_draftBatches.Select(DraftLabel), DraftLabel(_activeDraft));
    }

    private void ReplaceActiveDraft(AttendanceDraftBatchDto updated)
    {
        _draftBatches = _draftBatches
            .Select(b => b.AttendanceFileId == updated.AttendanceFileId ? updated : b)
            .ToList();
        _activeDraft = updated;
        UpdateHeaderBadges();
        BindStagedGrid();
    }

    private void BindStagedGrid()
    {
        DismissStagedTooltip();

        bool hasDraft = _activeDraft is not null;
        _btnOverwriteAll.Enabled = hasDraft && _activeDraft!.WarningConflictCount > 0;
        _btnKeepAll.Enabled = hasDraft && _activeDraft!.WarningConflictCount > 0;
        _btnCancelDraft.Enabled = hasDraft;
        _btnCommitDraft.Enabled = hasDraft && _activeDraft!.CanCommit;

        if (_activeDraft is null)
        {
            _duplicateBanner.Visible = false;
            _skippedBanner.Visible = false;
            _draftStatsLabel.Text = "No draft batch selected.";
            _stagedGrid.Visible = false;
            _stagedEmpty.Visible = true;
            _stagedPagination.SetPageInfo(0, 0, 1, 1);
            return;
        }

        _duplicateBanner.Visible = _activeDraft.DuplicateOverride;
        _skippedBanner.Visible = _activeDraft.SkippedRowCount > 0;
        if (_activeDraft.SkippedRowCount > 0)
        {
            _skippedBannerLabel.Text =
                $"Skipped {_activeDraft.SkippedRowCount} row(s) not matching an active employee in {AppSession.ActiveCompanyName ?? "the active company"}.";
        }
        _draftStatsLabel.Text =
            $"Valid: {_activeDraft.ValidCount}  ·  Errors: {_activeDraft.ErrorCount}  ·  Incomplete: {_activeDraft.WarningIncompleteCount}  ·  Conflicts: {_activeDraft.WarningConflictCount} ({_activeDraft.UnresolvedConflictCount} unresolved)  ·  Excluded: {_activeDraft.ExcludedCount}";

        string filter = _stagedFilter.SelectedItem ?? "All";
        IEnumerable<StagedAttendanceRowDto> rows = _activeDraft.Rows;
        rows = filter switch
        {
            "Errors" => rows.Where(r => !r.IsExcluded && r.Status == AttendanceImportService.RowStatusError),
            "Incomplete" => rows.Where(r => !r.IsExcluded && r.Status == AttendanceImportService.RowStatusWarningIncomplete),
            "Conflicts" => rows.Where(r => !r.IsExcluded && r.Status == AttendanceImportService.RowStatusWarningConflict),
            "Excluded" => rows.Where(r => r.IsExcluded),
            _ => rows
        };

        List<StagedAttendanceRowDto> filtered = rows.ToList();
        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)StagedPageSize));
        _stagedPage = Math.Clamp(_stagedPage, 1, totalPages);
        List<StagedAttendanceRowDto> page = filtered.Skip((_stagedPage - 1) * StagedPageSize).Take(StagedPageSize).ToList();

        bool hasRows = page.Count > 0;
        _stagedGrid.DataSource = hasRows
            ? page.Select(r => new StagedRow
            {
                Source = r,
                Employee = r.MatchedEmployeeName is not null
                    ? $"{r.MatchedEmployeeName} ({r.MatchedEmployeeCode})"
                    : $"{r.RawEmployeeName ?? "Unknown"} ({r.EmployeeCode ?? "-"})",
                Date = r.AttendanceDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-",
                FirstTimezone = FormatTimePair(r.AmIn, r.AmOut),
                SecondTimezone = FormatTimePair(r.PmIn, r.PmOut),
                Ot = FormatTimePair(r.OtIn, r.OtOut),
                Late = FormatLateMinutes(r.LateMinutes),
                Overtime = FormatCompactHours(r.OvertimeHours),
                Undertime = FormatCompactHours(r.UndertimeHours),
                TotalPresent = r.MatchedEmployeeId.HasValue
                    ? r.TotalPresent.ToString("0.##", CultureInfo.InvariantCulture)
                    : "-",
                TotalAbsent = r.MatchedEmployeeId.HasValue
                    ? r.TotalAbsent.ToString("0.##", CultureInfo.InvariantCulture)
                    : "-",
                Status = MctTableHelper.CreateStatusTag(FormatStagedStatusLabel(r)),
                Action = new AntdUI.CellLink("edit", "Edit")
            }).ToList()
            : null;

        _stagedGrid.Visible = hasRows;
        _stagedEmpty.Visible = !hasRows;
        _stagedPagination.SetPageInfo(page.Count, filtered.Count, _stagedPage, totalPages);
    }

    private void HandleStagedCellHover(AntdUI.Table grid, AntdUI.TableHoverEventArgs e)
    {
        if (e.Record is not StagedRow row || e.Rect is not { } rect)
        {
            DismissStagedTooltip();
            return;
        }

        string? tip = !string.IsNullOrWhiteSpace(row.Source.ErrorMessage)
            ? row.Source.ErrorMessage
            : (row.Source.Status == AttendanceImportService.RowStatusValid && !string.IsNullOrWhiteSpace(row.Source.Remarks)
                ? row.Source.Remarks
                : null);

        if (string.IsNullOrWhiteSpace(tip))
        {
            DismissStagedTooltip();
            return;
        }

        if (_stagedHoverImportId == row.Source.ImportId && _stagedHoverTooltip is { IsDisposed: false })
        {
            return;
        }

        DismissStagedTooltip();
        _stagedHoverImportId = row.Source.ImportId;
        _stagedHoverTooltip = AntdUI.Tooltip.open(grid, tip, rect, AntdUI.TAlign.Top);
    }

    private void DismissStagedTooltip()
    {
        _stagedHoverImportId = null;
        if (_stagedHoverTooltip is { IsDisposed: false })
        {
            _stagedHoverTooltip.Close();
        }
        _stagedHoverTooltip = null;
    }

    private static string FormatStagedStatusLabel(StagedAttendanceRowDto r)
    {
        if (r.IsExcluded || r.Status == AttendanceImportService.RowStatusExcluded)
        {
            return "Excluded";
        }
        if (r.Status == AttendanceImportService.RowStatusError)
        {
            return "Error";
        }
        if (r.Status == AttendanceImportService.RowStatusWarningIncomplete)
        {
            return "Incomplete";
        }
        if (r.Status == AttendanceImportService.RowStatusWarningConflict)
        {
            return r.ConflictResolution switch
            {
                AttendanceImportService.ConflictOverwrite => "Overwrite",
                AttendanceImportService.ConflictKeep => "Keep",
                AttendanceImportService.ConflictReconcileProjected => "Reconcile",
                _ => "Conflict"
            };
        }
        return "Valid";
    }

    private static string FormatLateMinutes(int? minutes) =>
        minutes is > 0 ? $"{minutes.Value}m" : "-";

    private static string FormatCompactHours(decimal? hours) =>
        hours is > 0m ? $"{hours.Value:0.##}h" : "-";

    private void BindSummaryGrid()
    {
        int totalUnconfirmed = _periodSummary?.TotalUnconfirmedDays ?? 0;
        _unconfirmedBanner.Visible = totalUnconfirmed > 0;
        _unconfirmedBannerLabel.Text =
            $"Warning: {totalUnconfirmed} unconfirmed working day(s) remain in {_periodSummary?.PeriodLabel ?? "this cutoff"}. Release Payslips is blocked until all working days are confirmed or projected.";

        string q = _summarySearch.Text.Trim();
        List<AttendanceEmployeeSummaryRow> rows = (_periodSummary?.Employees ?? [])
            .Where(e => string.IsNullOrEmpty(q)
                || e.EmployeeName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.EmployeeCode.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();

        bool hasRows = rows.Count > 0;
        _summaryGrid.DataSource = hasRows
            ? rows.Select(r => new SummaryRow
            {
                Employee = $"{r.EmployeeName} ({r.EmployeeCode})",
                Scheduled = r.ScheduledWorkingDays.ToString(CultureInfo.InvariantCulture),
                Actual = r.ActualDaysWorked.ToString("0.##", CultureInfo.InvariantCulture),
                Projected = r.ProjectedDaysWorked.ToString("0.##", CultureInfo.InvariantCulture),
                Absent = r.AbsentDays.ToString(CultureInfo.InvariantCulture),
                Late = r.LateMinutes.ToString(CultureInfo.InvariantCulture),
                Undertime = r.UndertimeHours.ToString("0.##", CultureInfo.InvariantCulture),
                Overtime = r.OvertimeHours.ToString("0.##", CultureInfo.InvariantCulture),
                Unconfirmed = new AntdUI.CellTag(
                    r.UnconfirmedDays.ToString(CultureInfo.InvariantCulture),
                    r.UnconfirmedDays > 0 ? AntdUI.TTypeMini.Warn : AntdUI.TTypeMini.Success)
            }).ToList()
            : null;

        _summaryGrid.Visible = hasRows;
        _summaryEmpty.Visible = !hasRows;
    }

    private void BindFilesAndAdjustments()
    {
        _filesGrid.DataSource = _uploadedFiles.Count > 0
            ? _uploadedFiles.Select(f => new FileHistoryRow
            {
                Source = f,
                FileName = f.DuplicateOverride ? $"{f.FileName} (Override)" : f.FileName,
                Period = f.PeriodLabel,
                Uploaded = f.UploadedAt.ToLocalTime().ToString("MMM d, yyyy HH:mm", CultureInfo.InvariantCulture),
                Rows = $"{f.ExtractedRowCount} / {f.SkippedRowCount}",
                Sizes = $"{FormatBytes(f.OriginalSizeBytes)} / {FormatBytes(f.StoredSizeBytes)}",
                Compression = f.Compression,
                Status = MctTableHelper.CreateStatusTag(f.Status),
                Action = f.HasRetainedFile
                    ? new AntdUI.CellLink("download", "Download Original")
                    : new AntdUI.CellText("No retained file")
            }).ToList()
            : null;
        _filesGrid.Visible = _uploadedFiles.Count > 0;
        _filesEmpty.Visible = _uploadedFiles.Count == 0;

        _adjustmentsGrid.DataSource = _adjustments.Count > 0
            ? _adjustments.Select(a => new AdjustmentRow
            {
                Source = a,
                Employee = $"{a.EmployeeName} ({a.EmployeeCode})",
                Date = UiKit.Date(a.AttendanceDate),
                Cutoff = a.SourcePeriodLabel,
                Comparison = $"{a.OriginalDaysWorked:0.##}d/{a.OriginalOvertimeHours:0.##}h -> {a.CorrectedDaysWorked:0.##}d/{a.CorrectedOvertimeHours:0.##}h",
                Delta = (a.Amount > 0 ? "+" : string.Empty) + UiKit.Peso(a.Amount),
                Status = MctTableHelper.CreateStatusTag(a.Status),
                Reason = a.Status == "CANCELLED" && !string.IsNullOrWhiteSpace(a.VoidReason)
                    ? $"{a.Reason} (Voided: {a.VoidReason})"
                    : a.Reason,
                Action = a.Status == "PENDING"
                    ? new AntdUI.CellLink("void", "Void")
                    : new AntdUI.CellText("-")
            }).ToList()
            : null;
        _adjustmentsGrid.Visible = _adjustments.Count > 0;
        _adjustmentsEmpty.Visible = _adjustments.Count == 0;
    }

    private static string DraftLabel(AttendanceDraftBatchDto b) =>
        $"{b.FileName} ({b.PeriodLabel})";

    private static string FormatTimePair(TimeOnly? a, TimeOnly? b)
    {
        if (a is null && b is null) return "-";
        string s = a?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "--";
        string e = b?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "--";
        return $"{s}-{e}";
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "-";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.00} MB";
    }
}
