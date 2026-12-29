using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Payslip Management page. "This Cutoff" previews, downloads, prints, and releases one payroll; "History" searches all of them.
/// </summary>
public class PayslipManagementControl : UserControl, IRefreshablePage
{
    public const string CutoffTab = "This Cutoff";
    public const string HistoryTab = "History";
    private const int PageSize = 5;

    private sealed class PayslipTableRow
    {
        public required Payslip Source { get; init; }
        public required HashSet<long> Ticked { get; init; }
        public required Action TicksChanged { get; init; }

        /// <summary>The table sets this when the row's box is clicked.</summary>
        public bool Select
        {
            get => Ticked.Contains(Source.DetailId);
            set
            {
                if (value ? Ticked.Add(Source.DetailId) : Ticked.Remove(Source.DetailId))
                {
                    TicksChanged();
                }
            }
        }
        public required string PayslipId { get; init; }
        public required string Employee { get; init; }
        public required AntdUI.CellText NetPay { get; init; }
        public required AntdUI.CellTag Status { get; init; }
    }

    private readonly PayslipActions _actions;
    private readonly Dictionary<string, (AppButton Button, Control Page)> _tabs = [];
    private readonly PayslipHistoryControl _history;
    private readonly PayrollPeriodLoader _payroll;
    private readonly SearchInput _searchInput;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private readonly StatCard _cardTotal;
    private readonly StatCard _cardNet;
    private readonly StatCard _cardStatus;
    private readonly StatCard _cardPayday;
    private readonly PayslipPreview _preview;
    private readonly AppButton _btnRelease;
    private readonly AppButton _btnExport;
    private readonly AppButton _btnDownloadSelected;
    private readonly AppButton _btnPrintSelected;
    private readonly AntdUI.Checkbox _selectAll;

    /// <summary>Ticked payslips by their database ID, so ticks survive paging, searching, and a refresh.</summary>
    private readonly HashSet<long> _ticked = [];
    private List<Payslip> _slips = [];
    private int _currentPage = 1;
    private long? _focusedId;
    private bool _updatingSelectAll;

    public Task RefreshDataAsync() => Task.WhenAll(_payroll.RefreshAsync(), _history.RefreshAsync());

    public PayslipManagementControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);
        _actions = new PayslipActions(this);
        _actions.BusyChanged += UpdateButtons;

        _payroll = new PayrollPeriodLoader(this, ShowSheet);
        _payroll.Picker.Margin = new Padding(0);
        _btnRelease = UiKit.Button("Release Payslips", AppButtonVariant.CompactAction, ReleaseAsync);
        _btnExport = UiKit.PlainButton("Export Summary", AppButtonVariant.SecondaryOutline);
        _btnExport.Click += (_, _) => _ = _actions.ExportSummaryAsync(_ticked.Count > 0 ? TickedSlips() : GetFiltered());
        _btnDownloadSelected = UiKit.PlainButton("Download Selected", AppButtonVariant.SecondaryOutline);
        _btnDownloadSelected.Click += (_, _) => _ = _actions.DownloadAllAsync(TickedSlips());
        _btnPrintSelected = UiKit.PlainButton("Print Selected", AppButtonVariant.SecondaryOutline);
        _btnPrintSelected.Click += (_, _) => _ = _actions.PrintAsync(TickedSlips());
        _btnPrintSelected.Margin = new Padding(0);

        // Apart from the table, because the table's own header box also reacts when a single row is ticked.
        _selectAll = new AntdUI.Checkbox
        {
            Text = "Select all",
            Size = new Size(116, 36),
            Margin = new Padding(0, 0, 6, 0),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            AccessibleName = "Select all search results"
        };
        _selectAll.CheckedChanged += (_, e) =>
        {
            if (!_updatingSelectAll)
            {
                TickSearchResults(e.Value);
            }
        };

        _cardTotal = new StatCard { Title = "Total Payslips", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardNet = new StatCard { Title = "Total Net Pay", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardStatus = new StatCard { Title = "Status", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimaryDeep };
        _cardPayday = new StatCard { Title = "Payday", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.PrimarySolid };

        _searchInput = new SearchInput { Dock = DockStyle.Fill, PlaceholderText = "Search employee name, ID, or payslip ID..." };
        _searchInput.SearchTextChanged += (_, _) => { _currentPage = 1; BindRows(); };

        _grid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.ColumnCheck("Select", string.Empty) { Width = "8%" },
            new AntdUI.Column("PayslipId", "ID", AntdUI.ColumnAlign.Left) { Width = "27%", Ellipsis = true },
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Width = "31%", Ellipsis = true },
            new AntdUI.Column("NetPay", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "15%" }
        ];
        _grid.CellClick += (_, e) =>
        {
            if (e.Record is PayslipTableRow row)
            {
                Focus(row.Source);
            }
        };
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is PayslipTableRow row)
            {
                Payslip s = row.Source;
                RowSummaryModal.Show(
                    FindForm(),
                    "Payslip Summary",
                    s.Period.Label,
                    ("Payslip ID", row.PayslipId),
                    ("Employee", row.Employee),
                    ("Gross Pay", UiKit.Peso(s.Pay.GrossPay)),
                    ("Total Deductions", UiKit.Peso(s.Pay.TotalDeductions)),
                    ("Net Pay", UiKit.Peso(s.Pay.NetPay)),
                    ("Status", s.Status));
            }
        };

        _emptyState = new EmptyState { ActionText = string.Empty, Visible = false };
        _pagination = new PaginationBar
        {
            Dock = DockStyle.Fill
        };
        _pagination.PageChanged += (_, page) => { _currentPage = page; BindRows(); };
        _preview = new PayslipPreview(_actions);

        var cutoff = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        Panel split = Split(_grid, _emptyState, _preview, tableShare: 62f);
        PageLayout.Fill(
            cutoff,
            null,
            [_cardTotal, _cardNet, _cardStatus, _cardPayday],
            _searchInput,
            _pagination,
            split);

        // The search and page buttons sit above the table only, so the preview keeps the full height.
        FlowLayoutPanel actions = UiKit.Row(_btnExport, _btnRelease);
        actions.Dock = DockStyle.Right;
        actions.Padding = new Padding(10, 2, 0, 0);
        Control toolbar = _searchInput.Parent!;
        toolbar.Padding = new Padding(0, 4, 0, 10);
        toolbar.Controls.Add(actions);
        _grid.Parent!.Controls.Add(toolbar);

        // The buttons stay when a search finds nothing, since they also act on ticked payslips it hides.
        FlowLayoutPanel selection = UiKit.Row(_selectAll, _btnDownloadSelected, _btnPrintSelected);
        selection.Dock = DockStyle.Left;
        selection.Padding = new Padding(0, 4, 14, 0);
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 4, AppTheme.Spacing.PagePadding, 0)
        };
        footer.Controls.Add(_pagination);
        footer.Controls.Add(selection);
        cutoff.Controls.Add(footer);

        _history = new PayslipHistoryControl(_actions) { Visible = false };
        AddTab(CutoffTab, cutoff);
        AddTab(HistoryTab, _history);
        Controls.Add(cutoff);
        Controls.Add(_history);
        Controls.Add(UiKit.ActionBar(
            UiKit.Row(_tabs[CutoffTab].Button, _tabs[HistoryTab].Button, _payroll.Picker),
            FilterDropdown.CreateSupervisorCompanyFilter(this)));
        SelectTab(CutoffTab);
        ShowSheet();
        _payroll.Start();
    }

    private void AddTab(string label, Control page) =>
        _tabs[label] = (UiKit.Button(label, AppButtonVariant.SecondaryOutline, () => SelectTab(label)), page);

    public void SelectTab(string label)
    {
        foreach (var (key, (button, page)) in _tabs)
        {
            button.Variant = key == label ? AppButtonVariant.CompactAction : AppButtonVariant.SecondaryOutline;
            button.Height = 36;
            page.Visible = key == label;
        }
        _payroll.Picker.Visible = label == CutoffTab;
        if (label == HistoryTab)
        {
            _ = _history.OpenAsync();
        }
    }

    /// <summary>A table, or the reason it is empty, beside the payslip preview.</summary>
    internal static Panel Split(AntdUI.Table grid, EmptyState emptyState, PayslipPreview preview, float tableShare)
    {
        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite, Margin = new Padding(0) };
        gridHost.Controls.Add(grid);
        gridHost.Controls.Add(emptyState);
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = AppTheme.Colors.SurfaceWhite };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, tableShare));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f - tableShare));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        split.Controls.Add(gridHost, 0, 0);
        split.Controls.Add(preview, 1, 0);
        return split;
    }

    private void ShowSheet()
    {
        PayrollSheet? sheet = _payroll.Sheet;
        _slips = Payslip.AllOf(sheet);
        // Another cutoff has other payslips, so its ticks go away here.
        _ticked.IntersectWith(_slips.Select(s => s.DetailId));
        _currentPage = 1;

        _cardTotal.Value = _slips.Count.ToString();
        _cardTotal.Subtext = sheet?.Period.Label ?? string.Empty;
        _cardNet.Value = UiKit.Peso(_slips.Sum(s => s.Pay.NetPay));
        _cardNet.Subtext = "For this cutoff";
        (_cardStatus.Value, _cardStatus.Subtext) = sheet?.State switch
        {
            PayrollState.Approved => ("Draft", "Approved, not released yet"),
            PayrollState.Released => ("Released", "Can no longer change"),
            PayrollState.Open => ("Not Ready", "Approve the payroll first"),
            _ => ("-", string.Empty)
        };
        _cardPayday.Value = sheet?.Period.PayDate.ToString("MMM d") ?? "-";
        _cardPayday.Subtext = sheet?.Period.PayDate.Year.ToString() ?? string.Empty;
        _btnRelease.Visible = sheet?.State == PayrollState.Approved;
        _payroll.MarkLoading(_cardTotal, _cardNet, _cardStatus, _cardPayday);
        BindRows();
    }

    private List<Payslip> GetFiltered()
    {
        string q = _searchInput.Text.Trim();
        return _slips.Where(s =>
            s.Details.EmployeeName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || s.Details.EmployeeCode.Contains(q, StringComparison.OrdinalIgnoreCase)
            || s.Id.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Includes ticked payslips that the search is hiding now.</summary>
    private List<Payslip> TickedSlips() => _slips.Where(s => _ticked.Contains(s.DetailId)).ToList();

    private void TickSearchResults(bool ticked)
    {
        foreach (Payslip slip in GetFiltered())
        {
            if (ticked)
            {
                _ticked.Add(slip.DetailId);
            }
            else
            {
                _ticked.Remove(slip.DetailId);
            }
        }
        BindRows();
    }

    private void BindRows()
    {
        List<Payslip> filtered = GetFiltered();
        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Clamp(_currentPage, 1, totalPages);
        List<Payslip> pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.DataSource = pageRows.Select(slip => new PayslipTableRow
        {
            Source = slip,
            Ticked = _ticked,
            TicksChanged = UpdateButtons,
            PayslipId = slip.Id,
            Employee = $"{slip.Details.EmployeeName} ({slip.Details.EmployeeCode})",
            NetPay = new AntdUI.CellText(UiKit.Peso(slip.Pay.NetPay))
            {
                Fore = AppTheme.Colors.TextDark,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
            },
            Status = MctTableHelper.CreateStatusTag(slip.Status)
        }).ToList();

        _grid.Visible = pageRows.Count > 0;
        _emptyState.Visible = pageRows.Count == 0;
        (_emptyState.Title, _emptyState.Description) = _payroll.IsLoading
            ? (ScreenLoader.LoadingText, string.Empty)
            : _payroll.Error is { } error
            ? ("Payslips are not available", error)
            : _slips.Count == 0
                ? ("No payslips yet", "Approve this cutoff in Payroll Processing to create its payslips.")
                : ("No payslips found", "No payslip matches your search.");
        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages, "payslips");
        UpdateButtons();
        Focus(filtered.FirstOrDefault(s => s.DetailId == _focusedId) ?? pageRows.FirstOrDefault());
    }

    private void UpdateButtons()
    {
        bool ready = !_actions.IsBusy;
        string count = _ticked.Count > 0 ? $" ({_ticked.Count})" : string.Empty;
        UiKit.SetText(_btnDownloadSelected, "Download Selected" + count);
        UiKit.SetText(_btnPrintSelected, "Print Selected" + count);
        _btnDownloadSelected.Enabled = _btnPrintSelected.Enabled = ready && _ticked.Count > 0;

        List<Payslip> filtered = GetFiltered();
        _btnExport.Enabled = ready && (_ticked.Count > 0 || filtered.Count > 0);
        _btnRelease.Enabled = ready;
        _selectAll.Enabled = filtered.Count > 0;
        _updatingSelectAll = true;
        _selectAll.Checked = filtered.Count > 0 && filtered.All(s => _ticked.Contains(s.DetailId));
        _updatingSelectAll = false;
    }

    private void Focus(Payslip? slip)
    {
        _focusedId = slip?.DetailId;
        if (slip is null)
        {
            _preview.ShowMessage("No payslip selected");
        }
        else
        {
            _preview.ShowPayslip(slip);
        }
    }

    private async Task ReleaseAsync()
    {
        if (_payroll.Sheet is not { } sheet || !ConfirmModal.Show(FindForm(), "Release Payslips",
            $"Release all {_slips.Count} payslip(s) for {sheet.Period.Label}? Loan payments are recorded and this payroll can never be changed again.",
            confirmText: "Release Payslips"))
        {
            return;
        }
        var result = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.PayrollRuns.ReleaseAsync(token, company, sheet.Period.Start));
        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            await Task.WhenAll(_payroll.ReloadAsync(), _history.RefreshAsync());
            UiKit.Info(this, $"The payslips for {sheet.Period.Label} are released.", "Release Complete");
        }
    }
}
