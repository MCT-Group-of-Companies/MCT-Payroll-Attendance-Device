using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Operations;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// PostgreSQL-backed Employee Management directory.
/// Admins manage regular EMPLOYEE records across all companies (including Reassign Company);
/// Supervisors manage regular EMPLOYEE records strictly within AppSession.ActiveCompanyId.
/// </summary>
public class EmployeeManagementControl : UserControl, IRefreshablePage
{
    private sealed class EmployeeTableRow
    {
        public required EmployeeDto SourceDto { get; init; }
        public required EmployeeRecord SourceRecord { get; init; }
        public required string EmployeeId { get; init; }
        public required string FullName { get; init; }
        public required AntdUI.CellTag Role { get; init; }
        public required string Company { get; init; }
        public required string Shift { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required string BasicSalary { get; init; }
        public required string DateHired { get; init; }
        public required AntdUI.CellButton Action { get; init; }
    }

    private const int PageSize = 8;

    private readonly StatCard _cardTotal;
    private readonly StatCard _cardActive;
    private readonly StatCard _cardInactive;
    private readonly StatCard _cardRecent;

    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _companyFilter;
    private readonly FilterDropdown _shiftFilter;
    private readonly FilterDropdown _statusFilter;

    private readonly AntdUI.Table _grid;
    private readonly EmptyState _emptyState;
    private readonly PaginationBar _pagination;

    private IReadOnlyList<EmployeeDto> _loadedEmployees = [];
    private IReadOnlyList<CompanyDto> _adminCompanies = [];
    private IReadOnlyList<EmployeeDto> _lastFiltered = [];
    private int _currentPage = 1;

    public event EventHandler<(EmployeeRecord Employee, string DestinationKey, long EmployeeDbId)>? EmployeePageRequested;

    public EmployeeManagementControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(AppTheme.Spacing.PagePadding, 4, AppTheme.Spacing.PagePadding, 12);

        // 1. Top Action Bar
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 44,
            BackColor = AppTheme.Colors.SurfaceWhite
        };

        var btnAdd = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            Text = "+ Add Employee",
            Size = new Size(168, 36),
            CornerRadius = AppTheme.Radii.Button,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        btnAdd.Click += async (_, _) => await OpenAddEmployeeModalAsync();

        var btnExport = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Export Employees",
            LeadingIcon = AppButtonIcon.Export,
            ShowDropdownChevron = true,
            Size = new Size(198, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        btnExport.Click += (_, _) => ShowExportMenu(btnExport);

        var supCompanyFilter = FilterDropdown.CreateSupervisorCompanyFilter(this, height: 36);

        actionBar.Resize += (_, _) =>
        {
            btnExport.Location = new Point(actionBar.Width - btnExport.Width, 4);
            btnAdd.Location = new Point(btnExport.Left - 10 - btnAdd.Width, 4);
            if (supCompanyFilter is not null)
            {
                supCompanyFilter.Location = new Point(Math.Max(0, btnAdd.Left - 10 - supCompanyFilter.Width), 4);
            }
        };
        if (supCompanyFilter is not null)
        {
            actionBar.Controls.Add(supCompanyFilter);
        }
        actionBar.Controls.Add(btnAdd);
        actionBar.Controls.Add(btnExport);

        // 2. Summary Cards
        var summaryRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 148,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0, 6, 0, 10),
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        summaryRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        for (int i = 0; i < 4; i++)
        {
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }

        _cardTotal = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 9, 0), Title = "Total Employees", Subtext = "All staff in scope", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardActive = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 6, 0), Title = "Active Employees", Subtext = "Currently active", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardInactive = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 3, 0), Title = "Inactive Employees", Subtext = "Inactive / Resigned / Terminated", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.ErrorBorder };
        _cardRecent = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(9, 0, 0, 0), Title = "Recently Hired", Subtext = "Joined within last 90 days", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimaryDeep };

        summaryRow.Controls.Add(_cardTotal, 0, 0);
        summaryRow.Controls.Add(_cardActive, 1, 0);
        summaryRow.Controls.Add(_cardInactive, 2, 0);
        summaryRow.Controls.Add(_cardRecent, 3, 0);

        // 3. Filter Bar (Company filter shown ONLY for Admins; Supervisors use the global AppHeader switcher)
        var filterBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 52,
            ColumnCount = AppSession.IsAdmin ? 4 : 3,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 8),
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        if (AppSession.IsAdmin)
        {
            filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180f));
        }
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150f));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160f));

        _searchInput = new SearchInput
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 10, 0),
            PlaceholderText = "Search by employee name or code..."
        };
        _searchInput.SearchTextChanged += (_, _) => ResetPageAndBind();

        _companyFilter = CreateFilter(["All Companies"], "All Companies");
        _shiftFilter = CreateFilter(["All Shifts", "Morning", "Night"], "All Shifts");
        _statusFilter = CreateFilter(["All Statuses", "Active", "Inactive", "Resigned", "Terminated"], "All Statuses");
        _statusFilter.Margin = new Padding(0);

        filterBar.Controls.Add(_searchInput, 0, 0);
        if (AppSession.IsAdmin)
        {
            filterBar.Controls.Add(_companyFilter, 1, 0);
            filterBar.Controls.Add(_shiftFilter, 2, 0);
            filterBar.Controls.Add(_statusFilter, 3, 0);
        }
        else
        {
            _companyFilter.Visible = false;
            filterBar.Controls.Add(_shiftFilter, 1, 0);
            filterBar.Controls.Add(_statusFilter, 2, 0);
        }

        // 4. Table
        var gridHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 6, 0, 0)
        };

        _grid = MctTableHelper.CreateTable(rowHeight: 44, headerHeight: 38);
        _grid.Columns =
        [
            new AntdUI.Column("EmployeeId", "EMPLOYEE ID", AntdUI.ColumnAlign.Left) { Width = "12%" },
            new AntdUI.Column("FullName", "FULL NAME", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Role", "ROLE", AntdUI.ColumnAlign.Center) { Width = "10%" },
            new AntdUI.Column("Company", "COMPANY", AntdUI.ColumnAlign.Left) { Width = "15%", Ellipsis = true },
            new AntdUI.Column("Shift", "SHIFT", AntdUI.ColumnAlign.Center) { Width = "9%" },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "10%" },
            new AntdUI.Column("BasicSalary", "DAILY RATE", AntdUI.ColumnAlign.Right) { Width = "12%" },
            new AntdUI.Column("DateHired", "DATE HIRED", AntdUI.ColumnAlign.Center) { Width = "11%" },
            new AntdUI.Column("Action", "ACTIONS", AntdUI.ColumnAlign.Center) { Width = "8%" }
        ];

        _grid.CellButtonClick += (_, e) =>
        {
            if (e.Record is EmployeeTableRow row)
            {
                bool isActive = string.Equals(row.SourceDto.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
                bool isAdminRow = string.Equals(row.SourceDto.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);
                bool isSupervisorRow = string.Equals(row.SourceDto.Role, AuthRepository.RoleSupervisor, StringComparison.OrdinalIgnoreCase);
                bool canManageLifecycle = !isAdminRow && (AppSession.IsAdmin || !isSupervisorRow);

                var actions = new List<(string Label, Action Handler)>();

                if (AppSession.IsAdmin || !isSupervisorRow)
                {
                    actions.Add(("Edit Employee", () => _ = OpenEditEmployeeModalAsync(row.SourceDto, row.SourceRecord)));
                }

                actions.Add(("View Profile", () => OpenDetailsHub(row.SourceRecord, row.SourceDto.EmployeeId)));

                if (canManageLifecycle)
                {
                    actions.Add((isActive ? "Deactivate" : "Reactivate", () => _ = ToggleEmployeeActiveAsync(row.SourceDto)));

                    if (AppSession.IsAdmin)
                    {
                        actions.Add(("Reassign Company", () => _ = OpenReassignModalAsync(row.SourceDto)));
                    }

                    actions.Add(("Delete Permanently", () => _ = DeleteEmployeeAsync(row.SourceDto)));
                }

                PopupMenuHelper.Show(_grid, new Point(e.Rect.Left, e.Rect.Bottom), actions.ToArray());
            }
        };

        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is EmployeeTableRow row)
            {
                OpenDetailsHub(row.SourceRecord, row.SourceDto.EmployeeId);
            }
        };

        _emptyState = new EmptyState
        {
            Title = "No employees found",
            Description = "Try adjusting your filters or add a new employee.",
            ActionText = "Reset filters",
            Visible = false
        };
        _emptyState.ActionClicked += (_, _) => ResetAllFilters();

        gridHost.Controls.Add(_grid);
        gridHost.Controls.Add(_emptyState);

        _pagination = new PaginationBar { Dock = DockStyle.Bottom, TotalPages = 1, CurrentPage = 1 };
        _pagination.PageChanged += (_, page) =>
        {
            _currentPage = page;
            BindRows();
        };

        Controls.Add(gridHost);
        Controls.Add(filterBar);
        Controls.Add(summaryRow);
        Controls.Add(actionBar);
        Controls.Add(_pagination);

        AppSession.ActiveCompanyChanged += OnActiveCompanyChanged;
        Load += async (_, _) => await LoadEmployeesAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            AppSession.ActiveCompanyChanged -= OnActiveCompanyChanged;
        }
        base.Dispose(disposing);
    }

    private void OnActiveCompanyChanged()
    {
        if (!IsDisposed)
        {
            _ = LoadEmployeesAsync();
        }
    }

    private FilterDropdown CreateFilter(string[] items, string defaultItem)
    {
        var dd = new FilterDropdown { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0) };
        dd.SetItems(items, defaultItem);
        dd.SelectedItemChanged += (_, _) => ResetPageAndBind();
        return dd;
    }

    public Task RefreshDataAsync() => LoadEmployeesAsync();

    private async Task LoadEmployeesAsync()
    {
        try
        {
            if (AppSession.IsAdmin)
            {
                var companiesRes = await AppServices.Companies.ListAsync(AppSession.SessionToken, includeInactive: true);
                if (AppServices.HandleAuthorizationFailure(companiesRes, FindForm()))
                {
                    return;
                }
                _adminCompanies = companiesRes.Data ?? [];
                var filterItems = new List<string> { "All Companies" };
                filterItems.AddRange(_adminCompanies.Select(c => c.CompanyName));
                _companyFilter.SetItems(filterItems.ToArray(), "All Companies");
            }

            long? companyScope = AppSession.IsSupervisor ? AppSession.ActiveCompanyId : null;
            var result = await AppServices.Employees.ListAsync(
                AppSession.SessionToken,
                companyIdFilter: companyScope,
                isActiveCompanyContext: AppSession.IsSupervisor);

            if (AppServices.HandleAuthorizationFailure(result, FindForm()))
            {
                return;
            }
            _loadedEmployees = result.Data ?? [];
            RefreshSummaryCards();
            BindRows();
        }
        catch (Exception ex)
        {
            _loadedEmployees = [];
            RefreshSummaryCards();
            BindRows();
            if (FindForm() is { IsDisposed: false } owner)
            {
                MessageBox.Show(
                    owner,
                    $"Unable to load employees from Supabase: {ex.Message}",
                    "Database Connection Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }

    private void ResetPageAndBind()
    {
        _currentPage = 1;
        BindRows();
    }

    private void ResetAllFilters()
    {
        _searchInput.Clear();
        if (AppSession.IsAdmin) _companyFilter.SelectedItem = "All Companies";
        _shiftFilter.SelectedItem = "All Shifts";
        _statusFilter.SelectedItem = "All Statuses";
        ResetPageAndBind();
    }

    private void RefreshSummaryCards()
    {
        int total = _loadedEmployees.Count;
        int active = _loadedEmployees.Count(e => string.Equals(e.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase));
        int inactive = total - active;
        DateOnly cutoff = DateOnly.FromDateTime(DateTime.Today.AddDays(-90));
        int recent = _loadedEmployees.Count(e => e.DateHired >= cutoff);

        _cardTotal.Value = total.ToString();
        _cardActive.Value = active.ToString();
        _cardInactive.Value = inactive.ToString();
        _cardRecent.Value = recent.ToString();
    }

    private void BindRows()
    {
        string q = (_searchInput.Text ?? string.Empty).Trim();
        string companySel = AppSession.IsAdmin ? _companyFilter.SelectedItem : "All Companies";
        string shiftSel = _shiftFilter.SelectedItem;
        string statusSel = _statusFilter.SelectedItem;

        IEnumerable<EmployeeDto> filtered = _loadedEmployees;
        if (!string.IsNullOrWhiteSpace(q))
        {
            filtered = filtered.Where(e =>
                e.EmployeeName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.EmployeeCode.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        if (AppSession.IsAdmin && !string.Equals(companySel, "All Companies", StringComparison.OrdinalIgnoreCase))
        {
            long? selectedCompanyId = _adminCompanies
                .FirstOrDefault(c => string.Equals(c.CompanyName, companySel, StringComparison.OrdinalIgnoreCase))
                ?.CompanyId;
            if (selectedCompanyId.HasValue)
            {
                filtered = filtered.Where(e => e.AssignedCompanies.Any(c => c.CompanyId == selectedCompanyId.Value));
            }
        }

        if (!string.Equals(shiftSel, "All Shifts", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(e => string.Equals(e.Shift, shiftSel, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.Equals(statusSel, "All Statuses", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(e => string.Equals(e.Status, statusSel, StringComparison.OrdinalIgnoreCase));
        }

        _lastFiltered = filtered.ToList();

        int totalPages = Math.Max(1, (int)Math.Ceiling(_lastFiltered.Count / (double)PageSize));
        _currentPage = Math.Max(1, Math.Min(_currentPage, totalPages));
        var pageRows = _lastFiltered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList();

        _grid.DataSource = pageRows.Select(emp => new EmployeeTableRow
        {
            SourceDto = emp,
            SourceRecord = ToEmployeeRecord(emp),
            EmployeeId = emp.EmployeeCode,
            FullName = emp.EmployeeName,
            Role = MctTableHelper.CreateStatusTag(FormatRoleLabel(emp.Role)),
            Company = emp.CompanyNames,
            Shift = EmployeeDirectoryService.FormatShiftDisplay(emp.Shift),
            Status = MctTableHelper.CreateStatusTag(FormatStatusLabel(emp.Status)),
            BasicSalary = $"₱{emp.BasicSalary:N2}",
            DateHired = emp.DateHired.ToString("MMM dd, yyyy"),
            Action = new AntdUI.CellButton("actions", string.Empty, AntdUI.TTypeMini.Default)
            {
                IconSvg = "<svg viewBox=\"0 0 24 24\"><circle cx=\"12\" cy=\"5\" r=\"2.1\"/><circle cx=\"12\" cy=\"12\" r=\"2.1\"/><circle cx=\"12\" cy=\"19\" r=\"2.1\"/></svg>",
                IconRatio = 0.9f,
                Ghost = true,
                BorderWidth = 0f,
                BackHover = AppTheme.Colors.SurfaceMuted,
                Fore = AppTheme.Colors.TextSecondary,
                Radius = 8
            }
        }).ToList();

        bool hasRows = pageRows.Count > 0;
        _grid.Visible = hasRows;
        _emptyState.Visible = !hasRows;
        _pagination.SetPageInfo(pageRows.Count, _lastFiltered.Count, _currentPage, totalPages);
    }

    private async Task OpenAddEmployeeModalAsync()
    {
        IReadOnlyList<AssignedCompanyInfo> availableCompanies = AppSession.IsAdmin
            ? _adminCompanies.Where(c => c.IsActive).Select(c => new AssignedCompanyInfo(c.CompanyId, c.CompanyName)).ToList()
            : (AppSession.ActiveCompanyId.HasValue && !string.IsNullOrWhiteSpace(AppSession.ActiveCompanyName)
                ? [new AssignedCompanyInfo(AppSession.ActiveCompanyId.Value, AppSession.ActiveCompanyName!)]
                : []);

        if (availableCompanies.Count == 0)
        {
            MessageBox.Show(FindForm(), "No active company is available to assign a new employee.", "No Active Company", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string nextCode = $"EMP-{DateTime.Now:yyyy}-{_loadedEmployees.Count + 1:D3}";
        using var modal = new AddEmployeeModal(
            nextCode,
            null,
            availableCompanies,
            lockCompany: AppSession.IsSupervisor,
            onSubmitAsync: input => AppServices.Employees.CreateAsync(
                AppSession.SessionToken,
                new CreateEmployeeRequest(
                    CompanyIds: input.CompanyIds,
                    EmployeeCode: input.EmployeeCode,
                    EmployeeName: input.FullName,
                    Email: input.Email,
                    SalaryType: "DAILY",
                    BasicSalary: input.BasicSalary,
                    Status: input.Status.ToUpperInvariant(),
                    DateHired: input.DateHired,
                    Shift: input.Shift.ToUpperInvariant(),
                    WorkingDays: EmployeeDirectoryService.FormatWorkingDays(input.WorkingDays),
                    HasSss: input.HasSss,
                    SssAmount: input.SssAmount,
                    HasPhilHealth: input.HasPhilHealth,
                    PhilHealthAmount: input.PhilHealthAmount,
                    HasPagIbig: input.HasPagIbig,
                    PagIbigAmount: input.PagIbigAmount,
                    HasCashBond: input.HasCashBond,
                    CashBondAmount: input.CashBondAmount,
                    HasOthers: input.HasOthers,
                    OthersAmount: input.OthersAmount,
                    HasWithholdingTax: input.HasWithholdingTax,
                    WithholdingTaxAmount: input.WithholdingTaxAmount,
                    RestDays: RestDaysOf(input.WorkingDays))),
            supervisorAssignedCompanyIds: AppSession.IsSupervisor && AppSession.ActiveCompanyId.HasValue ? [AppSession.ActiveCompanyId.Value] : null,
            activeCompanyId: AppSession.ActiveCompanyId);

        DialogResult dialogResult = modal.ShowDialog(FindForm());
        if (dialogResult == DialogResult.Abort && modal.LastResult is not null)
        {
            AppServices.HandleAuthorizationFailure(modal.LastResult, FindForm());
            return;
        }

        if (dialogResult == DialogResult.OK)
        {
            await LoadEmployeesAsync();
        }
    }

    private async Task OpenEditEmployeeModalAsync(EmployeeDto dto, EmployeeRecord record)
    {
        bool isAdminTarget = string.Equals(dto.Role, AuthRepository.RoleAdmin, StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<AssignedCompanyInfo> availableCompanies = AppSession.IsAdmin
            ? _adminCompanies.Where(c => c.IsActive).Select(c => new AssignedCompanyInfo(c.CompanyId, c.CompanyName)).ToList()
            : (AppSession.ActiveCompanyId.HasValue && !string.IsNullOrWhiteSpace(AppSession.ActiveCompanyName)
                ? [new AssignedCompanyInfo(AppSession.ActiveCompanyId.Value, AppSession.ActiveCompanyName!)]
                : []);

        using var modal = new AddEmployeeModal(
            dto.EmployeeCode,
            record,
            availableCompanies,
            lockCompany: isAdminTarget || AppSession.IsSupervisor,
            onSubmitAsync: input => AppServices.Employees.UpdateAsync(
                AppSession.SessionToken,
                dto.EmployeeId,
                new UpdateEmployeeRequest(
                    ActiveCompanyId: AppSession.IsSupervisor ? AppSession.ActiveCompanyId : input.CompanyIds.FirstOrDefault(),
                    EmployeeCode: input.EmployeeCode,
                    EmployeeName: input.FullName,
                    Email: input.Email,
                    SalaryType: dto.SalaryType,
                    BasicSalary: input.BasicSalary,
                    Status: input.Status.ToUpperInvariant(),
                    CompanyIds: input.CompanyIds,
                    DateHired: input.DateHired,
                    Shift: input.Shift.ToUpperInvariant(),
                    WorkingDays: EmployeeDirectoryService.FormatWorkingDays(input.WorkingDays),
                    HasSss: input.HasSss,
                    SssAmount: input.SssAmount,
                    HasPhilHealth: input.HasPhilHealth,
                    PhilHealthAmount: input.PhilHealthAmount,
                    HasPagIbig: input.HasPagIbig,
                    PagIbigAmount: input.PagIbigAmount,
                    HasCashBond: input.HasCashBond,
                    CashBondAmount: input.CashBondAmount,
                    HasOthers: input.HasOthers,
                    OthersAmount: input.OthersAmount,
                    HasWithholdingTax: input.HasWithholdingTax,
                    WithholdingTaxAmount: input.WithholdingTaxAmount,
                    RestDays: RestDaysOf(input.WorkingDays))),
            supervisorAssignedCompanyIds: AppSession.IsSupervisor && AppSession.ActiveCompanyId.HasValue ? [AppSession.ActiveCompanyId.Value] : null,
            activeCompanyId: AppSession.ActiveCompanyId);

        DialogResult dialogResult = modal.ShowDialog(FindForm());
        if (dialogResult == DialogResult.Abort && modal.LastResult is not null)
        {
            AppServices.HandleAuthorizationFailure(modal.LastResult, FindForm());
            return;
        }

        if (dialogResult == DialogResult.OK)
        {
            await LoadEmployeesAsync();
            if (modal.LastResult?.Data?.Recalculated?.Summary is { Length: > 0 } summary)
            {
                UiKit.Info(this, $"{dto.EmployeeName} was saved.{summary}", "Employee Saved");
            }
        }
    }

    private async Task ToggleEmployeeActiveAsync(EmployeeDto dto)
    {
        bool nextActive = !string.Equals(dto.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
        var result = await AppServices.Employees.SetActiveAsync(
            AppSession.SessionToken,
            dto.EmployeeId,
            nextActive,
            AppSession.IsSupervisor ? AppSession.ActiveCompanyId : dto.AssignedCompanies.FirstOrDefault()?.CompanyId);

        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            await LoadEmployeesAsync();
        }
    }

    private async Task OpenReassignModalAsync(EmployeeDto dto)
    {
        var activeCompanies = _adminCompanies.Where(c => c.IsActive).ToList();
        if (activeCompanies.Count == 0)
        {
            MessageBox.Show(FindForm(), "No active companies exist to reassign this employee.", "No Active Company", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var modal = new ReassignEmployeeCompanyModal(dto, activeCompanies);
        if (modal.ShowDialog(FindForm()) != DialogResult.OK) return;

        var result = await AppServices.Employees.ReassignCompanyAsync(
            AppSession.SessionToken,
            dto.EmployeeId,
            modal.SelectedCompanyIds,
            modal.KeepInactive);

        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            await LoadEmployeesAsync();
        }
    }

    private async Task DeleteEmployeeAsync(EmployeeDto dto)
    {
        if (!ConfirmModal.Show(
            FindForm(),
            "Permanently Delete Employee",
            $"Permanently delete {dto.EmployeeName} ({dto.EmployeeCode}) and all their attendance and payroll history?",
            confirmText: "Delete Permanently",
            isDestructive: true))
        {
            return;
        }

        var result = await AppServices.Employees.DeleteAsync(
            AppSession.SessionToken,
            dto.EmployeeId,
            AppSession.IsSupervisor ? AppSession.ActiveCompanyId : dto.AssignedCompanies.FirstOrDefault()?.CompanyId);

        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            await LoadEmployeesAsync();
        }
    }

    private void OpenDetailsHub(EmployeeRecord emp, long employeeDbId)
    {
        using var modal = new EmployeeDetailsHubModal(emp);
        if (modal.ShowDialog(FindForm()) == DialogResult.OK && !string.IsNullOrEmpty(modal.SelectedDestination))
        {
            EmployeePageRequested?.Invoke(this, (emp, modal.SelectedDestination, employeeDbId));
        }
    }

    private void ShowExportMenu(Control anchor)
    {
        PopupMenuHelper.Show(
            anchor,
            new Point(0, anchor.Height + 4),
            ("Export as CSV (.csv)", ExportEmployeesCsv));
    }

    private void ExportEmployeesCsv()
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "CSV Files (*.csv)|*.csv",
            FileName = $"MCT-Employees-{DateTime.Now:yyyyMMdd}.csv"
        };
        if (sfd.ShowDialog(FindForm()) != DialogResult.OK) return;

        var sb = new StringBuilder();
        sb.AppendLine("Employee Code,Full Name,Company,Shift,Status,Daily Rate,Date Hired");
        foreach (var e in _lastFiltered)
        {
            sb.AppendLine($"\"{e.EmployeeCode}\",\"{e.EmployeeName}\",\"{e.CompanyNames}\",\"{EmployeeDirectoryService.FormatShiftDisplay(e.Shift)}\",\"{e.Status}\",{e.BasicSalary:F2},\"{e.DateHired:yyyy-MM-dd}\"");
        }
        File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
        MessageBox.Show(FindForm(), $"Exported {_lastFiltered.Count} employee record(s) to CSV.", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static EmployeeRecord ToEmployeeRecord(EmployeeDto dto) => new(
        EmployeeId: dto.EmployeeCode,
        Initials: ComputeInitials(dto.EmployeeName),
        FullName: dto.EmployeeName,
        CompanyNames: dto.CompanyNames,
        Shift: EmployeeDirectoryService.FormatShiftDisplay(dto.Shift),
        Status: FormatStatusLabel(dto.Status),
        DateHired: dto.DateHired.ToDateTime(TimeOnly.MinValue),
        Email: dto.Email ?? string.Empty,
        BasicSalary: dto.BasicSalary,
        Allowances: dto.ActiveAllowances,
        WorkingDays: EmployeeDirectoryService.ParseWorkingDays(dto.WorkingDays),
        HasSss: dto.HasSss,
        HasPhilHealth: dto.HasPhilHealth,
        HasPagIbig: dto.HasPagIbig,
        HasCashBond: dto.HasCashBond,
        HasOthers: dto.HasOthers,
        SssAmount: dto.SssAmount,
        PhilHealthAmount: dto.PhilHealthAmount,
        PagIbigAmount: dto.PagIbigAmount,
        CashBondAmount: dto.CashBondAmount,
        OthersAmount: dto.OthersAmount,
        HasWithholdingTax: dto.HasWithholdingTax,
        WithholdingTaxAmount: dto.WithholdingTaxAmount,
        AssignedCompanies: dto.AssignedCompanies,
        DbEmployeeId: dto.EmployeeId,
        DatabaseId: dto.EmployeeId,
        ShiftName: dto.ShiftName ?? string.Empty);

    private static short RestDaysOf(bool[] workingDays) =>
        (short)Enumerable.Range(0, Math.Min(7, workingDays.Length)).Where(day => !workingDays[day]).Sum(day => 1 << day);

    private static string ComputeInitials(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "EM";
        }

        string[] parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            return parts[0].Length >= 2 ? parts[0][..2].ToUpperInvariant() : parts[0].ToUpperInvariant();
        }

        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }

    private static string FormatStatusLabel(string status) =>
        string.IsNullOrWhiteSpace(status)
            ? "Active"
            : char.ToUpperInvariant(status[0]) + status[1..].ToLowerInvariant();

    private static string FormatRoleLabel(string role) => role?.Trim().ToUpperInvariant() switch
    {
        AuthRepository.RoleAdmin => "Admin",
        AuthRepository.RoleSupervisor => "Supervisor",
        _ => "Employee"
    };
}
