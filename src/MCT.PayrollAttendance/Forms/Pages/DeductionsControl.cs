using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Deductions of one cutoff, taken from the same payroll the Payroll page shows, plus employee loans and cash advances.
/// </summary>
public class DeductionsControl : UserControl, IRefreshablePage
{
    private const int PageSize = 5;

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

    private readonly PayrollPeriodLoader _payroll;
    private readonly StatCard _cardSss;
    private readonly StatCard _cardPhilHealth;
    private readonly StatCard _cardPagIbig;
    private readonly StatCard _cardTax;
    private readonly SearchInput _searchInput;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private int _currentPage = 1;

    public Task RefreshDataAsync() => _payroll.RefreshAsync();

    public DeductionsControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);

        _payroll = new PayrollPeriodLoader(this, () =>
        {
            _currentPage = 1;
            ShowSheet();
        });
        Panel actionBar = UiKit.ActionBar(
            _payroll.Picker,
            FilterDropdown.CreateSupervisorCompanyFilter(this),
            UiKit.Button("Loans & Bonds", AppButtonVariant.SecondaryOutline, async () =>
            {
                using var modal = new LoansModal();
                modal.ShowDialog(FindForm());
                if (modal.HasChanges)
                {
                    await _payroll.ReloadAsync();
                }
            }),
            UiKit.Button("Export Remittances", AppButtonVariant.CompactAction, ExportCsv));

        _cardSss = new StatCard { Title = "Total SSS", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardPhilHealth = new StatCard { Title = "Total PhilHealth", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardPagIbig = new StatCard { Title = "Total Pag-IBIG", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimaryDeep };
        _cardTax = new StatCard { Title = "Withholding Tax", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.ErrorBorder };

        _searchInput = new SearchInput { Dock = DockStyle.Fill, PlaceholderText = "Search employee name or ID..." };
        _searchInput.SearchTextChanged += (_, _) => { _currentPage = 1; BindRows(); };

        _grid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Sss", "SSS", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("PhilHealth", "PHILHEALTH", AntdUI.ColumnAlign.Left) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("PagIbig", "PAG-IBIG", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Tax", "TAX", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Loans", "LOANS", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("CashAdvances", "ADVANCES", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Other", "OTHER", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Total", "TOTAL", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true }
        ];
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is DeductionTableRow row)
            {
                RowSummaryModal.Show(
                    FindForm(),
                    "Deduction Summary",
                    null,
                    ("Employee", row.Employee),
                    ("SSS", row.Sss),
                    ("PhilHealth", row.PhilHealth),
                    ("Pag-IBIG", row.PagIbig),
                    ("Withholding Tax", row.Tax),
                    ("Loans", row.Loans),
                    ("Cash Advances", row.CashAdvances),
                    ("Other Deductions", row.Other),
                    ("Total Deductions", row.Total?.Text ?? "—"));
            }
        };
        _emptyState = new EmptyState { ActionText = string.Empty, Visible = false };
        _pagination = new PaginationBar
        {
            Dock = DockStyle.Bottom,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, 0)
        };
        _pagination.PageChanged += (_, page) => { _currentPage = page; BindRows(); };

        PageLayout.Fill(this, actionBar, [_cardSss, _cardPhilHealth, _cardPagIbig, _cardTax], _searchInput, _pagination, _grid, _emptyState);
        ShowSheet();
        _payroll.Start();
    }

    private static decimal Other(PayrollResult pay) => pay.OtherLoans + pay.CompanyDeductions;

    /// <summary>Absences and lates are lost pay, not a remittance or a debt, so they stay on the Payroll page.</summary>
    private static decimal TotalOf(PayrollResult pay) => pay.TotalDeductions - pay.AttendanceDeduction;

    private static decimal Employer(PayrollResult pay, string code) => pay.Lines.Where(l => l.Code == code).Sum(l => l.Amount);

    private void ShowSheet()
    {
        IReadOnlyList<PayrollRow> rows = _payroll.Sheet?.Rows ?? [];
        string EmployerTotal(string code) => $"Employer share {UiKit.Peso(rows.Sum(r => Employer(r.Pay, code)))}";
        _cardSss.Value = UiKit.Peso(rows.Sum(r => r.Pay.Sss));
        _cardSss.Subtext = EmployerTotal(PayrollItemCodes.SssEmployer);
        _cardPhilHealth.Value = UiKit.Peso(rows.Sum(r => r.Pay.PhilHealth));
        _cardPhilHealth.Subtext = EmployerTotal(PayrollItemCodes.PhilHealthEmployer);
        _cardPagIbig.Value = UiKit.Peso(rows.Sum(r => r.Pay.PagIbig));
        _cardPagIbig.Subtext = EmployerTotal(PayrollItemCodes.PagIbigEmployer);
        _cardTax.Value = UiKit.Peso(rows.Sum(r => r.Pay.Tax));
        int pending = rows.Count(r => r.Pay.IsTaxPending);
        _cardTax.Subtext = pending > 0 ? $"{pending} pending first cutoff"
            : _payroll.Sheet?.State == PayrollState.Open ? "Estimate until approved" : "Final amounts";
        _payroll.MarkLoading(_cardSss, _cardPhilHealth, _cardPagIbig, _cardTax);
        BindRows();
    }

    private List<PayrollRow> GetFiltered()
    {
        string q = _searchInput.Text.Trim();
        return (_payroll.Sheet?.Rows ?? []).Where(r =>
            r.Employee.FullName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || r.Employee.EmployeeId.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void BindRows()
    {
        List<PayrollRow> filtered = GetFiltered();
        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Clamp(_currentPage, 1, totalPages);
        List<PayrollRow> pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.DataSource = pageRows.Select(r => new DeductionTableRow
        {
            Employee = $"{r.Employee.FullName} ({r.Employee.EmployeeId})",
            Sss = UiKit.Peso(r.Pay.Sss),
            PhilHealth = UiKit.Peso(r.Pay.PhilHealth),
            PagIbig = UiKit.Peso(r.Pay.PagIbig),
            Tax = r.Pay.IsTaxPending ? "Pending" : UiKit.Peso(r.Pay.Tax),
            Loans = UiKit.Peso(r.Pay.Loans),
            CashAdvances = UiKit.Peso(r.Pay.CashAdvances),
            Other = UiKit.Peso(Other(r.Pay)),
            Total = new AntdUI.CellText(UiKit.Peso(TotalOf(r.Pay)))
            {
                Fore = AppTheme.Colors.ErrorText,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
            }
        }).ToList();
        _grid.Visible = pageRows.Count > 0;
        _emptyState.Visible = pageRows.Count == 0;
        _emptyState.Title = _payroll.Error is null ? "No deductions found" : "Deductions are not available";
        _emptyState.Description = _payroll.Error ?? "No employee matches this cutoff and search.";
        if (_payroll.IsLoading)
        {
            (_emptyState.Title, _emptyState.Description) = (ScreenLoader.LoadingText, string.Empty);
        }
        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages, "employees");
    }

    private void ExportCsv()
    {
        if (_payroll.Sheet is not { } sheet)
        {
            return;
        }
        var sb = new StringBuilder();
        sb.AppendLine("Period,EmployeeId,FullName,SSSEmployee,SSSEmployer,PhilHealthEmployee,PhilHealthEmployer,PagIBIGEmployee,PagIBIGEmployer,Tax,"
            + "Loans,CashAdvances,OtherDeductions,EmployeeTotal,Status");
        foreach (PayrollRow r in GetFiltered())
        {
            PayrollResult p = r.Pay;
            decimal[] amounts =
            [
                p.Sss, Employer(p, PayrollItemCodes.SssEmployer), p.PhilHealth, Employer(p, PayrollItemCodes.PhilHealthEmployer),
                p.PagIbig, Employer(p, PayrollItemCodes.PagIbigEmployer), p.Tax, p.Loans, p.CashAdvances, Other(p), TotalOf(p)
            ];
            sb.AppendLine(string.Join(",",
                [UiKit.Csv(sheet.Period.Label), UiKit.Csv(r.Employee.EmployeeId), UiKit.Csv(r.Employee.FullName),
                    .. amounts.Select(UiKit.Csv), UiKit.Csv(sheet.State == PayrollState.Open ? "Estimate" : "Final")]));
        }
        UiKit.SaveText(this, $"MCT_Deductions_{sheet.Period.Code}.csv", sb.ToString());
    }
}
