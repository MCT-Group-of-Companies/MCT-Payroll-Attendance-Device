using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>Cutoff dropdown plus the payroll of the chosen cutoff, shared by the Payroll, Deductions, and Payslips pages.</summary>
public sealed class PayrollPeriodLoader
{
    private readonly Control _owner;
    private readonly Action _changed;
    private IReadOnlyList<PayrollPeriod> _periods = [];
    private int _request;

    public PayrollPeriodLoader(Control owner, Action changed)
    {
        _owner = owner;
        _changed = changed;
        Picker = UiKit.Dropdown([]);
        Picker.Dock = DockStyle.None;
        Picker.Size = new Size(245, 40);
        Picker.SetFontSize(10.5f);
        Picker.SelectedItemChanged += (_, _) => _ = ReloadAsync();
    }

    /// <summary>True until the first payroll arrives.</summary>
    public bool IsLoading { get; private set; } = true;

    /// <summary>Loads the cutoffs and the current payroll. Call once the page is fully built.</summary>
    public void Start() => ScreenLoader.Run(_owner, LoadFirstAsync, first =>
    {
        IsLoading = false;
        _periods = first.Periods;
        Picker.SetItems(_periods.Select(p => p.Label));
        Accept(first.Sheet);
        _changed();
    });

    /// <summary>Shows on the totals that the amounts are not known yet, instead of zeros.</summary>
    public void MarkLoading(params StatCard[] cards)
    {
        if (!IsLoading)
        {
            return;
        }
        foreach (StatCard card in cards)
        {
            card.Value = "-";
            card.Subtext = ScreenLoader.LoadingText;
        }
    }

    private static async Task<(IReadOnlyList<PayrollPeriod> Periods, ServiceResult<PayrollSheet> Sheet)> LoadFirstAsync()
    {
        var periodsTask = AppServices.LoadForActiveCompanyAsync(
            (token, company) => AppServices.PayrollRuns.ListPeriodsAsync(token, company));
        var sheetTask = AppServices.LoadForActiveCompanyAsync(
            (token, company) => AppServices.PayrollRuns.GetAsync(token, company));
        await Task.WhenAll(periodsTask, sheetTask);

        var periods = await periodsTask;
        if (periods.Data is not { Count: > 0 } list)
        {
            return ([], ServiceResult<PayrollSheet>.Fail(periods.ErrorCode, periods.Message));
        }
        return (list, await sheetTask);
    }

    public FilterDropdown Picker { get; }

    public PayrollSheet? Sheet { get; private set; }

    /// <summary>Why there is no payroll to show.</summary>
    public string? Error { get; private set; }

    /// <summary>Gets newer amounts while the current ones stay on screen.</summary>
    public Task RefreshAsync() => IsLoading ? Task.CompletedTask : ReloadAsync(keepOnFailure: true);

    public async Task ReloadAsync(bool keepOnFailure = false)
    {
        if (_periods.FirstOrDefault(p => p.Label == Picker.SelectedItem) is not { } period)
        {
            return;
        }

        int request = ++_request;
        int failures = DataChanges.LoadFailures;
        var result = await AppServices.LoadForActiveCompanyAsync(
            (token, company) => AppServices.PayrollRuns.GetAsync(token, company, period.Start));

        // Ignore an answer for a cutoff the user has already left.
        if (request == _request && !_owner.IsDisposed
            && !(keepOnFailure && !result.IsSuccess && failures != DataChanges.LoadFailures))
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
        Control? actionBar,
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
        if (actionBar is not null)
        {
            page.Controls.Add(actionBar);
        }
        page.Controls.Add(pagination);
    }
}
