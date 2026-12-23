using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>Cutoff dropdown plus the payroll of the chosen cutoff, shared by the Payroll, Deductions, and Payslips pages.</summary>
public sealed class PayrollPeriodLoader
{
    private readonly Control _owner;
    private readonly Action _changed;
    private readonly IReadOnlyList<PayrollPeriod> _periods;
    private int _request;

    public PayrollPeriodLoader(Control owner, Action changed)
    {
        _owner = owner;
        _changed = changed;
        var periods = AppServices.LoadForActiveCompany((token, company) => AppServices.PayrollRuns.ListPeriodsAsync(token, company));
        _periods = periods.Data ?? [];
        Picker = UiKit.Dropdown(_periods.Select(p => p.Label));
        Picker.Dock = DockStyle.None;
        Picker.Size = new Size(235, 38);
        Picker.SelectedItemChanged += (_, _) => _ = ReloadAsync();

        if (periods.IsSuccess)
        {
            Accept(AppServices.LoadForActiveCompany((token, company) => AppServices.PayrollRuns.GetAsync(token, company, _periods[0].Start)));
        }
        else
        {
            Error = periods.Message;
        }
    }

    public FilterDropdown Picker { get; }

    public PayrollSheet? Sheet { get; private set; }

    /// <summary>Why there is no payroll to show.</summary>
    public string? Error { get; private set; }

    public async Task ReloadAsync()
    {
        if (_periods.FirstOrDefault(p => p.Label == Picker.SelectedItem) is not { } period)
        {
            return;
        }

        int request = ++_request;
        var result = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.PayrollRuns.GetAsync(token, company, period.Start));

        // Ignore an answer for a cutoff the user has already left.
        if (request == _request && !_owner.IsDisposed)
        {
            Accept(result);
            AppServices.HandleAuthorizationFailure(result, _owner.FindForm());
            if (!_owner.IsDisposed)
            {
                _changed();
            }
        }
    }

    private void Accept(ServiceResult<PayrollSheet> result)
    {
        Sheet = result.Data;
        Error = result.IsSuccess ? null : result.Message;
    }
}

/// <summary>Standard list page: actions, four totals, search, then the table.</summary>
public static class PageLayout
{
    public static void Fill(
        Control page,
        Control actionBar,
        StatCard[] cards,
        SearchInput search,
        PaginationBar pagination,
        params Control[] body)
    {
        var cardRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 138,
            ColumnCount = cards.Length,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 10)
        };
        cardRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        for (int i = 0; i < cards.Length; i++)
        {
            cardRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cards.Length));
            cards[i].Dock = DockStyle.Fill;
            cards[i].Margin = new Padding(i == 0 ? 0 : 5, 0, i == cards.Length - 1 ? 0 : 5, 0);
            cardRow.Controls.Add(cards[i], i, 0);
        }

        var toolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 56,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 4, AppTheme.Spacing.PagePadding, 10)
        };
        toolbar.Controls.Add(search);

        var host = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 0)
        };
        host.Controls.AddRange(body);

        page.Controls.Add(host);
        page.Controls.Add(toolbar);
        page.Controls.Add(cardRow);
        page.Controls.Add(actionBar);
        page.Controls.Add(pagination);
    }
}
