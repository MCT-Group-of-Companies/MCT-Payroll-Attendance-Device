using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// System Admin page: Admin-only management of company departments, multi-department supervisor assignments,
/// and per-supervisor module access configuration.
/// </summary>
public class SystemAdminControl : UserControl
{
    private const int PageSize = 5;

    private sealed class AccountTableRow
    {
        public required UserAccountRecord Source { get; init; }
        public required string AccountId { get; init; }
        public required string Account { get; init; }
        public required AntdUI.CellTag Role { get; init; }
        public required string Departments { get; init; }
        public required string ModuleAccess { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Configure { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private sealed class DepartmentTableRow
    {
        public required DepartmentRecord Source { get; init; }
        public required string DepartmentId { get; init; }
        public required string Name { get; init; }
        public required string Description { get; init; }
        public required string Supervisors { get; init; }
        public required string Employees { get; init; }
        public required AntdUI.CellTag Status { get; init; }
    }

    private readonly StatCard _cardDepartments;
    private readonly StatCard _cardSupervisors;
    private readonly StatCard _cardActiveAccounts;
    private readonly StatCard _cardCoverage;

    private readonly SearchInput _searchInput;
    private readonly FilterDropdown _departmentFilter;
    private readonly AntdUI.Table _accountsGrid;
    private readonly EmptyState _accountsEmpty;
    private readonly PaginationBar _accountsPagination;
    private readonly AntdUI.Table _departmentsGrid;

    private string _selectedDepartment = "All Departments";
    private int _currentPage = 1;

    public SystemAdminControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(0, 8, 0, 12);

        if (!SessionContext.IsAdmin)
        {
            Controls.Add(new EmptyState
            {
                Dock = DockStyle.Fill,
                Title = "Administrator Access Required",
                Description = "Only the System Administrator can manage departments and supervisor accounts."
            });
            _cardDepartments = new StatCard();
            _cardSupervisors = new StatCard();
            _cardActiveAccounts = new StatCard();
            _cardCoverage = new StatCard();
            _searchInput = new SearchInput();
            _departmentFilter = new FilterDropdown();
            _accountsGrid = MctTableHelper.CreateTable();
            _accountsEmpty = new EmptyState();
            _accountsPagination = new PaginationBar();
            _departmentsGrid = MctTableHelper.CreateTable();
            return;
        }

        // 1. Top Action Bar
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

        var btnCreateDept = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "+ Create Department",
            Size = new Size(176, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnCreateDept.Click += (_, _) => OpenCreateDepartmentModal();

        var btnCreateSupervisor = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.Button,
            Text = "+ Create Supervisor Account",
            Size = new Size(220, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
        };
        btnCreateSupervisor.Click += (_, _) => OpenCreateSupervisorModal();

        actionFlow.Controls.Add(btnCreateDept);
        actionFlow.Controls.Add(btnCreateSupervisor);
        actionBar.Controls.Add(actionFlow);

        // 2. KPI Summary Row
        var kpiRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 136,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 10)
        };
        for (int i = 0; i < 4; i++)
        {
            kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }
        kpiRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _cardDepartments = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0), Title = "Total Departments", Subtext = "Active company units", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardSupervisors = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0), Title = "Supervisor Accounts", Subtext = "Department-scoped access", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardActiveAccounts = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0), Title = "Active Accounts", Subtext = "Enabled system logins", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimaryDeep };
        _cardCoverage = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0), Title = "Dept Coverage", Subtext = "With assigned supervisor", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.Primary };

        kpiRow.Controls.Add(_cardDepartments, 0, 0);
        kpiRow.Controls.Add(_cardSupervisors, 1, 0);
        kpiRow.Controls.Add(_cardActiveAccounts, 2, 0);
        kpiRow.Controls.Add(_cardCoverage, 3, 0);

        // 3. Main Split: Accounts (top) + Departments (bottom)
        var mainSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(AppTheme.Spacing.PagePadding, 0, AppTheme.Spacing.PagePadding, 0)
        };
        mainSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        mainSplit.RowStyles.Add(new RowStyle(SizeType.Percent, 58f));
        mainSplit.RowStyles.Add(new RowStyle(SizeType.Percent, 42f));

        // 3a. Supervisor & Admin Accounts Section
        var accountsCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Title = "Supervisor & Admin Accounts",
            Subtitle = "Assign one or more departments and configure which payroll modules each supervisor can access.",
            Margin = new Padding(0, 0, 0, 12)
        };

        var accountsBody = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };

        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 42,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Margin = new Padding(0, 0, 0, 8)
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210f));
        toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _searchInput = new SearchInput
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Search by name, email, or department...",
            Margin = new Padding(0, 0, 10, 0)
        };
        _searchInput.SearchTextChanged += (_, _) => { _currentPage = 1; BindAccounts(); };

        _departmentFilter = new FilterDropdown { Dock = DockStyle.Fill };
        _departmentFilter.SelectedItemChanged += (_, dept) =>
        {
            _selectedDepartment = dept;
            _currentPage = 1;
            BindAccounts();
        };

        toolbar.Controls.Add(_searchInput, 0, 0);
        toolbar.Controls.Add(_departmentFilter, 1, 0);

        _accountsGrid = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 34);
        _accountsGrid.Columns =
        [
            new AntdUI.Column("AccountId", "ID", AntdUI.ColumnAlign.Left) { Width = "85" },
            new AntdUI.Column("Account", "NAME & EMAIL", AntdUI.ColumnAlign.Left) { Width = "220" },
            new AntdUI.Column("Role", "ROLE", AntdUI.ColumnAlign.Center) { Width = "95" },
            new AntdUI.Column("Departments", "ASSIGNED DEPTS", AntdUI.ColumnAlign.Left) { Width = "165" },
            new AntdUI.Column("ModuleAccess", "MODULE ACCESS", AntdUI.ColumnAlign.Left) { Width = "140" },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "90" },
            new AntdUI.Column("Configure", "ACCESS", AntdUI.ColumnAlign.Center) { Width = "95" },
            new AntdUI.Column("Action", "ACCOUNT", AntdUI.ColumnAlign.Center) { Width = "95" }
        ];
        _accountsGrid.CellClick += OnAccountsGridCellClick;

        _accountsEmpty = new EmptyState
        {
            Dock = DockStyle.Fill,
            Visible = false,
            Title = "No accounts match your filter",
            Description = "Try clearing your search query or switching the department filter.",
            ActionText = "Reset Filters"
        };
        _accountsEmpty.ActionClicked += (_, _) =>
        {
            _searchInput.Clear();
            _selectedDepartment = "All Departments";
            _departmentFilter.SelectedItem = "All Departments";
            _currentPage = 1;
            BindAccounts();
        };

        var accountsTableHost = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        accountsTableHost.Controls.Add(_accountsGrid);
        accountsTableHost.Controls.Add(_accountsEmpty);

        _accountsPagination = new PaginationBar { Dock = DockStyle.Bottom, Height = 38 };
        _accountsPagination.PageChanged += (_, page) => { _currentPage = page; BindAccounts(); };

        accountsBody.Controls.Add(accountsTableHost);
        accountsBody.Controls.Add(_accountsPagination);
        accountsBody.Controls.Add(toolbar);
        accountsCard.BodyHost.Controls.Add(accountsBody);

        // 3b. Departments Section
        var departmentsCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Title = "Company Departments",
            Subtitle = "Departments available for employee assignment and supervisor scoping."
        };

        _departmentsGrid = MctTableHelper.CreateTable(rowHeight: 38, headerHeight: 34);
        _departmentsGrid.Columns =
        [
            new AntdUI.Column("DepartmentId", "DEPT ID", AntdUI.ColumnAlign.Left) { Width = "95" },
            new AntdUI.Column("Name", "DEPARTMENT", AntdUI.ColumnAlign.Left) { Width = "150" },
            new AntdUI.Column("Description", "DESCRIPTION", AntdUI.ColumnAlign.Left) { Width = "300" },
            new AntdUI.Column("Supervisors", "SUPERVISORS", AntdUI.ColumnAlign.Center) { Width = "110" },
            new AntdUI.Column("Employees", "STAFF", AntdUI.ColumnAlign.Center) { Width = "90" },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "100" }
        ];
        departmentsCard.BodyHost.Controls.Add(_departmentsGrid);

        mainSplit.Controls.Add(accountsCard, 0, 0);
        mainSplit.Controls.Add(departmentsCard, 0, 1);

        Controls.Add(mainSplit);
        Controls.Add(kpiRow);
        Controls.Add(actionBar);

        AdminStore.Shared.DataChanged += OnAdminDataChanged;
        Disposed += (_, _) => AdminStore.Shared.DataChanged -= OnAdminDataChanged;

        RefreshAll();
    }

    private void OnAdminDataChanged(object? sender, EventArgs e)
    {
        if (InvokeRequired)
        {
            BeginInvoke(RefreshAll);
            return;
        }
        RefreshAll();
    }

    private void RefreshAll()
    {
        RefreshDepartmentFilter();
        RefreshSummaryCards();
        BindAccounts();
        BindDepartments();
    }

    private void RefreshDepartmentFilter()
    {
        var items = new List<string> { "All Departments" };
        items.AddRange(AdminStore.Shared.GetDepartmentNames());
        if (!items.Contains(_selectedDepartment, StringComparer.OrdinalIgnoreCase))
        {
            _selectedDepartment = "All Departments";
        }
        _departmentFilter.SetItems(items.ToArray(), _selectedDepartment);
    }

    private void RefreshSummaryCards()
    {
        var depts = AdminStore.Shared.GetDepartments();
        var accounts = AdminStore.Shared.GetAccounts();
        var supervisors = accounts.Where(a => a.Role == UserRole.Supervisor).ToList();
        int activeAccounts = accounts.Count(a => a.IsActive);
        int coveredDepts = depts.Count(d => supervisors.Any(s =>
            s.IsActive &&
            s.Departments.Any(assigned => string.Equals(assigned, d.Name, StringComparison.OrdinalIgnoreCase))));

        _cardDepartments.Value = depts.Count.ToString();
        _cardSupervisors.Value = supervisors.Count.ToString();
        _cardActiveAccounts.Value = activeAccounts.ToString();
        _cardCoverage.Value = $"{coveredDepts} / {depts.Count}";
    }

    private void BindAccounts()
    {
        string q = _searchInput.Text.Trim();
        var all = AdminStore.Shared.GetAccounts();

        var filtered = all.Where(a =>
            (string.IsNullOrEmpty(q) ||
             a.FullName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             a.Email.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             a.DepartmentDisplay.Contains(q, StringComparison.OrdinalIgnoreCase)) &&
            (_selectedDepartment == "All Departments" ||
             (a.Role == UserRole.Supervisor &&
              a.Departments.Any(d => string.Equals(d, _selectedDepartment, StringComparison.OrdinalIgnoreCase)))))
            .ToList();

        int total = filtered.Count;
        int totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        _currentPage = Math.Clamp(_currentPage, 1, totalPages);

        if (total == 0)
        {
            _accountsGrid.Visible = false;
            _accountsEmpty.Visible = true;
            _accountsPagination.SetPageInfo(0, 0, 1, 1, "accounts");
            return;
        }

        _accountsEmpty.Visible = false;
        _accountsGrid.Visible = true;

        var pageRows = filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).Select(a =>
        {
            string moduleSummary = a.Role == UserRole.Admin
                ? "Full System"
                : (a.AllowedModules.Count == PayrollModules.AllKeys.Length
                    ? $"All ({a.AllowedModules.Count})"
                    : $"{a.AllowedModules.Count} of {PayrollModules.AllKeys.Length}");

            return new AccountTableRow
            {
                Source = a,
                AccountId = a.AccountId,
                Account = $"{a.FullName}\n{a.Email}",
                Role = a.Role == UserRole.Admin
                    ? new AntdUI.CellTag("Admin", AntdUI.TTypeMini.Primary)
                    : new AntdUI.CellTag("Supervisor", AntdUI.TTypeMini.Info),
                Departments = a.DepartmentDisplay,
                ModuleAccess = moduleSummary,
                Status = MctTableHelper.CreateStatusTag(a.IsActive ? "Active" : "Inactive"),
                Configure = new AntdUI.CellLink(
                    "configure",
                    a.Role == UserRole.Admin ? "-" : "Configure")
                {
                    Enabled = a.Role != UserRole.Admin
                },
                Action = new AntdUI.CellLink(
                    "toggle",
                    a.Role == UserRole.Admin ? "Protected" : (a.IsActive ? "Deactivate" : "Activate"))
                {
                    Enabled = a.Role != UserRole.Admin
                }
            };
        }).ToList();

        _accountsGrid.DataSource = pageRows;
        _accountsPagination.SetPageInfo(pageRows.Count, total, _currentPage, totalPages, "accounts");
    }

    private void BindDepartments()
    {
        var depts = AdminStore.Shared.GetDepartments();
        var accounts = AdminStore.Shared.GetAccounts();
        var employees = EmployeeDirectoryService.SharedEmployees;

        var rows = depts.Select(d =>
        {
            int supervisorCount = accounts.Count(a =>
                a.Role == UserRole.Supervisor &&
                a.IsActive &&
                a.Departments.Any(assigned => string.Equals(assigned, d.Name, StringComparison.OrdinalIgnoreCase)));
            int staffCount = employees.Count(e =>
                string.Equals(e.Department, d.Name, StringComparison.OrdinalIgnoreCase));

            return new DepartmentTableRow
            {
                Source = d,
                DepartmentId = d.DepartmentId,
                Name = d.Name,
                Description = string.IsNullOrWhiteSpace(d.Description) ? "-" : d.Description,
                Supervisors = supervisorCount.ToString(),
                Employees = staffCount.ToString(),
                Status = MctTableHelper.CreateStatusTag(d.IsActive ? "Active" : "Inactive")
            };
        }).ToList();

        _departmentsGrid.DataSource = rows;
    }

    private void OnAccountsGridCellClick(object? sender, AntdUI.TableClickEventArgs e)
    {
        if (e.RowIndex <= 0 || e.Record is not AccountTableRow row || row.Source.Role == UserRole.Admin)
        {
            return;
        }

        if (e.Column?.Key == "Configure")
        {
            using var modal = new ConfigureSupervisorModal(row.Source);
            modal.ShowDialog(FindForm());
            return;
        }

        if (e.Column?.Key != "Action")
        {
            return;
        }

        bool nextActive = !row.Source.IsActive;
        string verb = nextActive ? "Activate" : "Deactivate";
        if (!ConfirmModal.Show(
            FindForm(),
            $"{verb} Supervisor Account",
            $"{verb} {row.Source.FullName} ({row.Source.DepartmentDisplay})?",
            confirmText: verb,
            isDestructive: !nextActive))
        {
            return;
        }

        try
        {
            AdminStore.Shared.SetAccountActive(SessionContext.CurrentUser, row.Source.AccountId, nextActive);
        }
        catch (Exception ex)
        {
            MessageBox.Show(FindForm(), ex.Message, "System Admin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenCreateDepartmentModal()
    {
        using var modal = new CreateDepartmentModal();
        modal.ShowDialog(FindForm());
    }

    private void OpenCreateSupervisorModal()
    {
        string? preselect = _selectedDepartment != "All Departments" ? _selectedDepartment : null;
        using var modal = new CreateSupervisorModal(preselect);
        modal.ShowDialog(FindForm());
    }
}
