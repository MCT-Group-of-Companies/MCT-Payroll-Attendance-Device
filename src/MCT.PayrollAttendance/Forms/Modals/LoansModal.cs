using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>Every loan and cash advance of the active company with what is left to pay.</summary>
public sealed class LoansModal : BaseModalForm
{
    private sealed class Row
    {
        public required LoanDto Source { get; init; }
        public required string Employee { get; init; }
        public required string Description { get; init; }
        public required string Total { get; init; }
        public required string Installment { get; init; }
        public required AntdUI.CellText Balance { get; init; }
        public required string Starts { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private const string NoLoans = "No loans or cash advances yet";

    private readonly AntdUI.Table _table;
    private int _request;

    /// <summary>True once something changed, so the page behind reloads.</summary>
    public bool HasChanges { get; private set; }

    public LoansModal()
    {
        Size = new Size(980, 620);
        _table = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 36);
        _table.EmptyText = ScreenLoader.LoadingText;
        _table.Columns =
        [
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Description", "DESCRIPTION", AntdUI.ColumnAlign.Left) { Width = "19%", Ellipsis = true },
            new AntdUI.Column("Total", "TOTAL", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Installment", "PER PAYROLL", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Balance", "BALANCE", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Starts", "STARTS", AntdUI.ColumnAlign.Left) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "10%" },
            new AntdUI.Column("Action", "", AntdUI.ColumnAlign.Center) { Width = "8%" }
        ];
        _table.CellButtonClick += (_, e) =>
        {
            if (e.Record is not Row { Source: { Status: "ACTIVE" or "SUSPENDED" } loan })
            {
                return;
            }
            bool active = loan.Status == "ACTIVE";
            PopupMenuHelper.Show(_table, new Point(e.Rect.Left, e.Rect.Bottom),
                (active ? "Pause deductions" : "Resume deductions", () => _ = SetStatusAsync(loan, active ? "SUSPENDED" : "ACTIVE")),
                ("Cancel loan", () =>
                {
                    if (ConfirmModal.Show(this, "Cancel Loan",
                        $"Stop deducting {loan.Description} from {loan.EmployeeName}? The remaining {UiKit.Peso(loan.Balance)} will not be collected.",
                        "Cancel Loan", isDestructive: true))
                    {
                        _ = SetStatusAsync(loan, "CANCELLED");
                    }
                }));
        };

        var body = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceModal, Padding = new Padding(24, 14, 24, 10) };
        body.Controls.Add(_table);
        Controls.Add(body);
        Controls.Add(BuildUnifiedFooter(
            UiKit.Button("Close", AppButtonVariant.SecondaryOutline, Close, 42),
            UiKit.Button("+ Add Loan or Advance", AppButtonVariant.PrimaryStandard, AddAsync, 42)));
        Controls.Add(BuildUnifiedHeader("Loans and Cash Advances"));

        LoadLoans();
    }

    private void LoadLoans()
    {
        int request = ++_request;
        ScreenLoader.Run(
            this,
            () => AppServices.LoadForActiveCompanyAsync((token, company) => AppServices.Loans.ListAsync(token, company)),
            result =>
            {
                if (request == _request)
                {
                    Show(result);
                }
            });
    }

    private void Show(ServiceResult<IReadOnlyList<LoanDto>> result)
    {
        _table.EmptyText = result.IsSuccess ? NoLoans : result.Message;
        _table.DataSource = (result.Data ?? []).Select(l => new Row
        {
            Source = l,
            Employee = $"{l.EmployeeName} ({l.EmployeeCode})",
            Description = l.Description,
            Total = UiKit.Peso(l.TotalAmount),
            Installment = UiKit.Peso(l.Installment),
            Balance = new AntdUI.CellText(UiKit.Peso(l.Balance)) { Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold) },
            Starts = UiKit.Date(l.StartsOn),
            Status = MctTableHelper.CreateStatusTag(l.Status switch
            {
                "ACTIVE" => "Active",
                "SUSPENDED" => "Paused",
                "PAID" => "Paid",
                _ => "Cancelled"
            }),
            Action = new AntdUI.CellLink("manage", l.Status is "ACTIVE" or "SUSPENDED" ? "Manage" : string.Empty)
        }).ToList();
    }

    private void Reload()
    {
        HasChanges = true;
        LoadLoans();
    }

    private async Task AddAsync()
    {
        var people = await AppServices.ForActiveCompanyAsync((token, company) =>
            AppServices.Employees.ListAsync(token, companyIdFilter: company, isActiveCompanyContext: true));
        if (AppServices.HandleAuthorizationFailure(people, this))
        {
            return;
        }
        var active = people.Data!.Where(e => e.Status == "ACTIVE").ToList();
        if (active.Count == 0)
        {
            UiKit.Info(this, "Add an active employee first.", "No Employees");
            return;
        }
        using var modal = new ManageDeductionModal(active);
        if (modal.ShowDialog(this) == DialogResult.OK)
        {
            Reload();
        }
    }

    private async Task SetStatusAsync(LoanDto loan, string status)
    {
        var result = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.Loans.SetStatusAsync(token, company, loan.DeductionId, status));
        if (!AppServices.HandleAuthorizationFailure(result, this))
        {
            Reload();
        }
    }
}
