using System.Drawing.Drawing2D;
using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Operations;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Payroll Processing page: workflow actions, summary KPIs, company/search filters, and payroll calculation table.
/// </summary>
public class PayrollProcessingControl : UserControl
{
    private const int PageSize = 5;

    private sealed class PayrollItem
    {
        public required EmployeeRecord Employee { get; init; }
        public decimal GrossPay { get; set; }
        public decimal Deductions { get; set; }
        public decimal NetPay { get; set; }
        public decimal OvertimePay { get; set; }
        public decimal AttendanceDeduction { get; set; }
        public decimal StatutoryDeductions { get; set; }
        public int AdvanceDays { get; set; }
        public decimal AdvancePay { get; set; }
        public decimal BonusPay { get; set; }
        public string Remarks { get; set; } = string.Empty;
        public string Status { get; set; } = "Calculated";
        public bool IsSelected { get; set; }
    }

    private sealed class PayrollTableRow
    {
        public required PayrollItem Source { get; init; }
        public bool Select
        {
            get => Source.IsSelected;
            set => Source.IsSelected = value;
        }
        public required string Employee { get; init; }
        public required string Company { get; init; }
        public required string Basic { get; init; }
        public required string Gross { get; init; }
        public required string Deductions { get; init; }
        public required AntdUI.CellText Net { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private List<PayrollItem> _items;
    private readonly FilterDropdown _periodFilter;
    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly AntdUI.Table _grid;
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
            Height = 50,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 8)
        };

        var periods = PayrollConfigStore.Shared.GetPeriods();
        _periodFilter = new FilterDropdown
        {
            Size = new Size(235, 38),
            Location = new Point(AppTheme.Spacing.PagePadding, 0)
        };
        _periodFilter.SetItems(periods.Select(p => p.Label).ToArray(), periods.FirstOrDefault()?.Label);
        _periodFilter.SelectedItemChanged += (_, _) =>
        {
            _items = BuildPayrollItems();
            RefreshSummaryCards();
            BindRows();
        };
        actionBar.Controls.Add(_periodFilter);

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
            if (!ConfirmModal.Show(
                FindForm(),
                "Recalculate Payroll",
                "Recalculating will reset any manual or advanced payroll edits back to current attendance and salary defaults.",
                confirmText: "Recalculate"))
            {
                return;
            }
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
        btnApprove.Click += async (_, _) =>
        {
            int pendingCount = _items.Count(i => i.Status == "Calculated");
            if (pendingCount == 0)
            {
                MessageBox.Show(FindForm(), "All payroll records are already approved or advanced.", "Payroll Approved", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!ConfirmModal.Show(
                FindForm(),
                "Approve & Process Payroll",
                $"Approve payroll for {pendingCount} employee(s) and queue the batch for payslip generation?",
                confirmText: "Approve & Process"))
            {
                return;
            }
            if (!AppSession.ActiveCompanyId.HasValue)
            {
                MessageBox.Show(FindForm(), "No active company selected.", "Access Denied", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var auditRes = await AppServices.Operations.RecordPayrollGeneratedAsync(
                AppSession.SessionToken,
                AppSession.ActiveCompanyId.Value,
                DateTime.Today.ToString("MMMM yyyy"),
                _items.Count,
                _items.Sum(i => i.NetPay));
            if (AppServices.HandleAuthorizationFailure(auditRes, FindForm()))
            {
                return;
            }
            foreach (var item in _items.Where(i => i.Status != "Advanced")) item.Status = "Approved";
            RefreshSummaryCards();
            BindRows();
            MessageBox.Show(FindForm(), "Payroll batch has been approved and queued for payslip generation.", "Payroll Approved", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var supCompanyFilter = FilterDropdown.CreateSupervisorCompanyFilter(this, height: 36);
        if (supCompanyFilter is not null)
        {
            actionFlow.Controls.Add(supCompanyFilter);
        }
        actionFlow.Controls.Add(btnExport);
        actionFlow.Controls.Add(btnCalculate);
        actionFlow.Controls.Add(btnApprove);
        actionBar.Controls.Add(actionFlow);

        // Summary KPI Row
        var kpiRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 138,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 10)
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
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0f));

        _searchInput = new SearchInput
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 12, 0),
            PlaceholderText = "Search employee name or ID..."
        };
        _searchInput.SearchTextChanged += (_, _) => { _currentPage = 1; BindRows(); };

        _companyFilter = new FilterDropdown { Dock = DockStyle.Fill };
        _companyFilter.SetItems([AppSession.ActiveCompanyName ?? "Active Company"], AppSession.ActiveCompanyName ?? "Active Company");
        _companyFilter.Visible = false;
        _companyFilter.SelectedItemChanged += (_, val) => { _selectedCompany = val; _currentPage = 1; BindRows(); };

        toolbar.Controls.Add(_searchInput, 0, 0);
        toolbar.Controls.Add(_companyFilter, 1, 0);

        // Grid
        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite, Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 0) };
        _grid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.ColumnCheck("Select") { Width = "5%" },
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Company", "COMPANY", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Basic", "BASIC", AntdUI.ColumnAlign.Left) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Gross", "GROSS", AntdUI.ColumnAlign.Left) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Deductions", "DEDUCT.", AntdUI.ColumnAlign.Left) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Net", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "12%" },
            new AntdUI.Column("Action", "EDIT", AntdUI.ColumnAlign.Center) { Width = "8%" }
        ];

        _grid.CheckedOverallChanged += (_, e) =>
        {
            foreach (var item in GetFiltered())
            {
                item.IsSelected = e.Value == CheckState.Checked;
            }
            BindRows();
        };
        _grid.CellButtonClick += (_, e) =>
        {
            if (e.Record is PayrollTableRow row)
            {
                OpenEditPayrollModal(row.Source);
            }
        };
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is PayrollTableRow row)
            {
                OpenEditPayrollModal(row.Source);
            }
        };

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
        bool allApproved = _items.All(i => i.Status is "Approved" or "Advanced");
        int advancedCount = _items.Count(i => i.Status == "Advanced");
        _cardStatus.Value = allApproved ? "Approved" : (advancedCount > 0 ? $"{advancedCount} Advanced" : "Review");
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

        _grid.DataSource = pageRows.Select(item => new PayrollTableRow
        {
            Source = item,
            Employee = $"{item.Employee.FullName} ({item.Employee.EmployeeId})",
            Company = item.Employee.Company,
            Basic = $"₱{item.Employee.BasicSalary:N0}",
            Gross = item.AdvanceDays > 0 ? $"₱{item.GrossPay:N2} (+{item.AdvanceDays}d adv)" : $"₱{item.GrossPay:N2}",
            Deductions = $"₱{item.Deductions:N2}",
            Net = new AntdUI.CellText($"₱{item.NetPay:N2}")
            {
                Fore = AppTheme.Colors.TextDark,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
            },
            Status = MctTableHelper.CreateStatusTag(item.Status),
            Action = new AntdUI.CellLink("edit", "Edit")
        }).ToList();
        _grid.Visible = pageRows.Count > 0;
        _emptyState.Visible = pageRows.Count == 0;
        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages, "payroll records");
    }

    private List<PayrollItem> GetExportTargets()
    {
        var filtered = GetFiltered();
        var selected = filtered.Where(i => i.IsSelected).ToList();
        return selected.Count > 0 ? selected : filtered;
    }

    private void ShowExportMenu(Control anchor)
    {
        PopupMenuHelper.Show(
            anchor,
            new Point(0, anchor.Height + 4),
            ("Export as CSV (.csv)", ExportCsv),
            ("Export as PDF (.pdf)", ExportPdf));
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

    private void OpenEditPayrollModal(PayrollItem item)
    {
        using var modal = new EditPayrollModal(
            item.Employee,
            item.StatutoryDeductions,
            item.AdvanceDays,
            item.OvertimePay,
            item.BonusPay,
            item.AttendanceDeduction,
            item.Status == "Advanced",
            item.Remarks);

        if (modal.ShowDialog(FindForm()) == DialogResult.OK && modal.Result is { } res)
        {
            item.AdvanceDays = res.AdvanceDays;
            item.AdvancePay = res.AdvancePay;
            item.OvertimePay = res.OvertimePay;
            item.BonusPay = res.BonusPay;
            item.AttendanceDeduction = res.OtherDeductions;
            item.GrossPay = res.GrossPay;
            item.Deductions = res.Deductions;
            item.NetPay = res.NetPay;
            item.Remarks = res.Remarks;
            item.Status = res.IsAdvanced ? "Advanced" : "Calculated";

            RefreshSummaryCards();
            BindRows();
        }
    }

    private static List<PayrollItem> BuildPayrollItems()
    {
        var cfg = PayrollConfigStore.Shared.Current;
        var scopedEmployees = CompanyScopeLoader.LoadActiveCompanyEmployeesSync(Permission.ManagePayroll);
        var scopedAttendance = CompanyScopeLoader.LoadActiveCompanyAttendanceSync();

        return scopedEmployees
            .Where(e => e.Status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            .Select(e =>
            {
                var empAtt = scopedAttendance.Where(a =>
                    a.EmployeeId.Equals(e.EmployeeId, StringComparison.OrdinalIgnoreCase)
                    || a.EmployeeName.Equals(e.FullName, StringComparison.OrdinalIgnoreCase));
                var attendance = CompanyScopeLoader.ComputeAttendanceSummary(empAtt);
                var (overtimePay, attendanceDeduction) = ComputeAttendancePayAdjustments(e.BasicSalary, attendance);

                decimal gross = e.BasicSalary + e.Allowances + overtimePay;
                decimal sss = EmployeeDirectoryService.GetSssContribution(e);
                decimal ph = EmployeeDirectoryService.GetPhilHealthContribution(e);
                decimal pi = EmployeeDirectoryService.GetPagIbigContribution(e);
                decimal statutory = sss + ph + pi;
                decimal tax = cfg.EnableWithholdingTax
                    ? Math.Max(0m, Math.Round((gross - cfg.TaxExemptMonthlyThreshold) * cfg.WithholdingTaxRate, 2))
                    : 0m;
                var (loans, advances, otherDed) = DeductionStore.Shared.GetTotalsForEmployee(e.EmployeeId);
                decimal ded = statutory + tax + attendanceDeduction + loans + advances + otherDed;
                return new PayrollItem
                {
                    Employee = e,
                    GrossPay = gross,
                    Deductions = ded,
                    NetPay = Math.Max(0m, gross - ded),
                    OvertimePay = overtimePay,
                    AttendanceDeduction = attendanceDeduction + loans + advances + otherDed,
                    StatutoryDeductions = statutory,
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

        var cfg = PayrollConfigStore.Shared.Current;
        decimal dailyRate = basicSalary / cfg.WorkingDaysPerMonth;
        decimal hourlyRate = dailyRate / cfg.HoursPerDay;

        decimal overtimePay = Math.Round((attendance.TotalOvertimeMinutes / 60m) * hourlyRate * cfg.OvertimeRateMultiplier, 2);
        decimal lateDeduction = (attendance.TotalLateMinutes / 60m) * hourlyRate * cfg.LateDeductionMultiplier;
        decimal undertimeDeduction = (attendance.TotalUndertimeMinutes / 60m) * hourlyRate * cfg.UndertimeDeductionMultiplier;
        decimal absentDeduction = attendance.AbsentDays * dailyRate;
        decimal attendanceDeduction = Math.Round(lateDeduction + undertimeDeduction + absentDeduction, 2);

        return (overtimePay, attendanceDeduction);
    }
}
