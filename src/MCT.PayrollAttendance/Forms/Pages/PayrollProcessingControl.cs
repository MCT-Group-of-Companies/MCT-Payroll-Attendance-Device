using System.Drawing.Drawing2D;
using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Payroll Processing page: workflow actions, summary KPIs, company/search filters, and payroll calculation table.
/// </summary>
public class PayrollProcessingControl : UserControl
{
    private const int PageSize = 8;

    private sealed class PayrollItem
    {
        public required EmployeeRecord Employee { get; init; }
        public decimal GrossPay { get; set; }
        public decimal Deductions { get; set; }
        public decimal NetPay { get; set; }
        public decimal OvertimePay { get; set; }
        public decimal AttendanceDeduction { get; set; }
        public string Status { get; set; } = "Calculated";
        public bool IsSelected { get; set; }
    }

    private List<PayrollItem> _items;
    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly StyledDataGridView _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private readonly StatCard _cardGross;
    private readonly StatCard _cardDeductions;
    private readonly StatCard _cardNet;
    private readonly StatCard _cardStatus;

    private string _selectedCompany = "All Companies";
    private int _currentPage = 1;

    public PayrollProcessingControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);

        _items = BuildPayrollItems();

        // Action bar
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 8)
        };

        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };

        var btnExport = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Export Payroll",
            LeadingIcon = AppButtonIcon.Export,
            ShowDropdownChevron = true,
            Size = new Size(174, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnExport.Click += (_, _) => ShowExportMenu(btnExport);

        var btnCalculate = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Recalculate",
            Size = new Size(124, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnCalculate.Click += (_, _) =>
        {
            _items = BuildPayrollItems();
            RefreshSummaryCards();
            BindRows();
        };

        var btnApprove = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Approve & Process",
            Size = new Size(164, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
        };
        btnApprove.Click += (_, _) =>
        {
            foreach (var item in _items) item.Status = "Approved";
            RefreshSummaryCards();
            BindRows();
            MessageBox.Show(FindForm(), "Payroll batch has been approved and queued for payslip generation.", "Payroll Approved", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        actionFlow.Controls.Add(btnExport);
        actionFlow.Controls.Add(btnCalculate);
        actionFlow.Controls.Add(btnApprove);
        actionBar.Controls.Add(actionFlow);

        // Summary KPI Row
        var kpiRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 132,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 12)
        };
        for (int i = 0; i < 4; i++) kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        kpiRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _cardGross = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0), Title = "Total Gross Pay", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardDeductions = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(4, 0, 6, 0), Title = "Total Deductions", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.ErrorBorder };
        _cardNet = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 4, 0), Title = "Total Net Pay", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardStatus = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(10, 0, 0, 0), Title = "Batch Status", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimaryDeep };

        kpiRow.Controls.Add(_cardGross, 0, 0);
        kpiRow.Controls.Add(_cardDeductions, 1, 0);
        kpiRow.Controls.Add(_cardNet, 2, 0);
        kpiRow.Controls.Add(_cardStatus, 3, 0);

        // Toolbar
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 56,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 4, AppTheme.Spacing.PagePadding, 10)
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164f + AppTheme.Spacing.PagePadding));

        _searchInput = new SearchInput
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 12, 0),
            PlaceholderText = "Search employee name or ID..."
        };
        _searchInput.SearchTextChanged += (_, _) => { _currentPage = 1; BindRows(); };

        _companyFilter = new FilterDropdown { Dock = DockStyle.Fill };
        _companyFilter.SetItems(["All Companies", "MCT Hotel", "MCT Corp", "MCT Tech", "MCT Logistics"], "All Companies");
        _companyFilter.SelectedItemChanged += (_, val) => { _selectedCompany = val; _currentPage = 1; BindRows(); };

        toolbar.Controls.Add(_searchInput, 0, 0);
        toolbar.Controls.Add(_companyFilter, 1, 0);

        // Grid
        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        _grid = new StyledDataGridView
        {
            Dock = DockStyle.Fill,
            HeaderBackColor = AppTheme.Colors.PrimarySolid,
            HeaderForeColor = Color.White,
            ColumnHeadersHeight = AppTheme.Spacing.TableHeaderCompactHeight,
            ReadOnly = true
        };
        _grid.HandleCreated += (_, _) => _grid.ClearSelection();

        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Select", HeaderText = string.Empty, FillWeight = 5 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Employee", HeaderText = "EMPLOYEE", FillWeight = 22 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Company", HeaderText = "COMPANY", FillWeight = 13 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Basic", HeaderText = "BASIC + ALLOW.", FillWeight = 16 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Gross", HeaderText = "GROSS PAY", FillWeight = 13 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Deductions", HeaderText = "DEDUCTIONS", FillWeight = 13 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Net", HeaderText = "NET PAY", FillWeight = 13 });
        var colStatus = new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "STATUS", FillWeight = 11 };
        colStatus.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        _grid.Columns.Add(colStatus);

        _grid.HeaderCheckboxChanged += (_, checkedAll) =>
        {
            foreach (var item in GetFiltered())
            {
                item.IsSelected = checkedAll;
            }
            BindRows();
        };
        _grid.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && _grid.Columns[e.ColumnIndex].Name == "Select" && _grid.Rows[e.RowIndex].Tag is PayrollItem item)
            {
                item.IsSelected = !item.IsSelected;
                _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value = item.IsSelected;
                _grid.InvalidateCell(e.ColumnIndex, e.RowIndex);
            }
        };
        _grid.CellPainting += Grid_CellPainting;

        _emptyState = new EmptyState
        {
            Title = "No payroll records found",
            Description = "Try clearing your search or company filter.",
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
            Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, 0)
        };
        _pagination.PageChanged += (_, page) => { _currentPage = page; BindRows(); };

        Controls.Add(gridHost);
        Controls.Add(toolbar);
        Controls.Add(kpiRow);
        Controls.Add(actionBar);
        Controls.Add(_pagination);

        RefreshSummaryCards();
        BindRows();
    }

    private void RefreshSummaryCards()
    {
        _cardGross.Value = $"₱{_items.Sum(i => i.GrossPay):N0}";
        _cardGross.Subtext = $"{_items.Count} active employees";
        _cardDeductions.Value = $"₱{_items.Sum(i => i.Deductions):N0}";
        _cardDeductions.Subtext = "SSS, PhilHealth, Pag-IBIG, Tax";
        _cardNet.Value = $"₱{_items.Sum(i => i.NetPay):N0}";
        _cardNet.Subtext = "May 1 – May 15, 2025";
        bool allApproved = _items.All(i => i.Status == "Approved");
        _cardStatus.Value = allApproved ? "Approved" : "Review";
        _cardStatus.Subtext = allApproved ? "Ready for payslips" : "Awaiting final approval";
    }

    private List<PayrollItem> GetFiltered()
    {
        string q = _searchInput.Text.Trim();
        return _items.Where(i =>
            (_selectedCompany == "All Companies" || i.Employee.Company == _selectedCompany) &&
            (string.IsNullOrEmpty(q) ||
             i.Employee.FullName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             i.Employee.EmployeeId.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private void BindRows()
    {
        var filtered = GetFiltered();
        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Max(1, Math.Min(_currentPage, totalPages));
        var pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.Rows.Clear();
        foreach (var item in pageRows)
        {
            int idx = _grid.Rows.Add(
                item.IsSelected,
                item.Employee.FullName,
                item.Employee.Company,
                $"₱{item.Employee.BasicSalary:N0} + ₱{item.Employee.Allowances:N0}",
                $"₱{item.GrossPay:N2}",
                $"₱{item.Deductions:N2}",
                $"₱{item.NetPay:N2}",
                item.Status);
            _grid.Rows[idx].Tag = item;
        }
        _grid.ClearSelection();
        _grid.Visible = pageRows.Count > 0;
        _emptyState.Visible = pageRows.Count == 0;
        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages, "payroll records");
    }

    private void Grid_CellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.Graphics is null || _grid.Rows[e.RowIndex].Tag is not PayrollItem item)
        {
            return;
        }

        using var bgBrush = new SolidBrush(AppTheme.Colors.SurfaceWhite);
        e.Graphics.FillRectangle(bgBrush, e.CellBounds);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var sfLeft = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };

        string col = _grid.Columns[e.ColumnIndex].Name;
        if (col == "Employee")
        {
            using var nameFont = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular);
            using var idFont = AppTheme.Typography.CreateFont(9f, FontStyle.Regular);
            using var primaryBrush = new SolidBrush(AppTheme.Colors.TextPrimary);
            using var mutedBrush = new SolidBrush(AppTheme.Colors.TextMuted);
            e.Graphics.DrawString(item.Employee.FullName, nameFont, primaryBrush, new RectangleF(e.CellBounds.X + 12, e.CellBounds.Y + 12, e.CellBounds.Width - 20, 22), sfLeft);
            e.Graphics.DrawString($"{item.Employee.EmployeeId} · {item.Employee.Position}", idFont, mutedBrush, new RectangleF(e.CellBounds.X + 12, e.CellBounds.Y + 34, e.CellBounds.Width - 20, 18), sfLeft);
            e.Handled = true;
        }
        else if (col == "Status")
        {
            bool approved = item.Status == "Approved";
            Color bg = approved ? AppTheme.Colors.StatusActiveBg : AppTheme.Colors.SurfaceInput;
            Color fg = approved ? AppTheme.Colors.StatusActiveFg : AppTheme.Colors.PrimaryDeep;
            int pillW = Math.Min(96, e.CellBounds.Width - 12);
            var pillRect = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - pillW) / 2, e.CellBounds.Y + (e.CellBounds.Height - 24) / 2, pillW, 24);
            using var path = AppTheme.CreateRoundedRectPath(pillRect, 12);
            using var pBrush = new SolidBrush(bg);
            using var fBrush = new SolidBrush(fg);
            using var font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold);
            e.Graphics.FillPath(pBrush, path);
            e.Graphics.DrawString(item.Status, font, fBrush, pillRect, sfCenter);
            e.Handled = true;
        }
        else
        {
            string val = e.FormattedValue?.ToString() ?? string.Empty;
            using var font = AppTheme.Typography.CreateFont(10.5f, col == "Net" ? FontStyle.Bold : FontStyle.Regular);
            using var brush = new SolidBrush(col == "Net" ? AppTheme.Colors.TextDark : AppTheme.Colors.TextPrimary);
            e.Graphics.DrawString(val, font, brush, new RectangleF(e.CellBounds.X + 10, e.CellBounds.Y, Math.Max(20, e.CellBounds.Width - 20), e.CellBounds.Height), sfLeft);
            e.Handled = true;
        }
    }

    private List<PayrollItem> GetExportTargets()
    {
        var filtered = GetFiltered();
        var selected = filtered.Where(i => i.IsSelected).ToList();
        return selected.Count > 0 ? selected : filtered;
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
        csvItem.Click += (_, _) => ExportCsv();

        var pdfItem = new ToolStripMenuItem("Export as PDF (.pdf)") { AutoSize = false, Size = new Size(anchor.Width - 2, 34) };
        pdfItem.Click += (_, _) => ExportPdf();

        menu.Items.Add(csvItem);
        menu.Items.Add(pdfItem);
        menu.Show(anchor, new Point(0, anchor.Height + 4));
    }

    private void ExportCsv()
    {
        var targets = GetExportTargets();
        using var sfd = new SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"MCT_Payroll_{DateTime.Now:yyyyMMdd}.csv"
        };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK) return;

        var sb = new StringBuilder();
        sb.AppendLine("EmployeeId,FullName,Company,BasicSalary,Allowances,GrossPay,Deductions,NetPay,Status");
        foreach (var item in targets)
        {
            sb.AppendLine($"\"{item.Employee.EmployeeId}\",\"{item.Employee.FullName}\",\"{item.Employee.Company}\",{item.Employee.BasicSalary},{item.Employee.Allowances},{item.GrossPay},{item.Deductions},{item.NetPay},\"{item.Status}\"");
        }
        File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
        MessageBox.Show(FindForm(), $"Exported {targets.Count} payroll record(s) to CSV.", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ExportPdf()
    {
        var targets = GetExportTargets();
        using var sfd = new SaveFileDialog
        {
            Filter = "PDF files (*.pdf)|*.pdf",
            FileName = $"MCT_Payroll_{DateTime.Now:yyyyMMdd}.pdf"
        };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK) return;

        WritePayrollPdf(sfd.FileName, targets);
        MessageBox.Show(FindForm(), $"Exported {targets.Count} payroll record(s) to PDF.", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static void WritePayrollPdf(string path, IReadOnlyList<PayrollItem> rows)
    {
        static string Esc(string value) => value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);

        var pages = new List<string>();
        const int rowsPerPage = 30;
        int totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)rowsPerPage));

        for (int p = 0; p < totalPages; p++)
        {
            var sb = new StringBuilder();
            sb.AppendLine("BT");
            sb.AppendLine("/F2 16 Tf 40 755 Td (MCT Payroll Attendance - Payroll Summary) Tj");
            sb.AppendLine($"/F1 9 Tf 0 -16 Td (Generated {DateTime.Now:yyyy-MM-dd HH:mm} | Records: {rows.Count} | Page {p + 1} of {totalPages}) Tj");
            sb.AppendLine("/F2 9 Tf 0 -24 Td (Employee) Tj 150 0 Td (Company) Tj 85 0 Td (Gross Pay) Tj 85 0 Td (Deductions) Tj 85 0 Td (Net Pay) Tj 75 0 Td (Status) Tj");
            sb.AppendLine("ET");
            sb.AppendLine("0.85 w 40 708 m 555 708 l S");

            sb.AppendLine("BT /F1 9 Tf 40 692 Td");
            foreach (var item in rows.Skip(p * rowsPerPage).Take(rowsPerPage))
            {
                string name = Esc(item.Employee.FullName.Length > 24 ? item.Employee.FullName[..24] : item.Employee.FullName);
                string comp = Esc(item.Employee.Company);
                string gross = Esc($"PHP {item.GrossPay:N2}");
                string ded = Esc($"PHP {item.Deductions:N2}");
                string net = Esc($"PHP {item.NetPay:N2}");
                string status = Esc(item.Status);
                sb.AppendLine($"({name}) Tj 150 0 Td ({comp}) Tj 85 0 Td ({gross}) Tj 85 0 Td ({ded}) Tj 85 0 Td ({net}) Tj 75 0 Td ({status}) Tj");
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

    private static List<PayrollItem> BuildPayrollItems()
    {
        return EmployeeDirectoryService.CreateDefaultEmployees()
            .Where(e => e.Status == "Active")
            .Select(e =>
            {
                var attendance = AttendanceStore.Shared.ComputeEmployeeSummary(e.EmployeeId, e.FullName);
                var (overtimePay, attendanceDeduction) = ComputeAttendancePayAdjustments(e.BasicSalary, attendance);

                decimal gross = e.BasicSalary + e.Allowances + overtimePay;
                decimal sss = Math.Round(e.BasicSalary * 0.045m, 2);
                decimal ph = Math.Round(e.BasicSalary * 0.025m, 2);
                decimal pi = 200m;
                decimal tax = Math.Max(0m, Math.Round((gross - 20833m) * 0.15m, 2));
                decimal ded = sss + ph + pi + tax + attendanceDeduction;
                return new PayrollItem
                {
                    Employee = e,
                    GrossPay = gross,
                    Deductions = ded,
                    NetPay = Math.Max(0m, gross - ded),
                    OvertimePay = overtimePay,
                    AttendanceDeduction = attendanceDeduction,
                    Status = "Calculated"
                };
            }).ToList();
    }

    public static (decimal OvertimePay, decimal AttendanceDeduction) ComputeAttendancePayAdjustments(
        decimal basicSalary,
        AttendanceSummaryStats attendance)
    {
        if (basicSalary <= 0)
        {
            return (0m, 0m);
        }

        decimal dailyRate = basicSalary / 22m;
        decimal hourlyRate = dailyRate / 8m;

        decimal overtimePay = Math.Round((attendance.TotalOvertimeMinutes / 60m) * hourlyRate * 1.25m, 2);
        decimal lateDeduction = (attendance.TotalLateMinutes / 60m) * hourlyRate;
        decimal absentDeduction = attendance.AbsentDays * dailyRate;
        decimal attendanceDeduction = Math.Round(lateDeduction + absentDeduction, 2);

        return (overtimePay, attendanceDeduction);
    }
}
