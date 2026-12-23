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
/// Payslip Management page: period filter, KPIs, batch release, payslip table, live preview card, and PDF/Word/HTML/CSV export.
/// </summary>
public class PayslipManagementControl : UserControl
{
    private const int PageSize = 5;

    private sealed record PayPeriodDefinition(string Label, string Code, string PayDate, string DefaultStatus);

    private sealed class PayslipItem
    {
        public required string PayslipId { get; init; }
        public required EmployeeRecord Employee { get; init; }
        public required string Period { get; init; }
        public required string PayDate { get; init; }
        public required PayslipDocumentService.SemiMonthlyBreakdown Breakdown { get; init; }
        public string Status { get; set; } = "Released";
        public bool IsSelected { get; set; }
    }

    private static PayPeriodDefinition[] GetPeriods() =>
        PayrollConfigStore.Shared.GetPeriods()
            .Select(p => new PayPeriodDefinition(
                p.Label,
                p.PeriodId,
                p.PayDate.ToString("MMM d, yyyy"),
                p.Status == "Open" ? "Pending" : "Released"))
            .ToArray();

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
        public required string Company { get; init; }
        public required AntdUI.CellText NetPay { get; init; }
        public required AntdUI.CellTag Status { get; init; }
    }

    private readonly Dictionary<string, List<PayslipItem>> _itemsByPeriod = new();
    private readonly FilterDropdown _periodFilter;
    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly FilterDropdown _statusFilter;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;
    private readonly StatCard _cardTotal;
    private readonly StatCard _cardNet;
    private readonly StatCard _cardReleased;
    private readonly StatCard _cardPending;
    private readonly SectionCard _previewCard;
    private readonly Panel _previewBody;

    private string _selectedPeriod = GetPeriods().FirstOrDefault()?.Label ?? "May 1 – May 15, 2025";
    private string _selectedCompany = "All Companies";
    private string _selectedStatus = "All Status";
    private int _currentPage = 1;
    private PayslipItem? _focusedItem;

    public PayslipManagementControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);

        InitializePayslipData();

        // Action Bar
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 50,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 8)
        };

        _periodFilter = new FilterDropdown
        {
            Size = new Size(220, 40),
            Location = new Point(AppTheme.Spacing.PagePadding, 0)
        };
        _periodFilter.SetItems(GetPeriods().Select(p => p.Label).ToArray(), _selectedPeriod);
        _periodFilter.SelectedItemChanged += (_, val) =>
        {
            _selectedPeriod = val;
            _currentPage = 1;
            _focusedItem = null;
            RefreshSummaryCards();
            BindRows();
        };

        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };

        var btnPrint = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Print Payslip",
            Size = new Size(134, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnPrint.Click += (_, _) => PrintFocusedPayslip();

        var btnExport = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Export",
            LeadingIcon = AppButtonIcon.Export,
            ShowDropdownChevron = true,
            Size = new Size(138, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnExport.Click += (_, _) => ShowExportMenu(btnExport);

        var btnRelease = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Release Payslips",
            Size = new Size(156, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
        };
        btnRelease.Click += (_, _) => ReleasePayslips();

        var supCompanyFilter = FilterDropdown.CreateSupervisorCompanyFilter(this, height: 36);
        if (supCompanyFilter is not null)
        {
            actionFlow.Controls.Add(supCompanyFilter);
        }
        actionFlow.Controls.Add(btnPrint);
        actionFlow.Controls.Add(btnExport);
        actionFlow.Controls.Add(btnRelease);
        actionBar.Controls.Add(actionFlow);
        actionBar.Controls.Add(_periodFilter);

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

        _cardTotal = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0), Title = "Total Payslips", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardNet = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(4, 0, 6, 0), Title = "Net Disbursed", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardReleased = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 4, 0), Title = "Released", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimaryDeep };
        _cardPending = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(10, 0, 0, 0), Title = "Pending Release", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.ErrorBorder };

        kpiRow.Controls.Add(_cardTotal, 0, 0);
        kpiRow.Controls.Add(_cardNet, 1, 0);
        kpiRow.Controls.Add(_cardReleased, 2, 0);
        kpiRow.Controls.Add(_cardPending, 3, 0);

        // Toolbar
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 56,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 4, AppTheme.Spacing.PagePadding, 10)
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0f));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148f + AppTheme.Spacing.PagePadding));

        _searchInput = new SearchInput
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 12, 0),
            PlaceholderText = "Search employee name, ID, or payslip ID..."
        };
        _searchInput.SearchTextChanged += (_, _) => { _currentPage = 1; BindRows(); };

        _companyFilter = new FilterDropdown { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0) };
        _companyFilter.SetItems([AppSession.ActiveCompanyName ?? "Active Company"], AppSession.ActiveCompanyName ?? "Active Company");
        _companyFilter.Visible = false;
        _companyFilter.SelectedItemChanged += (_, val) => { _selectedCompany = val; _currentPage = 1; BindRows(); };

        _statusFilter = new FilterDropdown { Dock = DockStyle.Fill };
        _statusFilter.SetItems(["All Status", "Released", "Pending"], "All Status");
        _statusFilter.SelectedItemChanged += (_, val) => { _selectedStatus = val; _currentPage = 1; BindRows(); };

        toolbar.Controls.Add(_searchInput, 0, 0);
        toolbar.Controls.Add(_companyFilter, 1, 0);
        toolbar.Controls.Add(_statusFilter, 2, 0);

        // Main Split: Grid + Preview Card
        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64f));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36f));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var leftHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite, Padding = new Padding(AppTheme.Spacing.PagePadding, 0, 0, 0) };

        _grid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.ColumnCheck("Select") { Width = "8%" },
            new AntdUI.Column("PayslipId", "ID", AntdUI.ColumnAlign.Left) { Width = "22%", Ellipsis = true },
            new AntdUI.Column("Employee", "EMPLOYEE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("NetPay", "NET PAY", AntdUI.ColumnAlign.Left) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "16%" }
        ];

        _grid.CheckedOverallChanged += (_, e) =>
        {
            foreach (var item in GetFiltered())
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

        _emptyState = new EmptyState
        {
            Title = "No payslips found",
            Description = "Try clearing your search, company, or status filter.",
            ActionText = "Reset filters",
            Visible = false
        };
        _emptyState.ActionClicked += (_, _) =>
        {
            _searchInput.Clear();
            _companyFilter.SelectedItem = "All Companies";
            _selectedCompany = "All Companies";
            _statusFilter.SelectedItem = "All Status";
            _selectedStatus = "All Status";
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

        leftHost.Controls.Add(gridHost);
        leftHost.Controls.Add(_pagination);

        // Right: Payslip Preview Card
        _previewCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 0, AppTheme.Spacing.PagePadding, 4),
            Title = "Payslip Preview",
            Subtitle = "Select an employee payslip"
        };
        _previewBody = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        _previewCard.BodyHost.Controls.Add(_previewBody);

        split.Controls.Add(leftHost, 0, 0);
        split.Controls.Add(_previewCard, 1, 0);

        Controls.Add(split);
        Controls.Add(toolbar);
        Controls.Add(kpiRow);
        Controls.Add(actionBar);

        RefreshSummaryCards();
        BindRows();
    }

    private void InitializePayslipData()
    {
        var activeEmployees = CompanyScopeLoader.LoadActiveCompanyEmployeesSync(Permission.ManagePayslips)
            .Where(e => e.Status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var period in GetPeriods())
        {
            var list = new List<PayslipItem>(activeEmployees.Count);
            for (int i = 0; i < activeEmployees.Count; i++)
            {
                var emp = activeEmployees[i];
                // Keep first period mixed (some released, some pending) for realistic workflow testing
                string status = period.DefaultStatus == "Pending" && i % 3 == 0 ? "Released" : period.DefaultStatus;
                list.Add(new PayslipItem
                {
                    PayslipId = $"PS-{period.Code}-{emp.EmployeeId.Replace("MCT-", string.Empty)}",
                    Employee = emp,
                    Period = period.Label,
                    PayDate = period.PayDate,
                    Breakdown = PayslipDocumentService.ComputeSemiMonthlyPayslip(emp),
                    Status = status
                });
            }
            _itemsByPeriod[period.Label] = list;
        }
    }

    private List<PayslipItem> CurrentPeriodItems =>
        _itemsByPeriod.TryGetValue(_selectedPeriod, out var list) ? list : [];

    private List<PayslipItem> GetFiltered()
    {
        string q = _searchInput.Text.Trim();
        return CurrentPeriodItems.Where(i =>
            (_selectedCompany == "All Companies" || i.Employee.Company == _selectedCompany) &&
            (_selectedStatus == "All Status" || i.Status == _selectedStatus) &&
            (string.IsNullOrEmpty(q) ||
             i.Employee.FullName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             i.Employee.EmployeeId.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             i.PayslipId.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private void RefreshSummaryCards()
    {
        var all = CurrentPeriodItems;
        int released = all.Count(i => i.Status == "Released");
        int pending = all.Count - released;
        decimal netSum = all.Sum(i => i.Breakdown.NetSemi);

        _cardTotal.Value = all.Count.ToString();
        _cardTotal.Subtext = _selectedPeriod;
        _cardNet.Value = $"₱{netSum:N0}";
        _cardNet.Subtext = "Semi-monthly net pay";
        _cardReleased.Value = released.ToString();
        _cardReleased.Subtext = "Available to employees";
        _cardPending.Value = pending.ToString();
        _cardPending.Subtext = pending == 0 ? "All payslips released" : "Awaiting release";
    }

    private void BindRows()
    {
        var filtered = GetFiltered();
        int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        _currentPage = Math.Max(1, Math.Min(_currentPage, totalPages));
        var pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.DataSource = pageRows.Select(item => new PayslipTableRow
        {
            Source = item,
            PayslipId = item.PayslipId,
            Employee = $"{item.Employee.FullName} ({item.Employee.EmployeeId})",
            Company = item.Employee.Company,
            NetPay = new AntdUI.CellText($"₱{item.Breakdown.NetSemi:N2}")
            {
                Fore = AppTheme.Colors.TextDark,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
            },
            Status = MctTableHelper.CreateStatusTag(item.Status)
        }).ToList();

        _grid.Visible = pageRows.Count > 0;
        _emptyState.Visible = pageRows.Count == 0;
        _pagination.SetPageInfo(pageRows.Count, filtered.Count, _currentPage, totalPages, "payslips");

        if (_focusedItem is not null && filtered.Contains(_focusedItem))
        {
            SetFocusedItem(_focusedItem);
        }
        else
        {
            SetFocusedItem(pageRows.FirstOrDefault());
        }
    }

    private void SetFocusedItem(PayslipItem? item)
    {
        _focusedItem = item;
        _previewBody.Controls.Clear();

        if (item is null)
        {
            _previewCard.Subtitle = "No payslip selected";
            _previewBody.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "Select a payslip row to inspect earnings, deductions, and export options.",
                Font = AppTheme.Typography.Body(),
                ForeColor = AppTheme.Colors.TextMuted,
                TextAlign = ContentAlignment.MiddleCenter,
                UseCompatibleTextRendering = true
            });
            return;
        }

        _previewCard.Subtitle = $"{item.PayslipId} · {item.Period}";

        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
        stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
        stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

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
            Text = $"{item.Employee.FullName} ({item.Employee.EmployeeId})",
            Font = AppTheme.Typography.CreateFont(11f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        var empMeta = new Label
        {
            Dock = DockStyle.Top,
            Height = 18,
            Text = $"{item.Employee.Company} · {item.Employee.Position}",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        empHeader.Controls.Add(empMeta);
        empHeader.Controls.Add(empTitle);

        // Breakdown Table
        var rows = new (string Key, string Val, bool Bold)[]
        {
            ("Pay Date", item.PayDate, false),
            ("Status", item.Status, true),
            ("Basic Pay (Semi-monthly)", $"₱{item.Breakdown.BasicSemi:N2}", false),
            ("Allowances (Semi-monthly)", $"₱{item.Breakdown.AllowSemi:N2}", false),
            ("Gross Pay", $"₱{item.Breakdown.GrossSemi:N2}", true),
            ("Deductions (Statutory & Tax)", $"-₱{item.Breakdown.DeductionsSemi:N2}", false)
        };

        var detailsHost = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0, 0, 0, 6)
        };

        var details = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = rows.Length,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
        for (int i = 0; i < rows.Length; i++)
        {
            details.RowStyles.Add(new RowStyle(SizeType.Absolute, 25f));
            details.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = rows[i].Key,
                Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
                ForeColor = AppTheme.Colors.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                UseCompatibleTextRendering = true,
                UseMnemonic = false
            }, 0, i);
            details.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = rows[i].Val,
                Font = AppTheme.Typography.CreateFont(9.5f, rows[i].Bold ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = rows[i].Key == "Status"
                    ? (item.Status == "Released" ? AppTheme.Colors.StatusActiveFg : AppTheme.Colors.PrimaryDeep)
                    : AppTheme.Colors.TextDark,
                TextAlign = ContentAlignment.MiddleRight,
                UseCompatibleTextRendering = true,
                UseMnemonic = false
            }, 1, i);
        }

        detailsHost.Controls.Add(details);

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
            Text = $"₱{item.Breakdown.NetSemi:N2}",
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
        btnDownloadSingle.Click += (_, _) => DownloadPayslip(item);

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
        btnPrintSingle.Click += (_, _) => PayslipDocumentService.ShowPrintPreview(FindForm(), item.Employee, item.PayslipId, item.Period, item.PayDate, item.Status);

        btnRow.Controls.Add(btnDownloadSingle, 0, 0);
        btnRow.Controls.Add(btnPrintSingle, 1, 0);

        stack.Controls.Add(empHeader, 0, 0);
        stack.Controls.Add(detailsHost, 0, 1);
        stack.Controls.Add(netBox, 0, 2);
        stack.Controls.Add(btnRow, 0, 3);
        _previewBody.Controls.Add(stack);
    }

    private void ReleasePayslips()
    {
        var filtered = GetFiltered();
        var targets = filtered.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0)
        {
            targets = filtered.Where(i => i.Status != "Released").ToList();
        }

        if (targets.Count == 0)
        {
            MessageBox.Show(FindForm(), "All matching payslips are already released.", "Payslips Released", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!ConfirmModal.Show(
            FindForm(),
            "Release Payslips",
            $"Release {targets.Count} payslip(s) for {_selectedPeriod}? Employees will be able to view and download them.",
            confirmText: "Release Payslips"))
        {
            return;
        }

        foreach (var item in targets)
        {
            item.Status = "Released";
            item.IsSelected = false;
        }

        RefreshSummaryCards();
        BindRows();
        MessageBox.Show(FindForm(), $"{targets.Count} payslip(s) for {_selectedPeriod} have been released.", "Release Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void PrintFocusedPayslip()
    {
        if (_focusedItem is null)
        {
            MessageBox.Show(FindForm(), "Please select a payslip to print.", "No Payslip Selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        PayslipDocumentService.ShowPrintPreview(FindForm(), _focusedItem.Employee, _focusedItem.PayslipId, _focusedItem.Period, _focusedItem.PayDate, _focusedItem.Status);
    }

    private async void DownloadPayslip(PayslipItem item)
    {
        if (!AppSession.ActiveCompanyId.HasValue)
        {
            MessageBox.Show(FindForm(), "No active company selected.", "Access Denied", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "PDF Document (*.pdf)|*.pdf|Word Document (*.doc)|*.doc|CSV Spreadsheet (*.csv)|*.csv|Printable HTML (*.html)|*.html",
            FileName = $"{item.Employee.EmployeeId}-{item.PayslipId}"
        };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        string ext = Path.GetExtension(sfd.FileName).ToLowerInvariant();
        var auditRes = await AppServices.Operations.RecordPayslipDownloadedAsync(
            AppSession.SessionToken,
            AppSession.ActiveCompanyId.Value,
            item.Employee.EmployeeId,
            item.PayslipId,
            ext.TrimStart('.').ToUpperInvariant());

        if (AppServices.HandleAuthorizationFailure(auditRes, FindForm()))
        {
            return;
        }

        switch (ext)
        {
            case ".pdf":
                if (!PayslipDocumentService.ExportPayslipPdf(FindForm(), item.Employee, sfd.FileName, item.PayslipId, item.Period, item.PayDate, item.Status))
                {
                    return;
                }
                break;
            case ".csv":
                File.WriteAllText(sfd.FileName, PayslipDocumentService.BuildPayslipCsv(item.Employee, item.PayslipId, item.Period, item.PayDate, item.Status), Encoding.UTF8);
                break;
            case ".doc":
                File.WriteAllText(sfd.FileName, PayslipDocumentService.BuildPayslipHtml(item.Employee, item.PayslipId, item.Period, item.PayDate, forWord: true, item.Status), Encoding.UTF8);
                break;
            default:
                File.WriteAllText(sfd.FileName, PayslipDocumentService.BuildPayslipHtml(item.Employee, item.PayslipId, item.Period, item.PayDate, forWord: false, item.Status), Encoding.UTF8);
                break;
        }

        MessageBox.Show(FindForm(), "Payslip exported successfully.", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowExportMenu(Control anchor)
    {
        PopupMenuHelper.Show(
            anchor,
            new Point(0, anchor.Height + 4),
            ("Export Payslip Summary (CSV)", ExportBatchCsv),
            ("Export Selected Payslip...", () =>
            {
                if (_focusedItem is null)
                {
                    MessageBox.Show(FindForm(), "Please select a payslip first.", "No Payslip Selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                DownloadPayslip(_focusedItem);
            }));
    }

    private void ExportBatchCsv()
    {
        var filtered = GetFiltered();
        var selected = filtered.Where(i => i.IsSelected).ToList();
        var targets = selected.Count > 0 ? selected : filtered;

        if (targets.Count == 0)
        {
            MessageBox.Show(FindForm(), "No payslips available to export.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "CSV File (*.csv)|*.csv",
            FileName = $"MCT-Payslips-{DateTime.Now:yyyyMMdd}.csv"
        };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("PayslipID,EmployeeID,EmployeeName,Company,Department,Period,PayDate,BasicSemi,AllowancesSemi,GrossPay,Deductions,NetPay,Status");
        if (!ConfirmModal.Show(
            FindForm(),
            "Release Payslips",
            $"Release {targets.Count} payslip(s) for {_selectedPeriod}? Employees will be able to view and download them.",
            confirmText: "Release Payslips"))
        {
            return;
        }

        foreach (var item in targets)
        {
            sb.AppendLine($"\"{item.PayslipId}\",\"{item.Employee.EmployeeId}\",\"{item.Employee.FullName}\",\"{item.Employee.Company}\",\"{item.Employee.Department}\",\"{item.Period}\",\"{item.PayDate}\",{item.Breakdown.BasicSemi:F2},{item.Breakdown.AllowSemi:F2},{item.Breakdown.GrossSemi:F2},{item.Breakdown.DeductionsSemi:F2},{item.Breakdown.NetSemi:F2},\"{item.Status}\"");
        }
        File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
        MessageBox.Show(FindForm(), $"Exported {targets.Count} payslip record(s).", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
