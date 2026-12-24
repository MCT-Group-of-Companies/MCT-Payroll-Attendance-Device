using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Payslip Management page: payslips of an approved payroll, with preview, export, and release of the whole payroll.
/// </summary>
public class PayslipManagementControl : UserControl, IRefreshablePage
{
    private const int PageSize = 5;

    private sealed class PayslipItem
    {
        public required Payslip Slip { get; init; }
        public bool IsSelected { get; set; }
    }

    private sealed class PayslipTableRow
    {
        public required PayslipItem Source { get; init; }
        public bool Select
        {
            get => Source.IsSelected;
            set => Source.IsSelected = value;
        }
        public required string PayslipId { get; init; }
        public required string Employee { get; init; }
        public required AntdUI.CellText NetPay { get; init; }
        public required AntdUI.CellTag Status { get; init; }
    }

    private readonly PayrollPeriodLoader _payroll;
    private readonly SearchInput _searchInput;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private readonly StatCard _cardTotal;
    private readonly StatCard _cardNet;
    private readonly StatCard _cardStatus;
    private readonly StatCard _cardPayday;
    private readonly SectionCard _previewCard;
    private readonly Panel _previewBody;
    private readonly AppButton _btnRelease;

    private List<PayslipItem> _items = [];
    private int _currentPage = 1;
    private PayslipItem? _focusedItem;

    public Task RefreshDataAsync() => _payroll.RefreshAsync();

    public PayslipManagementControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);

        _payroll = new PayrollPeriodLoader(this, ShowSheet);
        _btnRelease = UiKit.Button("Release Payslips", AppButtonVariant.CompactAction, ReleaseAsync);
        Panel actionBar = UiKit.ActionBar(
            _payroll.Picker,
            FilterDropdown.CreateSupervisorCompanyFilter(this),
            UiKit.Button("Export Summary", AppButtonVariant.SecondaryOutline, ExportBatchCsv),
            _btnRelease);

        _cardTotal = new StatCard { Title = "Total Payslips", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardNet = new StatCard { Title = "Total Net Pay", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardStatus = new StatCard { Title = "Status", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimaryDeep };
        _cardPayday = new StatCard { Title = "Payday", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.PrimarySolid };

        _searchInput = new SearchInput { Dock = DockStyle.Fill, PlaceholderText = "Search employee name, ID, or payslip ID..." };
        _searchInput.SearchTextChanged += (_, _) => { _currentPage = 1; BindRows(); };

        _grid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.ColumnCheck("Select") { Width = "8%" },
            new AntdUI.Column("PayslipId", "ID", AntdUI.ColumnAlign.Left) { Width = "27%", Ellipsis = true },
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("NetPay", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "16%" }
        ];
        _grid.CheckedOverallChanged += (_, e) =>
        {
            foreach (PayslipItem item in GetFiltered())
            {
                item.IsSelected = e.Value == CheckState.Checked;
            }
            BindRows();
        };
        _grid.CellClick += (_, e) =>
        {
            if (e.Record is PayslipTableRow row)
            {
                SetFocusedItem(row.Source);
            }
        };
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is PayslipTableRow row)
            {
                SetFocusedItem(row.Source);
                var s = row.Source.Slip;
                RowSummaryModal.Show(
                    FindForm(),
                    "Payslip Summary",
                    s.Period.Label,
                    ("Payslip ID", row.PayslipId),
                    ("Employee", row.Employee),
                    ("Gross Pay", $"₱{s.Pay.GrossPay:N2}"),
                    ("Total Deductions", $"₱{s.Pay.TotalDeductions:N2}"),
                    ("Net Pay", row.NetPay?.Text ?? "—"),
                    ("Status", row.Status?.Text ?? "—"));
            }
        };

        _emptyState = new EmptyState { ActionText = string.Empty, Visible = false };
        _pagination = new PaginationBar
        {
            Dock = DockStyle.Bottom,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, 0)
        };
        _pagination.PageChanged += (_, page) => { _currentPage = page; BindRows(); };

        _previewCard = new SectionCard { Dock = DockStyle.Fill, Margin = new Padding(12, 0, 0, 4), Title = "Payslip Preview", Subtitle = "-" };
        _previewBody = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        _previewCard.BodyHost.Controls.Add(_previewBody);

        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite, Margin = new Padding(0) };
        gridHost.Controls.Add(_grid);
        gridHost.Controls.Add(_emptyState);
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = AppTheme.Colors.SurfaceWhite };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        split.Controls.Add(gridHost, 0, 0);
        split.Controls.Add(_previewCard, 1, 0);

        PageLayout.Fill(this, actionBar, [_cardTotal, _cardNet, _cardStatus, _cardPayday], _searchInput, _pagination, split);
        ShowSheet();
        _payroll.Start();
    }

    private void ShowSheet()
    {
        PayrollSheet? sheet = _payroll.Sheet;
        _items = sheet is null || sheet.State == PayrollState.Open
            ? []
            : sheet.Rows.Select(r => new PayslipItem { Slip = Payslip.From(sheet, r) }).ToList();
        _currentPage = 1;
        _focusedItem = null;

        _cardTotal.Value = _items.Count.ToString();
        _cardTotal.Subtext = sheet?.Period.Label ?? string.Empty;
        _cardNet.Value = UiKit.Peso(_items.Sum(i => i.Slip.Pay.NetPay));
        _cardNet.Subtext = "For this cutoff";
        (_cardStatus.Value, _cardStatus.Subtext) = sheet?.State switch
        {
            PayrollState.Approved => ("Pending", "Approved, not released yet"),
            PayrollState.Released => ("Released", "Can no longer change"),
            PayrollState.Open => ("Not Ready", "Approve the payroll first"),
            _ => ("-", string.Empty)
        };
        _cardPayday.Value = sheet?.Period.PayDate.ToString("MMM d") ?? "-";
        _cardPayday.Subtext = sheet?.Period.PayDate.Year.ToString() ?? string.Empty;
        _btnRelease.Visible = sheet?.State == PayrollState.Approved;
        _payroll.MarkLoading(_cardTotal, _cardNet, _cardStatus, _cardPayday);
        BindRows();
    }

    private List<PayslipItem> GetFiltered()
    {
        string q = _searchInput.Text.Trim();
        return _items.Where(i =>
            i.Slip.Employee.FullName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || i.Slip.Employee.EmployeeId.Contains(q, StringComparison.OrdinalIgnoreCase)
            || i.Slip.Id.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void BindRows()
    {
        List<PayslipItem> filtered = GetFiltered();
        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Clamp(_currentPage, 1, totalPages);
        List<PayslipItem> pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.DataSource = pageRows.Select(item => new PayslipTableRow
        {
            Source = item,
            PayslipId = item.Slip.Id,
            Employee = $"{item.Slip.Employee.FullName} ({item.Slip.Employee.EmployeeId})",
            NetPay = new AntdUI.CellText(UiKit.Peso(item.Slip.Pay.NetPay))
            {
                Fore = AppTheme.Colors.TextDark,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
            },
            Status = MctTableHelper.CreateStatusTag(item.Slip.Status)
        }).ToList();

        _grid.Visible = pageRows.Count > 0;
        _emptyState.Visible = pageRows.Count == 0;
        (_emptyState.Title, _emptyState.Description) = _payroll.IsLoading
            ? (ScreenLoader.LoadingText, string.Empty)
            : _payroll.Error is { } error
            ? ("Payslips are not available", error)
            : _items.Count == 0
                ? ("No payslips yet", "Approve this cutoff in Payroll Processing to create its payslips.")
                : ("No payslips found", "No payslip matches your search.");
        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages, "payslips");
        SetFocusedItem(_focusedItem is not null && filtered.Contains(_focusedItem) ? _focusedItem : pageRows.FirstOrDefault());
    }

    private void SetFocusedItem(PayslipItem? item)
    {
        _focusedItem = item;
        Control[] old = _previewBody.Controls.Cast<Control>().ToArray();
        _previewBody.Controls.Clear();
        foreach (Control control in old)
        {
            control.Dispose();
        }

        if (item is null)
        {
            _previewCard.Subtitle = "No payslip selected";
            return;
        }

        _previewCard.Subtitle = item.Slip.Period.Label;

        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
        stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));

        // Employee Header Strip
        var empHeader = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 56,
            CornerRadius = 10,
            BackColor = AppTheme.Colors.SurfaceMuted,
            BorderColor = AppTheme.Colors.BorderDefault,
            BorderThickness = 1f,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(0, 0, 0, 6)
        };
        var empTitle = new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            Text = $"{item.Slip.Employee.FullName} ({item.Slip.Employee.EmployeeId})",
            Font = AppTheme.Typography.CreateFont(11f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        var empMeta = new Label
        {
            Dock = DockStyle.Top,
            Height = 18,
            Text = $"{item.Slip.Employee.Company} · {item.Slip.Employee.Shift} Shift",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        empHeader.Controls.Add(empMeta);
        empHeader.Controls.Add(empTitle);

        var detailsHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0, 0, 0, 6)
        };
        PayrollResult pay = item.Slip.Pay;
        detailsHost.Controls.Add(UiKit.Lines(
        [
            .. pay.Lines.Where(l => l.Kind == PayLineKind.Earning).Select(l => (l.Label, UiKit.Peso(l.Amount), false)),
            ("Gross Pay", UiKit.Peso(pay.GrossPay), true),
            .. pay.Lines.Where(l => l.Kind == PayLineKind.Deduction).Select(l => (l.Label, UiKit.Peso(-l.Amount), false)),
            ("Total Deductions", UiKit.Peso(-pay.TotalDeductions), true)
        ], 22f));

        // Net Pay Highlight Box
        var netBox = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            CornerRadius = 10,
            BackColor = AppTheme.Colors.StatusActiveBg,
            BorderColor = Color.FromArgb(203, 231, 220),
            BorderThickness = 1f,
            Padding = new Padding(14, 0, 14, 0),
            Margin = new Padding(0, 4, 0, 6)
        };
        var lblNetTitle = new Label
        {
            Dock = DockStyle.Left,
            Width = 140,
            Text = "NET TAKE-HOME",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.StatusActiveFg,
            TextAlign = ContentAlignment.MiddleLeft,
            UseCompatibleTextRendering = true
        };
        var lblNetValue = new Label
        {
            Dock = DockStyle.Fill,
            Text = $"₱{item.Slip.Pay.NetPay:N2}",
            Font = AppTheme.Typography.CreateFont(13.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.StatusActiveFg,
            TextAlign = ContentAlignment.MiddleRight,
            UseCompatibleTextRendering = true
        };
        netBox.Controls.Add(lblNetValue);
        netBox.Controls.Add(lblNetTitle);

        // Quick Actions
        var btnRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        btnRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var btnDownloadSingle = new AppButton
        {
            Dock = DockStyle.Fill,
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Download Payslip",
            Height = 36,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 6, 0)
        };
        btnDownloadSingle.Click += (_, _) => _ = PayslipDocumentService.DownloadAsync(this, item.Slip);

        var btnPrintSingle = new AppButton
        {
            Dock = DockStyle.Fill,
            Variant = AppButtonVariant.SecondaryOutline,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Print",
            Height = 36,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Margin = new Padding(6, 0, 0, 0)
        };
        btnPrintSingle.Click += (_, _) => PayslipDocumentService.ShowPrintPreview(FindForm(), item.Slip);

        btnRow.Controls.Add(btnDownloadSingle, 0, 0);
        btnRow.Controls.Add(btnPrintSingle, 1, 0);

        stack.Controls.Add(empHeader, 0, 0);
        stack.Controls.Add(detailsHost, 0, 1);
        stack.Controls.Add(netBox, 0, 2);
        stack.Controls.Add(btnRow, 0, 3);
        _previewBody.Controls.Add(stack);
    }

    private async Task ReleaseAsync()
    {
        if (_payroll.Sheet is not { } sheet || !ConfirmModal.Show(FindForm(), "Release Payslips",
            $"Release all {_items.Count} payslip(s) for {sheet.Period.Label}? Loan payments are recorded and this payroll can never be changed again.",
            confirmText: "Release Payslips"))
        {
            return;
        }
        var result = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.PayrollRuns.ReleaseAsync(token, company, sheet.Period.Start));
        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            await _payroll.ReloadAsync();
            UiKit.Info(this, $"The payslips for {sheet.Period.Label} are released.", "Release Complete");
        }
    }

    private void ExportBatchCsv()
    {
        List<PayslipItem> filtered = GetFiltered();
        List<PayslipItem> targets = filtered.Any(i => i.IsSelected) ? filtered.Where(i => i.IsSelected).ToList() : filtered;
        if (targets.Count == 0)
        {
            UiKit.Info(this, "There are no payslips to export.", "Export");
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("PayslipID,EmployeeID,EmployeeName,Company,Period,PayDate,BasicPay,GrossPay,Deductions,NetPay,Status");
        foreach (Payslip s in targets.Select(t => t.Slip))
        {
            sb.AppendLine(string.Join(",",
                UiKit.Csv(s.Id), UiKit.Csv(s.Employee.EmployeeId), UiKit.Csv(s.Employee.FullName), UiKit.Csv(s.Employee.Company),
                UiKit.Csv(s.Period.Label), UiKit.Csv(s.Period.PayDateLabel), UiKit.Csv(s.Pay.BasicPay),
                UiKit.Csv(s.Pay.GrossPay), UiKit.Csv(s.Pay.TotalDeductions), UiKit.Csv(s.Pay.NetPay), UiKit.Csv(s.Status)));
        }
        UiKit.SaveText(this, $"MCT_Payslips_{targets[0].Slip.Period.Code}.csv", sb.ToString());
    }
}
