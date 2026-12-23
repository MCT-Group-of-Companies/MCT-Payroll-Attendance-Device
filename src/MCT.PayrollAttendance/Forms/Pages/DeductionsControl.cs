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
/// Deductions &amp; Contributions page: SSS, PhilHealth, Pag-IBIG, withholding tax, employee loans, cash advances, and other company deductions.
/// </summary>
public class DeductionsControl : UserControl
{
    private const int PageSize = 5;

    private sealed record DeductionRow(
        EmployeeRecord Employee,
        decimal Sss,
        decimal PhilHealth,
        decimal PagIbig,
        decimal Tax,
        decimal Loans,
        decimal CashAdvances,
        decimal OtherDeductions,
        decimal Total);

    private sealed class DeductionTableRow
    {
        public required string Employee { get; init; }
        public required string Sss { get; init; }
        public required string PhilHealth { get; init; }
        public required string PagIbig { get; init; }
        public required string Tax { get; init; }
        public required string Loans { get; init; }
        public required string CashAdvances { get; init; }
        public required string Other { get; init; }
        public required AntdUI.CellText Total { get; init; }
    }

    private List<DeductionRow> _rows = [];
    private readonly StatCard _cardSss;
    private readonly StatCard _cardPhilHealth;
    private readonly StatCard _cardPagIbig;
    private readonly StatCard _cardTax;
    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;

    private string _selectedCompany = "All Companies";
    private int _currentPage = 1;

    public DeductionsControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);

        // Action Bar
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

        var btnAddDeduction = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "+ Add Loan / Advance",
            Size = new Size(180, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnAddDeduction.Click += (_, _) =>
        {
            using var modal = new ManageDeductionModal();
            if (modal.ShowDialog(FindForm()) == DialogResult.OK)
            {
                RebuildRows();
                BindRows();
            }
        };

        var btnExport = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Export Remittances",
            LeadingIcon = AppButtonIcon.Export,
            Size = new Size(184, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
        };
        btnExport.Click += (_, _) => ExportCsv();

        var supCompanyFilter = FilterDropdown.CreateSupervisorCompanyFilter(this, height: 36);
        if (supCompanyFilter is not null)
        {
            actionFlow.Controls.Add(supCompanyFilter);
        }
        actionFlow.Controls.Add(btnAddDeduction);
        actionFlow.Controls.Add(btnExport);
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

        _cardSss = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0), Title = "Total SSS", Subtext = "Employee share", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardPhilHealth = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(4, 0, 6, 0), Title = "Total PhilHealth", Subtext = "Monthly contribution", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardPagIbig = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 4, 0), Title = "Total Pag-IBIG", Subtext = "Mandatory HDMF", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimaryDeep };
        _cardTax = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(10, 0, 0, 0), Title = "Withholding Tax", Subtext = "BIR statutory tax", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.ErrorBorder };

        kpiRow.Controls.Add(_cardSss, 0, 0);
        kpiRow.Controls.Add(_cardPhilHealth, 1, 0);
        kpiRow.Controls.Add(_cardPagIbig, 2, 0);
        kpiRow.Controls.Add(_cardTax, 3, 0);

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
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Sss", "SSS", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("PhilHealth", "PHILHEALTH", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("PagIbig", "PAG-IBIG", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Tax", "TAX", AntdUI.ColumnAlign.Left) { Width = "8%", Ellipsis = true },
            new AntdUI.Column("Loans", "LOANS", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("CashAdvances", "ADVANCES", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Other", "OTHER", AntdUI.ColumnAlign.Left) { Width = "8%", Ellipsis = true },
            new AntdUI.Column("Total", "TOTAL", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true }
        ];

        _emptyState = new EmptyState
        {
            Title = "No deduction records found",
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

        RebuildRows();
        BindRows();
    }

    private void RebuildRows()
    {
        var cfg = PayrollConfigStore.Shared.Current;
        _rows = CompanyScopeLoader.LoadActiveCompanyEmployeesSync(Permission.ManageDeductions)
            .Where(e => e.Status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            .Select(e =>
            {
                decimal sss = EmployeeDirectoryService.GetSssContribution(e);
                decimal ph = EmployeeDirectoryService.GetPhilHealthContribution(e);
                decimal pi = EmployeeDirectoryService.GetPagIbigContribution(e);
                decimal tax = cfg.EnableWithholdingTax
                    ? Math.Max(0m, Math.Round((e.BasicSalary + e.Allowances - cfg.TaxExemptMonthlyThreshold) * cfg.WithholdingTaxRate, 2))
                    : 0m;
                var (loans, advances, other) = DeductionStore.Shared.GetTotalsForEmployee(e.EmployeeId);
                decimal total = sss + ph + pi + tax + loans + advances + other;
                return new DeductionRow(e, sss, ph, pi, tax, loans, advances, other, total);
            }).ToList();

        _cardSss.Value = $"₱{_rows.Sum(r => r.Sss):N0}";
        _cardPhilHealth.Value = $"₱{_rows.Sum(r => r.PhilHealth):N0}";
        _cardPagIbig.Value = $"₱{_rows.Sum(r => r.PagIbig):N0}";
        _cardTax.Value = $"₱{_rows.Sum(r => r.Tax):N0}";
    }

    private List<DeductionRow> GetFiltered()
    {
        string q = _searchInput.Text.Trim();
        return _rows.Where(r =>
            (_selectedCompany == "All Companies" || r.Employee.Company == _selectedCompany) &&
            (string.IsNullOrEmpty(q) ||
             r.Employee.FullName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             r.Employee.EmployeeId.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private void BindRows()
    {
        var filtered = GetFiltered();
        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Max(1, Math.Min(_currentPage, totalPages));
        var pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.DataSource = pageRows.Select(r => new DeductionTableRow
        {
            Employee = $"{r.Employee.FullName} ({r.Employee.EmployeeId})",
            Sss = $"₱{r.Sss:N2}",
            PhilHealth = $"₱{r.PhilHealth:N2}",
            PagIbig = $"₱{r.PagIbig:N2}",
            Tax = $"₱{r.Tax:N2}",
            Loans = $"₱{r.Loans:N2}",
            CashAdvances = $"₱{r.CashAdvances:N2}",
            Other = $"₱{r.OtherDeductions:N2}",
            Total = new AntdUI.CellText($"₱{r.Total:N2}")
            {
                Fore = AppTheme.Colors.ErrorText,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
            }
        }).ToList();
        _grid.Visible = pageRows.Count > 0;
        _emptyState.Visible = pageRows.Count == 0;
        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages, "deduction records");
    }

    private void ExportCsv()
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"MCT_Deductions_{DateTime.Now:yyyyMMdd}.csv"
        };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK) return;

        var sb = new StringBuilder();
        sb.AppendLine("EmployeeId,FullName,Company,SSS,PhilHealth,PagIBIG,Tax,Loans,CashAdvances,OtherDeductions,Total");
        foreach (var r in GetFiltered())
        {
            sb.AppendLine($"\"{r.Employee.EmployeeId}\",\"{r.Employee.FullName}\",\"{r.Employee.Company}\",{r.Sss},{r.PhilHealth},{r.PagIbig},{r.Tax},{r.Loans},{r.CashAdvances},{r.OtherDeductions},{r.Total}");
        }
        File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
        MessageBox.Show(FindForm(), "Deductions remittance exported successfully.", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
