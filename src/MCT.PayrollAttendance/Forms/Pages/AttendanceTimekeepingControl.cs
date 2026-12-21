using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Attendance &amp; Timekeeping page with Biometrics CSV import, shift-based Late/Early/OT calculation,
/// and live AttendanceStore persistence.
/// </summary>
public class AttendanceTimekeepingControl : UserControl
{
    private sealed class AttendanceTableRow
    {
        public required AttendanceRecord Source { get; init; }
        public required string Name { get; init; }
        public required string StartDate { get; init; }
        public required string ClockWindowAm { get; init; }
        public required string ClockWindowPm { get; init; }
        public required string Overtime { get; init; }
        public required string Location { get; init; }
        public required AntdUI.CellTag Status { get; init; }
    }

    private const int PageSize = 7;

    private readonly Label _shiftSummaryLabel;
    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private string _selectedCompany = "All Companies";
    private int _currentPage = 1;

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
            Width = 520,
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
            Text = "Import Biometrics CSV",
            LeadingIcon = AppButtonIcon.Import,
            Size = new Size(204, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold)
        };
        btnImportCsv.Click += (_, _) => ImportBiometricsCsv();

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
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164f + AppTheme.Spacing.PagePadding));

        _searchInput = new SearchInput
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 14, 0),
            PlaceholderText = "Search for employee, location, or status..."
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
        _companyFilter.SetItems(["All Companies", "MCT Hotel", "MCT Corp", "MCT Tech", "MCT Logistics"], "All Companies");
        _companyFilter.SelectedItemChanged += (_, company) =>
        {
            _selectedCompany = company;
            _currentPage = 1;
            BindRows();
        };

        toolbar.Controls.Add(_searchInput, 0, 0);
        toolbar.Controls.Add(_companyFilter, 1, 0);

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
            new AntdUI.Column("StartDate", "DATE", AntdUI.ColumnAlign.Center) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("ClockWindowAm", "AM IN / OUT", AntdUI.ColumnAlign.Center) { Width = "15%", Ellipsis = true },
            new AntdUI.Column("ClockWindowPm", "PM IN / OUT", AntdUI.ColumnAlign.Center) { Width = "15%", Ellipsis = true },
            new AntdUI.Column("Overtime", "OVERTIME", AntdUI.ColumnAlign.Center) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Location", "LOCATION", AntdUI.ColumnAlign.Center) { Width = "15%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "10%" }
        ];

        _grid.CellClick += (_, e) =>
        {
            if (e.Record is AttendanceTableRow row)
            {
                OpenAttendanceDetails(row.Source);
            }
        };

        _emptyState = new EmptyState
        {
            Title = "No attendance records found",
            Description = "Try clearing your search query, switching the company filter, or importing a biometrics CSV.",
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

        AttendanceStore.Shared.AttendanceChanged += OnStoreChanged;
        Disposed += (_, _) => AttendanceStore.Shared.AttendanceChanged -= OnStoreChanged;

        BindRows();
    }

    private void OnStoreChanged(object? sender, EventArgs e)
    {
        if (InvokeRequired)
        {
            BeginInvoke(BindRows);
            return;
        }
        BindRows();
    }

    private void ImportBiometricsCsv()
    {
        using var modal = new ImportAttendanceModal();
        if (modal.ShowDialog(FindForm()) != DialogResult.OK || modal.ImportResult is null)
        {
            return;
        }

        var result = modal.ImportResult;
        if (modal.ReplaceExisting)
        {
            AttendanceStore.Shared.ReplaceAll(result.Records);
        }
        else
        {
            AttendanceStore.Shared.Merge(result.Records);
        }

        _currentPage = 1;
        BindRows();

        string summary = $"Successfully imported {result.ImportedCount} attendance record(s).";
        if (result.SkippedCount > 0)
        {
            summary += $"\nSkipped {result.SkippedCount} row(s).";
        }
        if (result.Warnings.Count > 0)
        {
            summary += $"\n\nNotes:\n{string.Join(Environment.NewLine, result.Warnings.Take(5))}";
        }
        MessageBox.Show(FindForm(), summary, "Biometrics CSV Imported", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
        var allRecords = SessionContext.FilterAttendanceForCurrentUser(
            AttendanceStore.Shared.GetAll(),
            EmployeeDirectoryService.SharedEmployees);
        int csvCount = allRecords.Count(r => r.Source == "Biometrics CSV");
        _shiftSummaryLabel.Text = csvCount > 0
            ? $"Shift: 8:00 AM–5:00 PM (5m grace)  ·  {csvCount} imported CSV record(s)"
            : $"Shift: 8:00 AM–5:00 PM (5m grace)  ·  Showing {allRecords.Count} default record(s)";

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
            Location = rec.Location,
            Status = MctTableHelper.CreateStatusTag(rec.Status)
        }).ToList();

        bool hasRows = pageRows.Count > 0;
        _grid.Visible = hasRows;
        _emptyState.Visible = !hasRows;

        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages);
    }
}
