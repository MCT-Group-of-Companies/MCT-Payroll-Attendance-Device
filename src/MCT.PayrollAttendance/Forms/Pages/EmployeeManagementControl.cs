using System.Drawing.Drawing2D;
using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Employee Management directory with KPI summary cards, multi-criteria &amp; advanced filters,
/// #4DA2FF StyledDataGridView, CSV export, Add Employee modal, and Employee Details Hub navigation.
/// </summary>
public class EmployeeManagementControl : UserControl
{
    private sealed class EmployeeTableRow
    {
        public required EmployeeRecord Source { get; init; }
        public required string Employee { get; init; }
        public required string Contact { get; init; }
        public required string Company { get; init; }
        public required string WorkingDays { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellButton Action { get; init; }
    }

    private const int PageSize = 5;

    private readonly List<EmployeeRecord> _allEmployees = EmployeeDirectoryService.SharedEmployees;

    private readonly StatCard _cardTotal;
    private readonly StatCard _cardActive;
    private readonly StatCard _cardInactive;
    private readonly StatCard _cardRecent;

    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly FilterDropdown _statusFilter;

    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;

    private IReadOnlyList<EmployeeRecord> _lastFiltered = [];
    private int _currentPage = 1;

    public event EventHandler<(EmployeeRecord Employee, string DestinationKey)>? EmployeePageRequested;

    public EmployeeManagementControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(AppTheme.Spacing.PagePadding, 4, AppTheme.Spacing.PagePadding, 12);

        // 1. Top Action Bar (+ Add Employee & Export Employees)
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 44,
            BackColor = AppTheme.Colors.SurfaceWhite
        };

        var btnAdd = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            Text = "+ Add Employee",
            Size = new Size(168, 36),
            CornerRadius = AppTheme.Radii.Button,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        btnAdd.Click += (_, _) => OpenAddEmployeeModal();

        var btnExport = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Export Employees",
            LeadingIcon = AppButtonIcon.Export,
            ShowDropdownChevron = true,
            Size = new Size(198, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        btnExport.Click += (_, _) => ShowExportMenu(btnExport);

        actionBar.Resize += (_, _) =>
        {
            btnExport.Location = new Point(actionBar.Width - btnExport.Width, 4);
            btnAdd.Location = new Point(btnExport.Left - 10 - btnAdd.Width, 4);
        };
        actionBar.Controls.Add(btnAdd);
        actionBar.Controls.Add(btnExport);

        // 2. 4 Summary StatCards
        var summaryRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 152,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0, 6, 0, 10),
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        summaryRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        for (int i = 0; i < 4; i++)
        {
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }

        _cardTotal = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 9, 0), Title = "Total Employees", Subtext = "All registered staff", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardActive = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 6, 0), Title = "Active Employees", Subtext = "Currently active", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardInactive = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 3, 0), Title = "Inactive Employees", Subtext = "Inactive / Resigned / Terminated", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.ErrorBorder };
        _cardRecent = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(9, 0, 0, 0), Title = "Recently Hired", Subtext = "Joined within last 90 days", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimaryDeep };

        summaryRow.Controls.Add(_cardTotal, 0, 0);
        summaryRow.Controls.Add(_cardActive, 1, 0);
        summaryRow.Controls.Add(_cardInactive, 2, 0);
        summaryRow.Controls.Add(_cardRecent, 3, 0);

        // 3. Primary Filter Bar
        var filterBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 52,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 8),
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168f));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 158f));

        _searchInput = new SearchInput
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 10, 0),
            PlaceholderText = "Search by employee name or ID..."
        };
        _searchInput.SearchTextChanged += (_, _) => ResetPageAndBind();

        _companyFilter = CreateFilter(["All Companies", "MCT Hotel", "MCT Corp", "MCT Tech", "MCT Logistics"], "All Companies");
        _statusFilter = CreateFilter(["All Statuses", "Active", "Inactive", "Resigned", "Terminated"], "All Statuses");
        _statusFilter.Margin = new Padding(0);

        filterBar.Controls.Add(_searchInput, 0, 0);
        filterBar.Controls.Add(_companyFilter, 1, 0);
        filterBar.Controls.Add(_statusFilter, 2, 0);

        // 5. StyledDataGridView (#4DA2FF 56px header, zero black outlines, #EDF0F5 3px row dividers)
        var gridHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 6, 0, 0)
        };

        _grid = MctTableHelper.CreateTable(rowHeight: 44, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Contact", "CONTACT", AntdUI.ColumnAlign.Left) { Width = "15%", Ellipsis = true },
            new AntdUI.Column("Company", "COMPANY", AntdUI.ColumnAlign.Left) { Width = "13%", Ellipsis = true },
            new AntdUI.Column("WorkingDays", "WORKING DAYS", AntdUI.ColumnAlign.Center) { Width = "25%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "12%" },
            new AntdUI.Column("Action", "ACTION", AntdUI.ColumnAlign.Center)
            {
                Width = "10%",
                Style = new AntdUI.Table.CellStyleInfo
                {
                    Font = AppTheme.Typography.CreateFont(16f, FontStyle.Bold),
                    ForeColor = AppTheme.Colors.TextSecondary
                }
            }
        ];

        _grid.CellButtonClick += (_, e) =>
        {
            if (e.Record is EmployeeTableRow row)
            {
                PopupMenuHelper.Show(
                    _grid,
                    new Point(e.Rect.Left, e.Rect.Bottom),
                    ("Edit", () => OpenEditEmployeeModal(row.Source)),
                    ("View", () => OpenDetailsHub(row.Source)),
                    ("Delete", () => DeleteEmployee(row.Source)));
            }
        };
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is EmployeeTableRow row)
            {
                OpenDetailsHub(row.Source);
            }
        };

        _emptyState = new EmptyState
        {
            Title = "No employees match your filters",
            Description = "Try adjusting your search query or filters.",
            ActionText = "Reset filters",
            Visible = false
        };
        _emptyState.ActionClicked += (_, _) => ResetAllFilters();

        gridHost.Controls.Add(_grid);
        gridHost.Controls.Add(_emptyState);

        // 6. Pagination Footer
        _pagination = new PaginationBar
        {
            Dock = DockStyle.Bottom,
            TotalPages = 1,
            CurrentPage = 1
        };
        _pagination.PageChanged += (_, page) =>
        {
            _currentPage = page;
            BindRows();
        };

        Controls.Add(gridHost);
        Controls.Add(filterBar);
        Controls.Add(summaryRow);
        Controls.Add(actionBar);
        Controls.Add(_pagination);

        RefreshSummaryCards();
        BindRows();
    }

    private FilterDropdown CreateFilter(string[] items, string defaultItem)
    {
        var dd = new FilterDropdown
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0)
        };
        dd.SetItems(items, defaultItem);
        dd.SelectedItemChanged += (_, _) => ResetPageAndBind();
        return dd;
    }

    private void ResetPageAndBind()
    {
        _currentPage = 1;
        BindRows();
    }

    private void ResetAllFilters()
    {
        _searchInput.Clear();
        _companyFilter.SelectedItem = "All Companies";
        _statusFilter.SelectedItem = "All Statuses";
        ResetPageAndBind();
    }

    private void RefreshSummaryCards()
    {
        var scoped = SessionContext.FilterEmployeesForCurrentUser(_allEmployees);
        var stats = EmployeeDirectoryService.ComputeSummary(scoped);
        _cardTotal.Value = stats.TotalEmployees.ToString();
        _cardActive.Value = stats.ActiveEmployees.ToString();
        _cardInactive.Value = stats.InactiveEmployees.ToString();
        _cardRecent.Value = stats.RecentlyHired.ToString();
    }

    private void BindRows()
    {
        var scoped = SessionContext.FilterEmployeesForCurrentUser(_allEmployees);
        var criteria = new EmployeeFilterCriteria(
            Query: _searchInput.Text,
            Company: _companyFilter.SelectedItem,
            Department: "All Departments",
            Status: _statusFilter.SelectedItem,
            EmploymentType: "All Types",
            PositionQuery: string.Empty,
            HiredFrom: null,
            HiredTo: null);

        _lastFiltered = EmployeeDirectoryService.Filter(scoped, criteria);

        int totalPages = Math.Max(1, (int)Math.Ceiling(_lastFiltered.Count / (double)PageSize));
        _currentPage = Math.Max(1, Math.Min(_currentPage, totalPages));
        var pageRows = _lastFiltered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        string[] dayNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
        _grid.DataSource = pageRows.Select(emp => new EmployeeTableRow
        {
            Source = emp,
            Employee = $"{emp.FullName} ({emp.EmployeeId})",
            Contact = emp.Phone,
            Company = emp.Company,
            WorkingDays = string.Join(" · ", dayNames.Where((_, i) => i < emp.WorkingDays.Length && emp.WorkingDays[i])),
            Status = MctTableHelper.CreateStatusTag(emp.Status),
            Action = new AntdUI.CellButton("actions", string.Empty, AntdUI.TTypeMini.Default)
            {
                IconSvg = "<svg viewBox=\"0 0 24 24\"><circle cx=\"12\" cy=\"5\" r=\"2.1\"/><circle cx=\"12\" cy=\"12\" r=\"2.1\"/><circle cx=\"12\" cy=\"19\" r=\"2.1\"/></svg>",
                IconRatio = 0.9f,
                Ghost = true,
                BorderWidth = 0f,
                BackHover = AppTheme.Colors.SurfaceMuted,
                Fore = AppTheme.Colors.TextSecondary,
                Radius = 8
            }
        }).ToList();

        bool hasRows = pageRows.Count > 0;
        _grid.Visible = hasRows;
        _emptyState.Visible = !hasRows;

        _pagination.SetPageInfo(pageRows.Count, _lastFiltered.Count, _currentPage, totalPages);
    }

    private void OpenEditEmployeeModal(EmployeeRecord emp)
    {
        using var modal = new AddEmployeeModal(emp.EmployeeId, emp);
        if (modal.ShowDialog(FindForm()) == DialogResult.OK && modal.CreatedEmployee is { } updated)
        {
            int index = _allEmployees.IndexOf(emp);
            if (index >= 0)
            {
                _allEmployees[index] = updated;
                RefreshSummaryCards();
                BindRows();
            }
        }
    }

    private void DeleteEmployee(EmployeeRecord emp)
    {
        if (!ConfirmModal.Show(
            FindForm(),
            "Delete Employee",
            $"Are you sure you want to permanently remove {emp.FullName} ({emp.EmployeeId}) from the directory?",
            confirmText: "Delete",
            isDestructive: true))
        {
            return;
        }

        _allEmployees.Remove(emp);
        RefreshSummaryCards();
        BindRows();
    }

    private void OpenDetailsHub(EmployeeRecord emp)
    {
        using var modal = new EmployeeDetailsHubModal(emp);
        if (modal.ShowDialog(FindForm()) == DialogResult.OK && !string.IsNullOrEmpty(modal.SelectedDestination))
        {
            EmployeePageRequested?.Invoke(this, (emp, modal.SelectedDestination));
        }
    }

    private void OpenAddEmployeeModal()
    {
        string nextId = $"EMP-2026-{_allEmployees.Count + 1:D3}";
        using var modal = new AddEmployeeModal(nextId);
        if (modal.ShowDialog(FindForm()) == DialogResult.OK && modal.CreatedEmployee is { } created)
        {
            _allEmployees.Insert(0, created);
            RefreshSummaryCards();
            ResetPageAndBind();
        }
    }

    private void ShowExportMenu(Control anchor)
    {
        PopupMenuHelper.Show(
            anchor,
            new Point(0, anchor.Height + 4),
            ("Export as CSV (.csv)", ExportEmployeesCsv),
            ("Export as PDF (.pdf)", ExportEmployeesPdf));
    }

    private void ExportEmployeesCsv()
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "CSV Files (*.csv)|*.csv",
            FileName = $"MCT-Employees-{DateTime.Now:yyyyMMdd}.csv"
        };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("Employee ID,Full Name,Company,Department,Position,Employment Type,Status,Date Hired,Email,Phone");
        foreach (var e in _lastFiltered)
        {
            sb.AppendLine($"\"{e.EmployeeId}\",\"{e.FullName}\",\"{e.Company}\",\"{e.Department}\",\"{e.Position}\",\"{e.EmploymentType}\",\"{e.Status}\",\"{e.DateHired:yyyy-MM-dd}\",\"{e.Email}\",\"{e.Phone}\"");
        }
        File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
        MessageBox.Show(FindForm(), $"Exported {_lastFiltered.Count} employee record(s) to CSV.", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ExportEmployeesPdf()
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "PDF Files (*.pdf)|*.pdf",
            FileName = $"MCT-Employees-{DateTime.Now:yyyyMMdd}.pdf"
        };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        WriteEmployeesPdf(sfd.FileName, _lastFiltered);
        MessageBox.Show(FindForm(), $"Exported {_lastFiltered.Count} employee record(s) to PDF.", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static void WriteEmployeesPdf(string path, IReadOnlyList<EmployeeRecord> rows)
    {
        static string Esc(string value) => value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);

        var pages = new List<string>();
        const int rowsPerPage = 32;
        int totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)rowsPerPage));

        for (int p = 0; p < totalPages; p++)
        {
            var sb = new StringBuilder();
            sb.AppendLine("BT");
            sb.AppendLine("/F2 16 Tf 40 755 Td (MCT Payroll Attendance - Employee Directory) Tj");
            sb.AppendLine($"/F1 9 Tf 0 -16 Td (Generated {DateTime.Now:yyyy-MM-dd HH:mm} | Page {p + 1} of {totalPages}) Tj");
            sb.AppendLine("/F2 9 Tf 0 -24 Td (Name) Tj 170 0 Td (Company) Tj 95 0 Td (Position) Tj 125 0 Td (Contact) Tj 90 0 Td (Status) Tj");
            sb.AppendLine("ET");
            sb.AppendLine("0.85 w 40 708 m 555 708 l S");

            sb.AppendLine("BT /F1 9 Tf 40 692 Td");
            foreach (var emp in rows.Skip(p * rowsPerPage).Take(rowsPerPage))
            {
                string name = Esc(emp.FullName.Length > 26 ? emp.FullName[..26] : emp.FullName);
                string comp = Esc(emp.Company);
                string pos = Esc(emp.Position.Length > 20 ? emp.Position[..20] : emp.Position);
                string phone = Esc(emp.Phone);
                string status = Esc(emp.Status);
                sb.AppendLine($"({name}) Tj 170 0 Td ({comp}) Tj 95 0 Td ({pos}) Tj 125 0 Td ({phone}) Tj 90 0 Td ({status}) Tj");
                sb.AppendLine("-480 -18 Td");
            }
            sb.AppendLine("ET");
            pages.Add(sb.ToString());
        }

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new StreamWriter(fs, Encoding.ASCII);
        var offsets = new List<long>();

        void WriteObj(int id, string body)
        {
            writer.Flush();
            offsets.Add(fs.Position);
            writer.Write($"{id} 0 obj\n{body}\nendobj\n");
        }

        writer.Write("%PDF-1.4\n");
        WriteObj(1, "<< /Type /Catalog /Pages 2 0 R >>");

        var pageIds = new List<int>();
        int nextId = 5;
        for (int i = 0; i < pages.Count; i++)
        {
            pageIds.Add(nextId);
            nextId += 2;
        }

        string kids = string.Join(" ", pageIds.Select(id => $"{id} 0 R"));
        WriteObj(2, $"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>");
        WriteObj(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        WriteObj(4, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>");

        for (int i = 0; i < pages.Count; i++)
        {
            int pageId = pageIds[i];
            int contentId = pageId + 1;
            string stream = pages[i];
            WriteObj(pageId, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 792] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentId} 0 R >>");
            WriteObj(contentId, $"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}endstream");
        }

        writer.Flush();
        long xrefPos = fs.Position;
        writer.Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long off in offsets)
        {
            writer.Write($"{off:D10} 00000 n \n");
        }
        writer.Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF");
    }

}
