using System.Drawing.Drawing2D;
using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Employee Management directory with KPI summary cards, multi-criteria &amp; advanced filters,
/// #4DA2FF StyledDataGridView, CSV export, Add Employee modal, and Employee Details Hub navigation.
/// </summary>
public class EmployeeManagementControl : UserControl
{
    private const int PageSize = 8;

    private readonly List<EmployeeRecord> _allEmployees = EmployeeDirectoryService.CreateDefaultEmployees();

    private readonly StatCard _cardTotal;
    private readonly StatCard _cardActive;
    private readonly StatCard _cardInactive;
    private readonly StatCard _cardRecent;

    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly FilterDropdown _statusFilter;

    private readonly StyledDataGridView _grid;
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

        _grid = new StyledDataGridView
        {
            Dock = DockStyle.Fill,
            HeaderBackColor = AppTheme.Colors.PrimarySolid,
            HeaderForeColor = Color.White,
            ColumnHeadersHeight = AppTheme.Spacing.TableHeaderCompactHeight,
            SortIndicatorColumn = "Employee",
            ReadOnly = true
        };
        _grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = AppTheme.Colors.SurfaceWhite,
            ForeColor = AppTheme.Colors.TextPrimary,
            SelectionBackColor = AppTheme.Colors.SurfaceInput,
            SelectionForeColor = AppTheme.Colors.TextPrimary,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular)
        };

        var colEmployee = new DataGridViewTextBoxColumn { Name = "Employee", HeaderText = "EMPLOYEE", FillWeight = 26 };
        var colContact = new DataGridViewTextBoxColumn { Name = "Contact", HeaderText = "CONTACT", FillWeight = 16 };
        var colCompany = new DataGridViewTextBoxColumn { Name = "Company", HeaderText = "COMPANY", FillWeight = 14 };
        var colWorkingDays = new DataGridViewTextBoxColumn { Name = "WorkingDays", HeaderText = "WORKING DAYS", FillWeight = 24 };
        var colStatus = new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "STATUS", FillWeight = 12 };
        var colAction = new DataGridViewTextBoxColumn { Name = "Action", HeaderText = "ACTION", FillWeight = 8 };
        foreach (var col in new[] { colWorkingDays, colStatus, colAction })
        {
            col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        }

        _grid.Columns.AddRange(colEmployee, colContact, colCompany, colWorkingDays, colStatus, colAction);

        _grid.CellPainting += Grid_CellPainting;
        _grid.CellClick += Grid_CellClick;
        _grid.CellDoubleClick += (_, e) =>
        {
            // Strict guard: only open modal on valid data rows (never header or empty background)
            if (e.RowIndex >= 0 && e.RowIndex < _grid.Rows.Count && _grid.Rows[e.RowIndex].Tag is EmployeeRecord emp)
            {
                OpenDetailsHub(emp);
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
        var stats = EmployeeDirectoryService.ComputeSummary(_allEmployees);
        _cardTotal.Value = stats.TotalEmployees.ToString();
        _cardActive.Value = stats.ActiveEmployees.ToString();
        _cardInactive.Value = stats.InactiveEmployees.ToString();
        _cardRecent.Value = stats.RecentlyHired.ToString();
    }

    private void BindRows()
    {
        var criteria = new EmployeeFilterCriteria(
            Query: _searchInput.Text,
            Company: _companyFilter.SelectedItem,
            Department: "All Departments",
            Status: _statusFilter.SelectedItem,
            EmploymentType: "All Types",
            PositionQuery: string.Empty,
            HiredFrom: null,
            HiredTo: null);

        _lastFiltered = EmployeeDirectoryService.Filter(_allEmployees, criteria);

        int totalPages = Math.Max(1, (int)Math.Ceiling(_lastFiltered.Count / (double)PageSize));
        _currentPage = Math.Max(1, Math.Min(_currentPage, totalPages));
        var pageRows = _lastFiltered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.Rows.Clear();
        foreach (var emp in pageRows)
        {
            int idx = _grid.Rows.Add(
                emp.FullName,
                emp.Phone,
                emp.Company,
                string.Empty,
                emp.Status,
                "⋮");
            _grid.Rows[idx].Tag = emp;
        }

        bool hasRows = pageRows.Count > 0;
        _grid.Visible = hasRows;
        _emptyState.Visible = !hasRows;

        _pagination.SetPageInfo(pageRows.Count, _lastFiltered.Count, _currentPage, totalPages);
    }

    private void Grid_CellClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.Rows[e.RowIndex].Tag is not EmployeeRecord emp)
        {
            return;
        }

        if (_grid.Columns[e.ColumnIndex].Name == "Action")
        {
            var menu = new ContextMenuStrip
            {
                Renderer = new MctMenuRenderer(),
                ShowImageMargin = false,
                BackColor = AppTheme.Colors.SurfaceWhite
            };
            menu.Items.Add("Edit", null, (_, _) => OpenEditEmployeeModal(emp));
            menu.Items.Add("View", null, (_, _) => OpenDetailsHub(emp));
            menu.Items.Add("Delete", null, (_, _) => DeleteEmployee(emp));
            var cellRect = _grid.GetCellDisplayRectangle(e.ColumnIndex, e.RowIndex, false);
            menu.Show(_grid, new Point(cellRect.Left, cellRect.Bottom));
        }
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
        var confirm = MessageBox.Show(
            FindForm(),
            $"Are you sure you want to delete {emp.FullName}?",
            "Delete Employee",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (confirm != DialogResult.Yes)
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
        var menu = new ContextMenuStrip
        {
            Renderer = new MctMenuRenderer(),
            ShowImageMargin = false,
            BackColor = AppTheme.Colors.SurfaceWhite,
            MinimumSize = new Size(anchor.Width, 0),
            MaximumSize = new Size(anchor.Width, 200)
        };

        var csvItem = new ToolStripMenuItem("Export as CSV (.csv)") { AutoSize = false, Size = new Size(anchor.Width - 2, 34) };
        csvItem.Click += (_, _) => ExportEmployeesCsv();

        var pdfItem = new ToolStripMenuItem("Export as PDF (.pdf)") { AutoSize = false, Size = new Size(anchor.Width - 2, 34) };
        pdfItem.Click += (_, _) => ExportEmployeesPdf();

        menu.Items.Add(csvItem);
        menu.Items.Add(pdfItem);
        menu.Show(anchor, new Point(0, anchor.Height + 4));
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

    private void Grid_CellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count || e.Graphics is null)
        {
            return;
        }

        if (_grid.Rows[e.RowIndex].Tag is not EmployeeRecord emp)
        {
            return;
        }

        e.PaintBackground(e.CellBounds, true);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var sfLeft = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };

        string colName = _grid.Columns[e.ColumnIndex].Name;
        if (colName == "Employee")
        {
            const int avatarSize = 40;
            var avatarRect = new Rectangle(e.CellBounds.X + 8, e.CellBounds.Y + (e.CellBounds.Height - avatarSize) / 2, avatarSize, avatarSize);
            using var avatarBrush = new SolidBrush(AppTheme.Colors.SurfaceOffDay);
            e.Graphics.FillEllipse(avatarBrush, avatarRect);

            using var initFont = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold);
            using var nameFont = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular);
            using var subFont = AppTheme.Typography.CreateFont(9f, FontStyle.Regular);
            using var primaryBrush = new SolidBrush(AppTheme.Colors.TextPrimary);
            using var mutedBrush = new SolidBrush(AppTheme.Colors.TextMuted);

            e.Graphics.DrawString(emp.Initials, initFont, primaryBrush, avatarRect, sfCenter);
            e.Graphics.DrawString(emp.FullName, nameFont, primaryBrush, new RectangleF(avatarRect.Right + 10, e.CellBounds.Y + 12, Math.Max(40, e.CellBounds.Width - 62), 20), sfLeft);
            e.Graphics.DrawString(emp.Email, subFont, mutedBrush, new RectangleF(avatarRect.Right + 10, e.CellBounds.Y + 34, Math.Max(40, e.CellBounds.Width - 62), 18), sfLeft);
            e.Handled = true;
        }
        else if (colName == "WorkingDays")
        {
            string[] dayLetters = ["S", "M", "T", "W", "T", "F", "S"];
            const int circleSize = 26;
            const int gap = 6;
            int totalWidth = dayLetters.Length * circleSize + (dayLetters.Length - 1) * gap;
            int startX = e.CellBounds.X + Math.Max(6, (e.CellBounds.Width - totalWidth) / 2);
            int y = e.CellBounds.Y + (e.CellBounds.Height - circleSize) / 2;

            using var dayFont = AppTheme.Typography.CreateFont(9f, FontStyle.Bold);
            using var activeBg = new SolidBrush(AppTheme.Colors.Primary);
            using var activeFg = new SolidBrush(AppTheme.Colors.AccentChipText);
            using var offBg = new SolidBrush(AppTheme.Colors.SurfaceOffDay);
            using var offFg = new SolidBrush(AppTheme.Colors.TextMuted);

            for (int i = 0; i < dayLetters.Length; i++)
            {
                bool active = i < emp.WorkingDays.Length && emp.WorkingDays[i];
                var circleRect = new Rectangle(startX + i * (circleSize + gap), y, circleSize, circleSize);
                e.Graphics.FillEllipse(active ? activeBg : offBg, circleRect);
                e.Graphics.DrawString(dayLetters[i], dayFont, active ? activeFg : offFg, circleRect, sfCenter);
            }

            e.Handled = true;
        }
        else if (colName == "Status")
        {
            (Color bg, Color fg) = emp.Status switch
            {
                "Active" => (AppTheme.Colors.StatusActiveBg, AppTheme.Colors.StatusActiveFg),
                "Inactive" => (AppTheme.Colors.SurfaceMuted, AppTheme.Colors.TextSecondary),
                _ => (AppTheme.Colors.StatusLateBg, AppTheme.Colors.StatusLateFg)
            };

            int pillW = Math.Min(90, e.CellBounds.Width - 12);
            var pillRect = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - pillW) / 2, e.CellBounds.Y + (e.CellBounds.Height - 24) / 2, pillW, 24);
            using var path = AppTheme.CreateRoundedRectPath(pillRect, 12);
            using var bgBrush = new SolidBrush(bg);
            using var fgBrush = new SolidBrush(fg);
            using var font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold);
            e.Graphics.FillPath(bgBrush, path);
            e.Graphics.DrawString(emp.Status, font, fgBrush, pillRect, sfCenter);
            e.Handled = true;
        }
        else if (colName == "Action")
        {
            using var dotBrush = new SolidBrush(AppTheme.Colors.TextSecondary);
            int cx = e.CellBounds.X + e.CellBounds.Width / 2 - 2;
            int cy = e.CellBounds.Y + e.CellBounds.Height / 2;
            e.Graphics.FillEllipse(dotBrush, cx, cy - 7, 4, 4);
            e.Graphics.FillEllipse(dotBrush, cx, cy - 2, 4, 4);
            e.Graphics.FillEllipse(dotBrush, cx, cy + 3, 4, 4);
            e.Handled = true;
        }
        else
        {
            string val = e.FormattedValue?.ToString() ?? string.Empty;
            using var font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular);
            using var brush = new SolidBrush(AppTheme.Colors.TextPrimary);
            e.Graphics.DrawString(val, font, brush, new RectangleF(e.CellBounds.X + 8, e.CellBounds.Y, Math.Max(20, e.CellBounds.Width - 16), e.CellBounds.Height), sfLeft);
            e.Handled = true;
        }
    }
}
