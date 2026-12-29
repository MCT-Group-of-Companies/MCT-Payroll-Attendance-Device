using Microsoft.EntityFrameworkCore;
using Npgsql;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// System Admin control (ADMIN only): manages PostgreSQL Companies, Admin/Supervisor User Accounts,
/// and read-only paginated Audit Logs.
/// </summary>
public class SystemAdminControl : UserControl, IRefreshablePage
{
    private const int AuditPageSize = 20;

    private sealed class CompanyRow
    {
        public required CompanyDto Source { get; init; }
        public required string CompanyName { get; init; }
        public required string Employees { get; init; }
        public required string Supervisors { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private sealed class UserRow
    {
        public required UserAccountDto Source { get; init; }
        public required string Code { get; init; }
        public required string Account { get; init; }
        public required AntdUI.CellTag Role { get; init; }
        public required string Companies { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private sealed class AuditRow
    {
        public required string Timestamp { get; init; }
        public required string Actor { get; init; }
        public required string Company { get; init; }
        public required string Module { get; init; }
        public required string Action { get; init; }
        public required string Target { get; init; }
        public required string Details { get; init; }
    }

    private readonly StatCard _cardCompanies;
    private readonly StatCard _cardUsers;
    private readonly StatCard _cardSupervisors;
    private readonly StatCard _cardAuditEvents;

    private readonly TabControl _tabs;
    private readonly AntdUI.Table _companiesGrid;
    private readonly AntdUI.Table _usersGrid;
    private readonly AntdUI.Table _auditGrid;
    private readonly PaginationBar _auditPagination;

    private readonly ComboBox _cboAuditModule;
    private readonly ComboBox _cboAuditAction;
    private readonly ComboBox _cboAuditCompany;
    private readonly DateTimePicker _dtAuditFrom;
    private readonly DateTimePicker _dtAuditTo;

    private IReadOnlyList<CompanyDto> _companies = [];
    private IReadOnlyList<UserAccountDto> _users = [];
    private int _auditPage = 1;

    public SystemAdminControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(AppTheme.Spacing.PagePadding, 6, AppTheme.Spacing.PagePadding, 12);

        if (!AppSession.IsAdmin)
        {
            Controls.Add(new EmptyState
            {
                Dock = DockStyle.Fill,
                Title = "Administrator Access Required",
                Description = "Only a System Administrator can manage companies, user accounts, and audit logs."
            });
            _cardCompanies = new StatCard();
            _cardUsers = new StatCard();
            _cardSupervisors = new StatCard();
            _cardAuditEvents = new StatCard();
            _tabs = new TabControl();
            _companiesGrid = MctTableHelper.CreateTable();
            _usersGrid = MctTableHelper.CreateTable();
            _auditGrid = MctTableHelper.CreateTable();
            _auditPagination = new PaginationBar();
            _cboAuditModule = new ComboBox();
            _cboAuditAction = new ComboBox();
            _cboAuditCompany = new ComboBox();
            _dtAuditFrom = new DateTimePicker();
            _dtAuditTo = new DateTimePicker();
            return;
        }

        // 1. Top Action Bar
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = AppTheme.Colors.SurfaceWhite
        };

        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };

        var btnCreateCompany = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "+ Create Company",
            Size = new Size(164, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnCreateCompany.Click += async (_, _) => await CreateCompanyAsync();

        var btnCreateUser = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.Button,
            Text = "+ Create User Account",
            Size = new Size(192, 36),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
        };
        btnCreateUser.Click += async (_, _) => await CreateUserAsync();

        actionFlow.Controls.Add(btnCreateCompany);
        actionFlow.Controls.Add(btnCreateUser);
        actionBar.Controls.Add(actionFlow);

        // 2. KPI Summary Cards
        var summaryRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 144,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 10),
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        summaryRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        for (int i = 0; i < 4; i++)
        {
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }

        _cardCompanies = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 9, 0), Title = "Companies", Subtext = "Active organizations", Icon = StatCardIcon.Payroll, AccentColor = AppTheme.Colors.PrimarySolid };
        _cardUsers = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 6, 0), Title = "Login Accounts", Subtext = "Admins & Supervisors", Icon = StatCardIcon.Employees, AccentColor = AppTheme.Colors.PrimaryDeep };
        _cardSupervisors = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 3, 0), Title = "Active Supervisors", Subtext = "Operational operators", Icon = StatCardIcon.Present, AccentColor = AppTheme.Colors.StatusActiveFg };
        _cardAuditEvents = new StatCard { Dock = DockStyle.Fill, Margin = new Padding(9, 0, 0, 0), Title = "Audit Trail", Subtext = "Recorded system events", Icon = StatCardIcon.Alert, AccentColor = AppTheme.Colors.Primary };

        summaryRow.Controls.Add(_cardCompanies, 0, 0);
        summaryRow.Controls.Add(_cardUsers, 1, 0);
        summaryRow.Controls.Add(_cardSupervisors, 2, 0);
        summaryRow.Controls.Add(_cardAuditEvents, 3, 0);

        // 3. Tabs: Companies, Users, Audit Logs
        _tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold)
        };

        var tabCompanies = new TabPage("Companies") { BackColor = AppTheme.Colors.SurfaceWhite, Padding = new Padding(0, 8, 0, 0) };
        var tabUsers = new TabPage("Users & Assignments") { BackColor = AppTheme.Colors.SurfaceWhite, Padding = new Padding(0, 8, 0, 0) };
        var tabAudit = new TabPage("Audit Logs (Read Only)") { BackColor = AppTheme.Colors.SurfaceWhite, Padding = new Padding(0, 8, 0, 0) };

        // Companies grid
        _companiesGrid = MctTableHelper.CreateTable(rowHeight: 42, headerHeight: 38);
        _companiesGrid.Columns =
        [
            new AntdUI.Column("CompanyName", "COMPANY NAME", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Employees", "ACTIVE EMPLOYEES", AntdUI.ColumnAlign.Center) { Width = "18%" },
            new AntdUI.Column("Supervisors", "ACTIVE SUPERVISORS", AntdUI.ColumnAlign.Center) { Width = "18%" },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "14%" },
            new AntdUI.Column("Action", "ACTION", AntdUI.ColumnAlign.Center) { Width = "14%" }
        ];
        _companiesGrid.CellButtonClick += (_, e) =>
        {
            if (e.Record is CompanyRow row)
            {
                PopupMenuHelper.Show(
                    _companiesGrid,
                    new Point(e.Rect.Left, e.Rect.Bottom),
                    ("Rename Company", () => _ = EditCompanyAsync(row.Source)),
                    (row.Source.IsActive ? "Deactivate Company" : "Reactivate Company", () => _ = ToggleCompanyActiveAsync(row.Source)),
                    ("Delete Company Permanently", () => _ = DeleteCompanyAsync(row.Source)));
            }
        };
        _companiesGrid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is CompanyRow row && e.Column?.Key != "Action")
            {
                var c = row.Source;
                RowSummaryModal.Show(
                    FindForm(),
                    "Company Summary",
                    null,
                    ("Company Name", c.CompanyName),
                    ("Active Employees", row.Employees),
                    ("Active Supervisors", row.Supervisors),
                    ("Status", c.IsActive ? "ACTIVE" : "INACTIVE"),
                    ("Created", c.CreatedAt.LocalDateTime.ToString("MMM d, yyyy HH:mm")));
            }
        };
        tabCompanies.Controls.Add(_companiesGrid);

        // Users grid
        _usersGrid = MctTableHelper.CreateTable(rowHeight: 44, headerHeight: 38);
        _usersGrid.Columns =
        [
            new AntdUI.Column("Code", "CODE", AntdUI.ColumnAlign.Left) { Width = "12%" },
            new AntdUI.Column("Account", "ACCOUNT", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Role", "ROLE", AntdUI.ColumnAlign.Center) { Width = "13%" },
            new AntdUI.Column("Companies", "ASSIGNED COMPANIES", AntdUI.ColumnAlign.Left) { Width = "25%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "12%" },
            new AntdUI.Column("Action", "ACTION", AntdUI.ColumnAlign.Center) { Width = "12%" }
        ];
        _usersGrid.CellButtonClick += (_, e) =>
        {
            if (e.Record is UserRow row)
            {
                bool isActive = string.Equals(row.Source.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
                var items = new List<(string Text, Action Callback)>
                {
                    ("Edit / Assign Companies", () => _ = EditUserAsync(row.Source)),
                    ("Reassign Companies", () => _ = ReassignUserCompaniesAsync(row.Source))
                };
                if (isActive && row.Source.MustChangePassword)
                {
                    items.Add(("Resend Credentials", () => _ = ResendUserCredentialsAsync(row.Source)));
                }
                items.Add((isActive ? "Deactivate Account" : "Reactivate Account", () => _ = ToggleUserActiveAsync(row.Source)));
                items.Add(("Delete Account Permanently", () => _ = DeleteUserAsync(row.Source)));

                PopupMenuHelper.Show(
                    _usersGrid,
                    new Point(e.Rect.Left, e.Rect.Bottom),
                    items.ToArray());
            }
        };
        _usersGrid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is UserRow row && e.Column?.Key != "Action")
            {
                string companies = row.Source.AssignedCompanies.Count > 0
                    ? string.Join(", ", row.Source.AssignedCompanies.Select(c => c.CompanyName))
                    : "None assigned";
                RowSummaryModal.Show(
                    FindForm(),
                    "User Account Summary",
                    row.Source.Role,
                    ("Employee Code", row.Source.EmployeeCode),
                    ("Full Name", row.Source.FullName),
                    ("Email", row.Source.Email),
                    ("Status", row.Source.Status),
                    ("Companies", companies));
            }
        };
        tabUsers.Controls.Add(_usersGrid);

        // Audit logs filter bar + grid + pagination
        var auditFilterPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 4, 0, 4)
        };

        _cboAuditModule = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 135, Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular) };
        _cboAuditModule.Items.AddRange(["All Modules", "AUTH", "AUTHZ", "COMPANY", "USER", "EMPLOYEE", "ATTENDANCE", "DEDUCTION", "PAYROLL", "PAYROLL_CONFIG", "PAYSLIP"]);
        _cboAuditModule.SelectedIndex = 0;

        _cboAuditAction = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 155, Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular) };
        _cboAuditAction.Items.AddRange(["All Actions", "CREATE", "UPDATE", "DEACTIVATE", "REACTIVATE", "REASSIGN", "DELETE", "RESET", "IMPORT", "GENERATE_PAYROLL", "DOWNLOAD_PAYSLIP", "DOWNLOAD_PAYSLIP_FAILED", "PRINT_PAYSLIP", "PRINT_PAYSLIP_FAILED", "ACCESS_DENIED", "LOGIN_SUCCESS", "LOGIN_FAILED"]);
        _cboAuditAction.SelectedIndex = 0;

        _cboAuditCompany = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular) };
        _cboAuditCompany.Items.Add("All Companies");
        _cboAuditCompany.SelectedIndex = 0;

        _dtAuditFrom = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 112, ShowCheckBox = true, Checked = false };
        _dtAuditTo = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 112, ShowCheckBox = true, Checked = false };

        var btnFilterAudit = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            Text = "Filter",
            Size = new Size(88, 30),
            CornerRadius = 6,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold)
        };
        btnFilterAudit.Click += async (_, _) =>
        {
            _auditPage = 1;
            await LoadAuditLogsAsync();
        };

        auditFilterPanel.Controls.Add(_cboAuditModule);
        auditFilterPanel.Controls.Add(_cboAuditAction);
        auditFilterPanel.Controls.Add(_cboAuditCompany);
        auditFilterPanel.Controls.Add(_dtAuditFrom);
        auditFilterPanel.Controls.Add(_dtAuditTo);
        auditFilterPanel.Controls.Add(btnFilterAudit);

        _auditGrid = MctTableHelper.CreateTable(rowHeight: 38, headerHeight: 36);
        _auditGrid.Columns =
        [
            new AntdUI.Column("Timestamp", "TIMESTAMP (UTC)", AntdUI.ColumnAlign.Left) { Width = "16%" },
            new AntdUI.Column("Actor", "ACTOR", AntdUI.ColumnAlign.Left) { Width = "14%", Ellipsis = true },
            new AntdUI.Column("Company", "COMPANY", AntdUI.ColumnAlign.Left) { Width = "13%", Ellipsis = true },
            new AntdUI.Column("Module", "MODULE", AntdUI.ColumnAlign.Center) { Width = "10%" },
            new AntdUI.Column("Action", "ACTION", AntdUI.ColumnAlign.Center) { Width = "13%" },
            new AntdUI.Column("Target", "TARGET", AntdUI.ColumnAlign.Left) { Width = "14%", Ellipsis = true },
            new AntdUI.Column("Details", "DETAILS", AntdUI.ColumnAlign.Left) { Ellipsis = true }
        ];
        _auditGrid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is AuditRow row)
            {
                RowSummaryModal.Show(
                    FindForm(),
                    "Audit Log Entry",
                    $"{row.Module} · {row.Action}",
                    ("Timestamp (UTC)", row.Timestamp),
                    ("Actor", row.Actor),
                    ("Company", row.Company),
                    ("Module", row.Module),
                    ("Action", row.Action),
                    ("Target", row.Target),
                    ("Details", row.Details));
            }
        };

        _auditPagination = new PaginationBar { Dock = DockStyle.Bottom, CurrentPage = 1, TotalPages = 1 };
        _auditPagination.PageChanged += async (_, p) =>
        {
            _auditPage = p;
            await LoadAuditLogsAsync();
        };

        tabAudit.Controls.Add(_auditGrid);
        tabAudit.Controls.Add(auditFilterPanel);
        tabAudit.Controls.Add(_auditPagination);

        _tabs.TabPages.Add(tabCompanies);
        _tabs.TabPages.Add(tabUsers);
        _tabs.TabPages.Add(tabAudit);

        Controls.Add(_tabs);
        Controls.Add(summaryRow);
        Controls.Add(actionBar);

        Load += async (_, _) => await RefreshAllAsync();
    }

    public Task RefreshDataAsync() => AppSession.IsAdmin ? RefreshAllAsync() : Task.CompletedTask;

    private async Task RefreshAllAsync()
    {
        await LoadCompaniesAsync();
        await LoadUsersAsync();
        await LoadAuditLogsAsync();
    }

    private async Task LoadCompaniesAsync()
    {
        try
        {
            var result = await AppServices.Companies.ListAsync(AppSession.SessionToken, includeInactive: true);
            if (AppServices.HandleAuthorizationFailure(result, FindForm()))
            {
                return;
            }

            _companies = result.Data ?? [];
            _cardCompanies.Value = $"{_companies.Count(c => c.IsActive)} / {_companies.Count}";

            _companiesGrid.DataSource = _companies.Select(c => new CompanyRow
            {
                Source = c,
                CompanyName = c.CompanyName,
                Employees = c.ActiveEmployeeCount.ToString(),
                Supervisors = c.AssignedSupervisorCount.ToString(),
                Status = MctTableHelper.CreateStatusTag(c.IsActive ? "Active" : "Inactive"),
                Action = new AntdUI.CellLink("manage", "Manage")
            }).ToList();

            // Refresh audit company filter dropdown
            object? previousSelection = _cboAuditCompany.SelectedItem;
            _cboAuditCompany.Items.Clear();
            _cboAuditCompany.Items.Add("All Companies");
            foreach (var c in _companies)
            {
                _cboAuditCompany.Items.Add(c.CompanyName);
            }
            _cboAuditCompany.SelectedItem = previousSelection is not null && _cboAuditCompany.Items.Contains(previousSelection)
                ? previousSelection
                : "All Companies";
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or DbUpdateException)
        {
            Data.DataChanges.MarkLoadFailed();
            ShowTransientDatabaseError("load companies");
        }
        catch (Exception)
        {
            ShowFriendlyError("Unable to load companies right now. Please try again.");
        }
    }

    private async Task LoadUsersAsync()
    {
        try
        {
            var result = await AppServices.Users.ListAsync(AppSession.SessionToken);
            if (AppServices.HandleAuthorizationFailure(result, FindForm()))
            {
                return;
            }

            _users = result.Data ?? [];
            _cardUsers.Value = _users.Count.ToString();
            _cardSupervisors.Value = _users.Count(u => u.Role == "SUPERVISOR" && u.Status == "ACTIVE").ToString();

            _usersGrid.DataSource = _users.Select(u => new UserRow
            {
                Source = u,
                Code = u.EmployeeCode,
                Account = $"{u.FullName} ({u.Email})",
                Role = MctTableHelper.CreateStatusTag(u.Role == "ADMIN" ? "Admin" : "Supervisor"),
                Companies = u.AssignedCompanies.Count == 0
                    ? "None assigned"
                    : string.Join(", ", u.AssignedCompanies.Select(c => c.CompanyName)),
                Status = MctTableHelper.CreateStatusTag(
                    u.Status == "ACTIVE"
                        ? (u.MustChangePassword ? "Pending Setup" : "Active")
                        : "Inactive"),
                Action = new AntdUI.CellLink("manage", "Manage")
            }).ToList();
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or DbUpdateException)
        {
            ShowTransientDatabaseError("load user accounts");
        }
        catch (Exception)
        {
            ShowFriendlyError("Unable to load user accounts right now. Please try again.");
        }
    }

    private async Task LoadAuditLogsAsync()
    {
        try
        {
            string? mod = _cboAuditModule.SelectedIndex > 0 ? _cboAuditModule.SelectedItem?.ToString() : null;
            string? act = _cboAuditAction.SelectedIndex > 0 ? _cboAuditAction.SelectedItem?.ToString() : null;
            long? companyId = null;
            if (_cboAuditCompany.SelectedIndex > 0)
            {
                string? selectedName = _cboAuditCompany.SelectedItem?.ToString();
                companyId = _companies.FirstOrDefault(c => c.CompanyName == selectedName)?.CompanyId;
            }

            DateTimeOffset? fromUtc = _dtAuditFrom.Checked
                ? new DateTimeOffset(_dtAuditFrom.Value.Date, TimeSpan.Zero)
                : null;
            DateTimeOffset? toUtc = _dtAuditTo.Checked
                ? new DateTimeOffset(_dtAuditTo.Value.Date.AddDays(1).AddTicks(-1), TimeSpan.Zero)
                : null;

            var result = await AppServices.AuditLogs.QueryAsync(
                AppSession.SessionToken,
                new AuditLogQueryFilter(mod, act, companyId, fromUtc, toUtc, _auditPage, AuditPageSize));

            if (AppServices.HandleAuthorizationFailure(result, FindForm()) || result.Data is null)
            {
                return;
            }

            _cardAuditEvents.Value = result.Data.TotalCount.ToString("N0");

            _auditGrid.DataSource = result.Data.Items.Select(a => new AuditRow
            {
                Timestamp = a.CreatedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                Actor = a.ActorName,
                Company = a.CompanyName,
                Module = a.Module,
                Action = a.Action,
                Target = a.RecordId.HasValue ? $"{a.TableName} #{a.RecordId}" : a.TableName,
                Details = a.NewValues ?? a.OldValues ?? "-"
            }).ToList();

            _auditPagination.SetPageInfo(result.Data.Items.Count, result.Data.TotalCount, result.Data.Page, result.Data.TotalPages);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or DbUpdateException)
        {
            ShowTransientDatabaseError("load audit logs");
        }
        catch (Exception)
        {
            ShowFriendlyError("Unable to load audit logs right now. Please try again.");
        }
    }

    private async Task CreateCompanyAsync()
    {
        using var modal = new CompanyEditorModal(
            onSubmitAsync: (name, isActive) =>
                AppServices.Companies.CreateAsync(AppSession.SessionToken, name, isActive));

        DialogResult dialogResult = modal.ShowDialog(FindForm());
        if (dialogResult == DialogResult.Abort && modal.LastResult is not null)
        {
            AppServices.HandleAuthorizationFailure(modal.LastResult, FindForm());
            return;
        }

        if (dialogResult == DialogResult.OK)
        {
            await RefreshAllAsync();
        }
    }

    private async Task EditCompanyAsync(CompanyDto company)
    {
        using var modal = new CompanyEditorModal(
            company,
            onSubmitAsync: (name, _) =>
                AppServices.Companies.UpdateAsync(AppSession.SessionToken, company.CompanyId, name));

        DialogResult dialogResult = modal.ShowDialog(FindForm());
        if (dialogResult == DialogResult.Abort && modal.LastResult is not null)
        {
            AppServices.HandleAuthorizationFailure(modal.LastResult, FindForm());
            return;
        }

        if (dialogResult == DialogResult.OK)
        {
            await RefreshAllAsync();
        }
    }

    private async Task ToggleCompanyActiveAsync(CompanyDto company)
    {
        bool nextActive = !company.IsActive;
        string prompt = nextActive
            ? $"Reactivate {company.CompanyName}? Previously inactivated staff will remain INACTIVE until explicitly reactivated or reassigned."
            : $"Deactivate {company.CompanyName}? Active employees in this company and supervisors left with zero active companies will be set to INACTIVE immediately.";

        if (!ConfirmModal.Show(FindForm(), nextActive ? "Reactivate Company" : "Deactivate Company", prompt, isDestructive: !nextActive))
        {
            return;
        }

        try
        {
            var result = await AppServices.Companies.SetActiveAsync(AppSession.SessionToken, company.CompanyId, nextActive);
            if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
            {
                await RefreshAllAsync();
            }
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or DbUpdateException)
        {
            ShowTransientDatabaseError(nextActive ? "reactivate the company" : "deactivate the company");
        }
        catch (Exception)
        {
            ShowFriendlyError($"Unable to {(nextActive ? "reactivate" : "deactivate")} the company right now. Please try again.");
        }
    }

    private async Task DeleteCompanyAsync(CompanyDto company)
    {
        using var modal = new DeleteCompanyConfirmModal(
            company,
            () => AppServices.Companies.DeleteAsync(AppSession.SessionToken, company.CompanyId));

        DialogResult dialogResult = modal.ShowDialog(FindForm());
        if (dialogResult == DialogResult.Abort && modal.LastResult is not null)
        {
            AppServices.HandleAuthorizationFailure(modal.LastResult, FindForm());
            return;
        }

        if (dialogResult == DialogResult.OK && modal.LastResult?.Data is { } deleted)
        {
            MessageBox.Show(
                FindForm(),
                $"Deleted '{deleted.CompanyName}'. Inactivated {deleted.InactivatedEmployeesCount} employee(s) and {deleted.InactivatedSupervisorsCount} supervisor(s).",
                "Company Deleted",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            await RefreshAllAsync();
        }
    }

    private void ShowTransientDatabaseError(string actionDescription)
    {
        ShowFriendlyError($"Unable to {actionDescription} due to a temporary database connection issue. Please try again.");
    }

    private void ShowFriendlyError(string message)
    {
        var owner = FindForm();
        if (owner is not null && !owner.IsDisposed)
        {
            MessageBox.Show(
                owner,
                message,
                "Notice",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private async Task CreateUserAsync()
    {
        var activeCompanies = _companies.Where(c => c.IsActive).ToList();
        using var modal = new UserAccountEditorModal(
            activeCompanies,
            onCreateAsync: request => AppServices.Users.CreateAsync(AppSession.SessionToken, request));

        DialogResult dialogResult = modal.ShowDialog(FindForm());
        if (dialogResult == DialogResult.Abort && modal.LastResult is not null)
        {
            AppServices.HandleAuthorizationFailure(modal.LastResult, FindForm());
            return;
        }

        if (dialogResult != DialogResult.OK)
        {
            return;
        }

        if (modal.SavedUser is { } createdUser)
        {
            using var successModal = new UserCreatedSuccessModal(createdUser);
            successModal.ShowDialog(FindForm());
        }

        try
        {
            await RefreshAllAsync();
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or DbUpdateException)
        {
            ShowFriendlyError("The user account was created, but refreshing the list encountered a temporary database issue.");
        }
        catch (Exception)
        {
            ShowFriendlyError("The user account was created, but the list could not be refreshed right now.");
        }
    }

    private async Task EditUserAsync(UserAccountDto user)
    {
        var activeCompanies = _companies.Where(c => c.IsActive).ToList();
        using var modal = new UserAccountEditorModal(
            activeCompanies,
            user,
            onUpdateAsync: request => AppServices.Users.UpdateAsync(AppSession.SessionToken, user.EmployeeId, request));

        DialogResult dialogResult = modal.ShowDialog(FindForm());
        if (dialogResult == DialogResult.Abort && modal.LastResult is not null)
        {
            AppServices.HandleAuthorizationFailure(modal.LastResult, FindForm());
            return;
        }

        if (dialogResult != DialogResult.OK)
        {
            return;
        }

        try
        {
            await RefreshAllAsync();
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or DbUpdateException)
        {
            ShowTransientDatabaseError("refresh the user list");
        }
        catch (Exception)
        {
            ShowFriendlyError("Changes were saved, but the list could not be refreshed right now.");
        }
    }

    private async Task ReassignUserCompaniesAsync(UserAccountDto user)
    {
        var activeCompanies = _companies.Where(c => c.IsActive).ToList();
        if (activeCompanies.Count == 0)
        {
            ShowFriendlyError("No active companies exist to reassign this user.");
            return;
        }

        using var modal = new ReassignEmployeeCompanyModal(user, activeCompanies);
        if (modal.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var result = await AppServices.Employees.ReassignCompanyAsync(
            AppSession.SessionToken,
            user.EmployeeId,
            modal.SelectedCompanyIds,
            modal.KeepInactive);

        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            await RefreshAllAsync();
        }
    }

    private async Task ToggleUserActiveAsync(UserAccountDto user)
    {
        bool nextActive = !string.Equals(user.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);
        var result = await AppServices.Users.SetActiveAsync(AppSession.SessionToken, user.EmployeeId, nextActive);
        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            await RefreshAllAsync();
        }
    }

    private async Task ResendUserCredentialsAsync(UserAccountDto user)
    {
        if (!ConfirmModal.Show(
            FindForm(),
            "Resend Temporary Credentials",
            $"Generate a new 72-hour temporary password and email it to {user.FullName} ({user.Email})?",
            confirmText: "Resend Credentials",
            isDestructive: false))
        {
            return;
        }

        var result = await AppServices.Users.ResendTemporaryCredentialsAsync(AppSession.SessionToken, user.EmployeeId);
        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            MessageBox.Show(
                FindForm(),
                $"Fresh 72-hour temporary credentials were sent to {user.Email}.",
                "Credentials Sent",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            await RefreshAllAsync();
        }
    }

    private async Task DeleteUserAsync(UserAccountDto user)
    {
        if (!ConfirmModal.Show(
            FindForm(),
            "Permanently Delete Account",
            $"Permanently delete {user.FullName} ({user.Email})? This cannot be undone.",
            confirmText: "Delete Permanently",
            isDestructive: true))
        {
            return;
        }

        var result = await AppServices.Users.DeleteAsync(AppSession.SessionToken, user.EmployeeId);
        if (!AppServices.HandleAuthorizationFailure(result, FindForm()))
        {
            await RefreshAllAsync();
        }
    }
}
