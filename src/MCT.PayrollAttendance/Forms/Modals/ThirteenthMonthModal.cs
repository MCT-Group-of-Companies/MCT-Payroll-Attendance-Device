using System.Globalization;
using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>13th month pay for a year: basic pay earned in approved payrolls, divided by 12.</summary>
public sealed class ThirteenthMonthModal : BaseModalForm
{
    private sealed class Row
    {
        public required string Employee { get; init; }
        public required string Cutoffs { get; init; }
        public required string Basic { get; init; }
        public required string Amount { get; init; }
    }

    private readonly AntdUI.Table _table;
    private readonly Label _note;
    private ThirteenthMonthReport? _report;
    private int _request;

    public ThirteenthMonthModal()
    {
        Size = new Size(760, 620);
        int thisYear = DateTime.Today.Year;
        FilterDropdown year = UiKit.Dropdown(Enumerable.Range(0, 3).Select(i => (thisYear - i).ToString(CultureInfo.InvariantCulture)));
        year.Dock = DockStyle.Left;
        year.Width = 120;
        year.SelectedItemChanged += (_, value) => LoadYear(int.Parse(value, CultureInfo.InvariantCulture));

        _note = UiKit.Text(string.Empty, AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular), AppTheme.Colors.TextSecondary);
        _note.Padding = new Padding(12, 0, 0, 0);
        var top = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = AppTheme.Colors.SurfaceModal, Padding = new Padding(0, 0, 0, 14) };
        top.Controls.Add(_note);
        top.Controls.Add(year);

        _table = MctTableHelper.CreateTable(rowHeight: 38, headerHeight: 36);
        _table.EmptyText = ScreenLoader.LoadingText;
        _table.Columns =
        [
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Cutoffs", "CUTOFFS", AntdUI.ColumnAlign.Center) { Width = "14%" },
            new AntdUI.Column("Basic", "BASIC EARNED", AntdUI.ColumnAlign.Right) { Width = "22%" },
            new AntdUI.Column("Amount", "13TH MONTH", AntdUI.ColumnAlign.Right) { Width = "22%" }
        ];

        var body = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceModal, Padding = new Padding(24, 16, 24, 10) };
        body.Controls.Add(_table);
        body.Controls.Add(top);
        Controls.Add(body);
        Controls.Add(BuildUnifiedFooter(
            UiKit.Button("Close", AppButtonVariant.SecondaryOutline, Close, 42),
            UiKit.Button("Export CSV", AppButtonVariant.PrimaryStandard, Export, 42)));
        Controls.Add(BuildUnifiedHeader("13th Month Pay"));

        LoadYear(thisYear);
    }

    private void LoadYear(int year)
    {
        int request = ++_request;
        ScreenLoader.Run(
            this,
            () => AppServices.LoadForActiveCompanyAsync((token, company) => AppServices.PayrollRuns.GetThirteenthMonthAsync(token, company, year)),
            result =>
            {
                // Ignore an answer for a year the user has already left.
                if (request == _request)
                {
                    Show(result);
                }
            });
    }

    private void Show(ServiceResult<ThirteenthMonthReport> result)
    {
        _report = result.Data;
        _table.EmptyText = "No approved payrolls in this year";
        _note.Text = _report is null
            ? result.Message
            : $"Basic pay earned ÷ 12, from {_report.CutoffsCovered} of 24 approved cutoffs"
                + (_report.CutoffsCovered < 24 ? ". Cutoffs not approved in this app are not included." : ".");
        _table.DataSource = (_report?.Rows ?? []).Select(r => new Row
        {
            Employee = $"{r.EmployeeName} ({r.EmployeeCode})",
            Cutoffs = r.Cutoffs.ToString(CultureInfo.InvariantCulture),
            Basic = UiKit.Peso(r.BasicEarned),
            Amount = UiKit.Peso(r.Amount)
        }).ToList();
    }

    private void Export()
    {
        if (_report is null)
        {
            return;
        }
        var sb = new StringBuilder("Year,EmployeeId,FullName,CutoffsIncluded,BasicEarned,ThirteenthMonth\r\n");
        foreach (ThirteenthMonthRow r in _report.Rows)
        {
            sb.AppendLine($"{_report.Year},{UiKit.Csv(r.EmployeeCode)},{UiKit.Csv(r.EmployeeName)},{r.Cutoffs},{UiKit.Csv(r.BasicEarned)},{UiKit.Csv(r.Amount)}");
        }
        UiKit.SaveText(this, $"MCT_13th_Month_{_report.Year}.csv", sb.ToString());
    }
}
