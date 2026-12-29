using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>Search over every approved and released payslip of the active company, whatever its age.</summary>
public sealed class PayslipHistoryControl : UserControl
{
    private const int PageSize = 10;
    private const string AllYears = "All Years";
    private const string AllStatuses = "All Statuses";
    private const string Draft = "Draft";
    private const string Released = "Released";

    private sealed record HistoryTableRow(
        PayslipRow Source, string PayslipId, string Employee, string Period, string PayDate, AntdUI.CellText NetPay, AntdUI.CellTag Status);

    private readonly SearchInput _search;
    private readonly FilterDropdown _year;
    private readonly FilterDropdown _status;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private readonly PayslipPreview _preview;
    private readonly System.Windows.Forms.Timer _typing;
    private IReadOnlyList<int> _years = [];
    private long? _selectedId;
    private int _page = 1;
    private int _searchRequest;
    private int _previewRequest;
    private bool _loaded;

    public PayslipHistoryControl(PayslipActions actions)
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;

        _search = new SearchInput { Dock = DockStyle.Fill, PlaceholderText = "Search employee name, ID, or payslip ID..." };
        _year = Filter([AllYears], "Year", 130);
        _status = Filter([AllStatuses, Draft, Released], "Status", 150);
        _typing = new System.Windows.Forms.Timer { Interval = 350 };
        _typing.Tick += (_, _) => _ = SearchFromFirstPageAsync();
        _search.SearchTextChanged += (_, _) => { _typing.Stop(); _typing.Start(); };
        _year.SelectedItemChanged += (_, _) => _ = SearchFromFirstPageAsync();
        _status.SelectedItemChanged += (_, _) => _ = SearchFromFirstPageAsync();

        FlowLayoutPanel filters = UiKit.Row(_year, _status);
        filters.Dock = DockStyle.Right;
        filters.Padding = new Padding(10, 0, 0, 0);
        var toolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 54,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 4, AppTheme.Spacing.PagePadding, 10)
        };
        toolbar.Controls.Add(_search);
        toolbar.Controls.Add(filters);

        _grid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.Column("PayslipId", "PAYSLIP ID", AntdUI.ColumnAlign.Left) { Width = "22%", Ellipsis = true },
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Width = "24%", Ellipsis = true },
            new AntdUI.Column("Period", "PAY PERIOD", AntdUI.ColumnAlign.Left) { Width = "17%", Ellipsis = true },
            new AntdUI.Column("PayDate", "PAYDAY", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("NetPay", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "13%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "12%" }
        ];
        _grid.CellClick += (_, e) =>
        {
            if (e.Record is HistoryTableRow row)
            {
                _ = ShowPreviewAsync(row.Source.DetailId);
            }
        };

        _emptyState = new EmptyState { ActionText = string.Empty, Title = ScreenLoader.LoadingText, Description = string.Empty };
        _grid.Visible = false;
        _pagination = new PaginationBar
        {
            Dock = DockStyle.Bottom,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, 0)
        };
        _pagination.SetPageInfo(0, 0, 1, 1, "payslips");
        _pagination.PageChanged += (_, page) =>
        {
            _page = page;
            _ = SearchAsync();
        };
        _preview = new PayslipPreview(actions);

        Panel split = PayslipManagementControl.Split(_grid, _emptyState, _preview, tableShare: 65f);
        split.Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 0);
        Controls.Add(split);
        Controls.Add(toolbar);
        Controls.Add(_pagination);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _typing.Dispose();
        }
        base.Dispose(disposing);
    }

    private static FilterDropdown Filter(string[] items, string name, int width)
    {
        FilterDropdown filter = UiKit.Dropdown(items);
        filter.Dock = DockStyle.None;
        filter.Size = new Size(width, 40);
        filter.Margin = new Padding(0, 0, 8, 0);
        filter.SetAccessibleName(name);
        return filter;
    }

    /// <summary>Loads the first time only, when the tab is opened.</summary>
    public Task OpenAsync() => _loaded ? Task.CompletedTask : SearchAsync();

    /// <summary>Gets newer data if the tab was opened before. What is on screen stays when that fails.</summary>
    public Task RefreshAsync() => _loaded ? SearchAsync(keepOnFailure: true) : Task.CompletedTask;

    private Task SearchFromFirstPageAsync()
    {
        _typing.Stop();
        _page = 1;
        return SearchAsync();
    }

    private Task SearchAsync(bool keepOnFailure = false)
    {
        _loaded = true;
        int request = ++_searchRequest;
        string text = _search.Text;
        int? year = int.TryParse(_year.SelectedItem, out int chosen) ? chosen : null;
        bool? released = _status.SelectedItem switch
        {
            Draft => false,
            Released => true,
            _ => null
        };
        int page = _page;
        return ScreenLoader.RunAsync(
            this,
            () => AppServices.LoadForActiveCompanyAsync(
                (token, company) => AppServices.Payslips.SearchAsync(token, company, text, year, released, page, PageSize)),
            result =>
            {
                // Ignore an answer to a search the user has already changed.
                if (request == _searchRequest && (result.IsSuccess || !keepOnFailure || !_grid.Visible))
                {
                    Show(result);
                }
            });
    }

    private void Show(ServiceResult<PayslipSearchResult> result)
    {
        if (result.Data is not { } found)
        {
            // Try again on the next visit.
            _loaded = false;
            ShowEmpty("Payslips are not available", result.Message);
            AppServices.HandleAuthorizationFailure(result);
            return;
        }

        if (!_years.SequenceEqual(found.Years))
        {
            _years = found.Years;
            string selected = _year.SelectedItem;
            _year.SetItems([AllYears, .. _years.Select(y => y.ToString())], _years.Any(y => y.ToString() == selected) ? selected : AllYears);
        }

        PagedResult<PayslipRow> page = found.Page;
        if (page.Items.Count == 0 && page.TotalCount > 0)
        {
            // Payslips were removed since the last look, so this page no longer exists.
            _page = page.TotalPages;
            _ = SearchAsync();
            return;
        }
        if (page.Items.Count == 0)
        {
            ShowEmpty(
                _years.Count == 0 ? "No payslips yet" : "No payslips found",
                _years.Count == 0 ? "Payslips appear here after a payroll is approved." : "No payslip matches your search and filters.");
            return;
        }

        _grid.DataSource = page.Items.Select(r => new HistoryTableRow(
            r,
            r.Id,
            $"{r.EmployeeName} ({r.EmployeeCode})",
            r.Period.Label,
            r.Period.PayDateLabel,
            new AntdUI.CellText(UiKit.Peso(r.NetPay)) { Fore = AppTheme.Colors.TextDark, Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold) },
            MctTableHelper.CreateStatusTag(r.Status))).ToList();
        _grid.Visible = true;
        _emptyState.Visible = false;
        _pagination.SetPageInfo(page.Items.Count, page.TotalCount, page.Page, page.TotalPages, "payslips");
        _ = ShowPreviewAsync(page.Items.Any(r => r.DetailId == _selectedId) ? _selectedId!.Value : page.Items[0].DetailId);
    }

    private void ShowEmpty(string title, string description)
    {
        (_emptyState.Title, _emptyState.Description) = (title, description);
        _emptyState.Visible = true;
        _grid.Visible = false;
        _pagination.SetPageInfo(0, 0, 1, 1, "payslips");
        _previewRequest++;
        _selectedId = null;
        _preview.ShowMessage("No payslip selected");
    }

    private Task ShowPreviewAsync(long detailId)
    {
        int request = ++_previewRequest;
        if (_selectedId != detailId)
        {
            _preview.ShowMessage(ScreenLoader.LoadingText);
        }
        _selectedId = detailId;
        return ScreenLoader.RunAsync(
            this,
            () => AppServices.LoadForActiveCompanyAsync((token, company) => AppServices.Payslips.GetAsync(token, company, detailId)),
            result =>
            {
                if (request != _previewRequest)
                {
                    return;
                }
                if (result.Data is { } slip)
                {
                    _preview.ShowPayslip(slip);
                }
                else
                {
                    _preview.ShowMessage(result.Message);
                    AppServices.HandleAuthorizationFailure(result);
                }
            });
    }
}
