using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// The active company's loans, advances, and cash bonds with everything that can be done to them. Shows one employee's when an
/// id is given.
/// </summary>
public sealed class LoanListControl : UserControl
{
    private sealed class Row
    {
        public required LoanDto Source { get; init; }
        public required string Employee { get; init; }
        public required string Description { get; init; }
        public required string Type { get; init; }
        public required string Total { get; init; }
        public required string Installment { get; init; }
        public required string Collected { get; init; }
        public required AntdUI.CellText Balance { get; init; }
        public required string Starts { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private const int PageSize = 8;

    private readonly long? _employeeId;
    private readonly AntdUI.Table _table;
    private readonly PaginationBar _pagination;
    private IReadOnlyList<LoanDto> _loans = [];
    private int _page = 1;
    private int _request;

    /// <summary>Raised after something was added or changed.</summary>
    public event EventHandler? Changed;

    public LoanListControl(long? employeeId = null)
    {
        _employeeId = employeeId;
        Dock = DockStyle.Fill;
        BackColor = AppTheme.Colors.SurfaceWhite;

        _table = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 36);
        _table.AccessibleName = "Loans, advances, and cash bonds";
        _table.EmptyText = ScreenLoader.LoadingText;
        AntdUI.Column[] columns =
        [
            new AntdUI.Column("Description", "DESCRIPTION", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Type", "TYPE", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Total", "TOTAL / TARGET", AntdUI.ColumnAlign.Left) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Installment", "PER PAYROLL", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Collected", "COLLECTED", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Balance", "LEFT", AntdUI.ColumnAlign.Left) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Starts", "STARTS", AntdUI.ColumnAlign.Left) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Action", "", AntdUI.ColumnAlign.Center) { Width = "7%" }
        ];
        _table.Columns = employeeId is null
            ? [new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Width = "15%", Ellipsis = true }, .. columns]
            : [.. columns];
        _table.CellButtonClick += (_, e) =>
        {
            if (e.Record is Row row && ActionsFor(row.Source) is { Length: > 0 } actions)
            {
                PopupMenuHelper.Show(_table, new Point(e.Rect.Left, e.Rect.Bottom), actions);
            }
        };
        _table.CellDoubleClick += (_, e) =>
        {
            if (e.Record is Row row)
            {
                ShowDetails(row.Source);
            }
        };

        _pagination = new PaginationBar { Dock = DockStyle.Bottom, Padding = new Padding(0, 8, 0, 0), Visible = false };
        _pagination.PageChanged += (_, page) => Bind(page);
        Controls.Add(_table);
        Controls.Add(_pagination);
        LoadLoans();
    }

    private void LoadLoans()
    {
        int request = ++_request;
        ScreenLoader.Run(
            this,
            () => AppServices.LoadForActiveCompanyAsync((token, company) => AppServices.Loans.ListAsync(token, company, _employeeId)),
            result =>
            {
                if (request != _request)
                {
                    return;
                }
                _loans = result.Data ?? [];
                _table.EmptyText = result.IsSuccess ? "No loans, advances, or cash bonds yet" : result.Message;
                Bind(_page);
            });
    }

    private void Bind(int page)
    {
        int pages = Math.Max(1, (int)Math.Ceiling(_loans.Count / (double)PageSize));
        _page = Math.Clamp(page, 1, pages);
        List<LoanDto> shown = _loans.Skip((_page - 1) * PageSize).Take(PageSize).ToList();
        _table.DataSource = shown.Select(l => new Row
        {
            Source = l,
            Employee = $"{l.EmployeeName} ({l.EmployeeCode})",
            Description = l.Description,
            Type = ManageDeductionModal.LabelOf(l.Type),
            Total = UiKit.Peso(l.TotalAmount),
            Installment = UiKit.Peso(l.Installment),
            Collected = UiKit.Peso(l.TotalAmount - l.Balance),
            Balance = new AntdUI.CellText(UiKit.Peso(l.Balance)) { Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold) },
            Starts = UiKit.Date(l.StartsOn),
            Status = MctTableHelper.CreateStatusTag(StatusOf(l)),
            Action = new AntdUI.CellLink("manage", ActionsFor(l).Length > 0 ? "Manage" : string.Empty)
        }).ToList();
        _pagination.Visible = pages > 1;
        _pagination.SetPageInfo(shown.Count, _loans.Count, _page, pages, "records");
    }

    private static string StatusOf(LoanDto loan) => loan.Status switch
    {
        "ACTIVE" => "Active",
        "SUSPENDED" => "Paused",
        "PAID" => loan.IsBond ? "Complete" : "Paid",
        "RETURNED" => "Returned",
        _ => "Cancelled"
    };

    private (string Label, Action OnClick)[] ActionsFor(LoanDto loan)
    {
        var actions = new List<(string, Action)>();
        if (loan.Status == "ACTIVE")
        {
            actions.Add(("Pause deductions", () => _ = SetStatusAsync(loan, "SUSPENDED")));
        }
        if (loan.Status == "SUSPENDED")
        {
            actions.Add(("Resume deductions", () => _ = SetStatusAsync(loan, "ACTIVE")));
        }
        if (loan.CanReturn)
        {
            actions.Add(("Record return", () => RecordReturn(loan)));
        }
        else if (loan.Status is "ACTIVE" or "SUSPENDED")
        {
            actions.Add((loan.IsBond ? "Cancel cash bond" : "Cancel loan", () => Cancel(loan)));
        }
        return [.. actions];
    }

    private void Cancel(LoanDto loan)
    {
        string what = loan.IsBond ? "Cancel Cash Bond" : "Cancel Loan";
        if (ConfirmModal.Show(FindForm(), what,
            $"Stop deducting {loan.Description} from {loan.EmployeeName}? The remaining {UiKit.Peso(loan.Balance)} will not be collected.",
            what, isDestructive: true))
        {
            _ = SetStatusAsync(loan, "CANCELLED");
        }
    }

    private void RecordReturn(LoanDto bond)
    {
        using var modal = new ReturnBondModal(bond);
        if (modal.ShowDialog(FindForm()) == DialogResult.OK)
        {
            AfterChange();
        }
    }

    private void ShowDetails(LoanDto loan)
    {
        List<(string, string)> lines =
        [
            ("Type", ManageDeductionModal.LabelOf(loan.Type)),
            ("Description", loan.Description),
            (loan.IsBond ? "Target" : "Total", UiKit.Peso(loan.TotalAmount)),
            ("Per Payroll", UiKit.Peso(loan.Installment)),
            (loan.IsBond ? "Held" : "Collected", UiKit.Peso(loan.Held)),
            ("Left to Collect", UiKit.Peso(loan.Balance)),
            ("Starts", UiKit.Date(loan.StartsOn)),
            ("Status", StatusOf(loan))
        ];
        if (loan.ReturnedAmount is { } returned)
        {
            lines.Add(("Returned", $"{UiKit.Peso(returned)}{(loan.ReturnedOn is { } on ? $" on {UiKit.Date(on)}" : string.Empty)}"));
        }
        RowSummaryModal.Show(FindForm(), loan.IsBond ? "Cash Bond" : "Loan", $"{loan.EmployeeName} ({loan.EmployeeCode})", [.. lines]);
    }

    public async Task AddAsync()
    {
        var people = await AppServices.ForActiveCompanyAsync((token, company) =>
            AppServices.Employees.ListAsync(token, companyIdFilter: company, isActiveCompanyContext: true));
        if (AppServices.HandleAuthorizationFailure(people, FindForm()))
        {
            return;
        }
        var choices = people.Data!
            .Where(e => _employeeId is null ? e.Status == "ACTIVE" && e.Role == "EMPLOYEE" : e.EmployeeId == _employeeId)
            .ToList();
        if (choices.Count == 0)
        {
            UiKit.Info(this, _employeeId is null ? "Add an active employee first." : "This employee is no longer in the active company.", "No Employees");
            return;
        }
        using var modal = new ManageDeductionModal(choices);
        if (modal.ShowDialog(FindForm()) == DialogResult.OK)
        {
            _page = 1;
            AfterChange();
        }
    }

    private async Task SetStatusAsync(LoanDto loan, string status)
    {
        var result = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.Loans.SetStatusAsync(token, company, loan.DeductionId, status));
        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            AfterChange();
        }
    }

    private void AfterChange()
    {
        LoadLoans();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
