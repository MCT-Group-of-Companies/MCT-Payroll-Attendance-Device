using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Operations;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Attendance &amp; Timekeeping page with Biometrics CSV import, shift-based Late/Early/OT calculation,
/// and corrections saved to the database.
/// </summary>
public class AttendanceTimekeepingControl : UserControl, IRefreshablePage
{
    private sealed class AttendanceTableRow
    {
        public required AttendanceRecord Source { get; init; }
        public required string Name { get; init; }
        public required string StartDate { get; init; }
        public required string ClockWindowAm { get; init; }
        public required string ClockWindowPm { get; init; }
        public required string Overtime { get; init; }
        public required string Undertime { get; init; }
        public required string Location { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private const int PageSize = 7;

    // Older records are fetched only when asked for, so the page does not slow down as they pile up.
    private static readonly (string Label, int? Days)[] Ranges =
        [("Last 60 days", 60), ("Last 12 months", 365), ("All dates", null)];
    private readonly FilterDropdown _rangeFilter;

    private readonly Label _shiftSummaryLabel;
    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private string _selectedCompany = "All Companies";
    private int _currentPage = 1;
    private IReadOnlyList<AttendanceRecord>? _records;
    private int _request;

    public AttendanceTimekeepingControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);

        // Top Action Bar: Shift info + Download Template + Import Biometrics CSV
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 2, AppTheme.Spacing.PagePadding, 6)
        };

        _shiftSummaryLabel = new Label
        {
            Dock = DockStyle.Left,
            AutoSize = false,
            Width = 140,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true
        };

        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = AppTheme.Colors.SurfaceWhite
        };

        var btnTemplate = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Download CSV Template",
            Size = new Size(184, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnTemplate.Click += (_, _) => DownloadCsvTemplate();

        var btnImportCsv = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.Button,
            Text = "Import Excel / CSV",
            LeadingIcon = AppButtonIcon.Import,
            Size = new Size(204, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold)
        };
        btnImportCsv.Click += async (_, _) => await ImportAttendanceFileAsync();

        var supCompanyFilter = FilterDropdown.CreateSupervisorCompanyFilter(this, height: 36);
        if (supCompanyFilter is not null)
        {
            actionFlow.Controls.Add(supCompanyFilter);
        }
        _rangeFilter = new FilterDropdown { Dock = DockStyle.Fill, Margin = new Padding(0) };
        _rangeFilter.SetItems(Ranges.Select(r => r.Label), Ranges[0].Label);
        _rangeFilter.SelectedItemChanged += (_, _) =>
        {
            _records = null;
            _currentPage = 1;
            BindRows();
            _ = Reload();
        };
        actionFlow.Controls.Add(btnTemplate);
        actionFlow.Controls.Add(btnImportCsv);
        actionBar.Controls.Add(actionFlow);
        actionBar.Controls.Add(_shiftSummaryLabel);

        // Toolbar (SearchInput + 164x40 FilterDropdown)
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 58,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 6, AppTheme.Spacing.PagePadding, 12)
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164f));

        _searchInput = new SearchInput
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 14, 0),
            PlaceholderText = "Search for employee, remarks, or status..."
        };
        _searchInput.SearchTextChanged += (_, _) =>
        {
            _currentPage = 1;
            BindRows();
        };

        _companyFilter = new FilterDropdown
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0)
        };
        _companyFilter.SetItems([AppSession.ActiveCompanyName ?? "Active Company"], AppSession.ActiveCompanyName ?? "Active Company");
        _companyFilter.Visible = false;
        _companyFilter.SelectedItemChanged += (_, company) =>
        {
            _selectedCompany = company;
            _currentPage = 1;
            BindRows();
        };

        toolbar.Controls.Add(_searchInput, 0, 0);
        toolbar.Controls.Add(_rangeFilter, 1, 0);

        // Table + EmptyState host
        var gridHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 0)
        };

        _grid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.Column("Name", "NAME", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("StartDate", "DATE", AntdUI.ColumnAlign.Center) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("ClockWindowAm", "AM IN / OUT", AntdUI.ColumnAlign.Center) { Width = "12%", Ellipsis = true },
            new AntdUI.Column("ClockWindowPm", "PM IN / OUT", AntdUI.ColumnAlign.Center) { Width = "12%", Ellipsis = true },
            new AntdUI.Column("Overtime", "OT", AntdUI.ColumnAlign.Center) { Width = "6%", Ellipsis = true },
            new AntdUI.Column("Undertime", "UT", AntdUI.ColumnAlign.Center) { Width = "6%", Ellipsis = true },
            new AntdUI.Column("Location", "REMARKS", AntdUI.ColumnAlign.Center) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Action", "ADJUST", AntdUI.ColumnAlign.Center) { Width = "7%" }
        ];

        _grid.CellClick += (_, e) =>
        {
            if (e.Record is not AttendanceTableRow row)
            {
                return;
            }

            if (e.Column?.Key == "Action")
            {
                using var modal = new EditAttendanceModal(row.Source);
                if (modal.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    _ = Reload();
                }
                return;
            }

            OpenAttendanceDetails(row.Source);
        };
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is AttendanceTableRow row && e.Column?.Key != "Action")
            {
                OpenAttendanceDetails(row.Source);
            }
        };

        _emptyState = new EmptyState
        {
            ActionText = "Reset filters",
            Visible = false
        };
        _emptyState.ActionClicked += (_, _) =>
        {
            _searchInput.Clear();
            _companyFilter.SelectedItem = "All Companies";
            _selectedCompany = "All Companies";
            _currentPage = 1;
            BindRows();
        };

        gridHost.Controls.Add(_grid);
        gridHost.Controls.Add(_emptyState);

        _pagination = new PaginationBar
        {
            Dock = DockStyle.Bottom,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, 0),
            TotalPages = 1,
            CurrentPage = 1
        };
        _pagination.PageChanged += (_, page) =>
        {
            _currentPage = page;
            BindRows();
        };

        Controls.Add(gridHost);
        Controls.Add(toolbar);
        Controls.Add(actionBar);
        Controls.Add(_pagination);

        BindRows();
        _ = Reload();
    }

    public Task RefreshDataAsync() => Reload();

    /// <summary>Gets the attendance again. Searching and changing pages only filter what is already here.</summary>
    private Task Reload()
    {
        int request = ++_request;
        DateOnly? from = Ranges.First(r => r.Label == _rangeFilter.SelectedItem).Days is { } days
            ? DateOnly.FromDateTime(DateTime.Today).AddDays(-days)
            : null;
        int failures = DataChanges.LoadFailures;
        return ScreenLoader.RunAsync(this, () => CompanyScopeLoader.LoadActiveCompanyAttendanceAsync(FindForm(), from), records =>
        {
            // A failed reload keeps the records already on screen.
            if (request == _request && (_records is null || failures == DataChanges.LoadFailures))
            {
                _records = records;
                BindRows();
            }
        });
    }

    private async Task ImportAttendanceFileAsync()
    {
        if (!AppSession.ActiveCompanyId.HasValue)
        {
            MessageBox.Show(FindForm(), "No active company selected.", "Access Denied", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var ofd = new OpenFileDialog
        {
            Title = "Import Attendance File (Excel or CSV)",
            Filter = "Attendance Files (*.xlsx;*.csv)|*.xlsx;*.csv|Excel Workbook (*.xlsx)|*.xlsx|CSV Files (*.csv)|*.csv"
        };

        if (ofd.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var result = await AppServices.Attendance.ImportAsync(
            AppSession.SessionToken,
            AppSession.ActiveCompanyId.Value,
            payrollPeriodId: null,
            ofd.FileName);

        if (AppServices.HandleAuthorizationFailure(result, FindForm()) || result.Data is null)
        {
            return;
        }

        _currentPage = 1;
        _ = Reload();

        string summary = $"Imported {result.Data.ImportedCount} attendance row(s) for {AppSession.ActiveCompanyName}.";
        if (result.Data.FailedCount > 0)
        {
            summary += $"\nRecorded {result.Data.FailedCount} error row(s) in attendance_imports:";
            summary += "\n" + string.Join(
                Environment.NewLine,
                result.Data.RowErrors.Take(6).Select(e => $"• Row {e.RowNumber} ({e.EmployeeCode}): {e.Reason}"));
        }

        MessageBox.Show(FindForm(), summary, "Attendance Import Summary", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void DownloadCsvTemplate()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Save Biometrics Attendance CSV Template",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"biometrics_attendance_template_{DateTime.Today:yyyyMMdd}.csv"
        };

        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, AttendanceCsvImportService.GenerateSampleCsvTemplate());
        MessageBox.Show(
            FindForm(),
            $"Sample biometrics CSV template saved to:\n{dialog.FileName}",
            "Template Saved",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void OpenAttendanceDetails(AttendanceRecord rec)
    {
        using var modal = new EmployeeAttendanceModal(
            rec.Initials,
            rec.EmployeeName,
            rec.Company,
            rec.Role,
            rec.EmployeeId);
        modal.ShowDialog(FindForm());
    }

    private void BindRows()
    {
        IReadOnlyList<AttendanceRecord> allRecords = _records ?? [];
        _shiftSummaryLabel.Text = _records is null ? ScreenLoader.LoadingText : $"{allRecords.Count} record(s)";

        string query = _searchInput.Text.Trim();

        var filtered = allRecords.Where(r =>
            (_selectedCompany == "All Companies" || r.Company.Equals(_selectedCompany, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrEmpty(query) ||
             r.EmployeeName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             r.EmployeeId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             r.Location.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             r.Status.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();

        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Max(1, Math.Min(_currentPage, totalPages));

        var pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.DataSource = pageRows.Select(rec => new AttendanceTableRow
        {
            Source = rec,
            Name = $"{rec.EmployeeName} ({rec.EmployeeId})",
            StartDate = rec.FormattedDate,
            ClockWindowAm = rec.ClockWindowAm,
            ClockWindowPm = rec.ClockWindowPm,
            Overtime = rec.OvertimeDisplay,
            Undertime = rec.UndertimeDisplay,
            Location = rec.Location,
            Status = MctTableHelper.CreateStatusTag(rec.Status),
            Action = new AntdUI.CellLink("adjust", "Adjust")
        }).ToList();

        bool hasRows = pageRows.Count > 0;
        _grid.Visible = hasRows;
        _emptyState.Visible = !hasRows;
        _emptyState.ActionText = _records is null ? string.Empty : "Reset filters";
        (_emptyState.Title, _emptyState.Description) = _records is null
            ? (ScreenLoader.LoadingText, string.Empty)
            : ("No attendance records found", "Try clearing your search, choosing a longer date range, or importing a biometrics CSV.");

        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages);
    }
}
