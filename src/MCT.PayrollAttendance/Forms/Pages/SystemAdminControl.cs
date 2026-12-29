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
        public required string TimestampLocal { get; init; }
        public required string TimestampUtc { get; init; }
        public required string Actor { get; init; }
        public required string Company { get; init; }
        public required string Module { get; init; }
        public required string ActionName { get; init; }
        public required AntdUI.CellTag Action { get; init; }
        public required string Target { get; init; }
        public required string Details { get; init; }
        public required string PreviousValues { get; init; }
        public required string NewValues { get; init; }
        public required AntdUI.CellButton View { get; init; }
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

    private readonly FilterDropdown _cboAuditModule;
    private readonly FilterDropdown _cboAuditAction;
    private readonly FilterDropdown _cboAuditCompany;
    private readonly AntdUI.DatePickerRange _dtAuditRange;
    private bool _suppressAuditFilterReload;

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
            _cboAuditModule = new FilterDropdown();
            _cboAuditAction = new FilterDropdown();
            _cboAuditCompany = new FilterDropdown();
            _dtAuditRange = new AntdUI.DatePickerRange();
            return;
        }

        // 1. Top Action Bar
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 50,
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
            Size = new Size(180, 40),
            Font = AppTheme.Typography.CreateFont(11f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        btnCreateCompany.Click += async (_, _) => await CreateCompanyAsync();

        var btnCreateUser = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.Button,
            Text = "+ Create User Account",
            Size = new Size(210, 40),
            Font = AppTheme.Typography.CreateFont(11f, FontStyle.Bold)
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
            Font = AppTheme.Typography.CreateFont(12f, FontStyle.Bold),
            Padding = new Point(18, 8)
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
            Height = 48,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 4, 0, 4)
        };

        _cboAuditModule = new FilterDropdown { Size = new Size(170, 38), Margin = new Padding(0, 0, 8, 0) };
        _cboAuditModule.SetFontSize(10.5f);
        _cboAuditModule.SetItems(["All Modules", "AUTH", "AUTHZ", "COMPANY", "USER", "EMPLOYEE", "ATTENDANCE", "DEDUCTION", "PAYROLL", "PAYROLL_CONFIG", "PAYSLIP"], "All Modules");
        _cboAuditModule.SetAccessibleName("Filter by module");
        _cboAuditModule.SelectedItemChanged += async (_, _) =>
        {
            if (_suppressAuditFilterReload) return;
            _auditPage = 1;
            await LoadAuditLogsAsync();
        };

        _cboAuditAction = new FilterDropdown { Size = new Size(205, 38), Margin = new Padding(0, 0, 8, 0) };
        _cboAuditAction.SetFontSize(10.5f);
        _cboAuditAction.SetItems(["All Actions", "CREATE", "UPDATE", "DEACTIVATE", "REACTIVATE", "REASSIGN", "DELETE", "RESET", "IMPORT", "GENERATE_PAYROLL", "DOWNLOAD_PAYSLIP", "DOWNLOAD_PAYSLIP_FAILED", "PRINT_PAYSLIP", "PRINT_PAYSLIP_FAILED", "ACCESS_DENIED", "LOGIN_SUCCESS", "LOGIN_FAILED"], "All Actions");
        _cboAuditAction.SetAccessibleName("Filter by action");
        _cboAuditAction.SelectedItemChanged += async (_, _) =>
        {
            if (_suppressAuditFilterReload) return;
            _auditPage = 1;
            await LoadAuditLogsAsync();
        };

        _cboAuditCompany = new FilterDropdown { Size = new Size(220, 38), Margin = new Padding(0, 0, 8, 0) };
        _cboAuditCompany.SetFontSize(10.5f);
        _cboAuditCompany.SetItems(["All Companies"], "All Companies");
        _cboAuditCompany.SetAccessibleName("Filter by company");
        _cboAuditCompany.SelectedItemChanged += async (_, _) =>
        {
            if (_suppressAuditFilterReload) return;
            _auditPage = 1;
            await LoadAuditLogsAsync();
        };

        _dtAuditRange = new AntdUI.DatePickerRange
        {
            Size = new Size(300, 38),
            Margin = new Padding(0, 0, 8, 0),
            Padding = new Padding(0, 0, 4, 0),
            PlaceholderStart = "From date",
            PlaceholderEnd = "To date",
            Format = "MM/dd/yyyy",
            AllowClear = true,
            Radius = AppTheme.Radii.InputLarge,
            BorderWidth = 1f,
            BorderColor = AppTheme.Colors.BorderInput,
            BorderHover = AppTheme.Colors.PrimarySolid,
            BorderActive = AppTheme.Colors.PrimaryFocus,
            BackColor = AppTheme.Colors.SurfaceWhite,
            ForeColor = AppTheme.Colors.TextDark,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            WaveSize = 0,
            AccessibleName = "Filter by date range"
        };
        _dtAuditRange.ValueChanged += async (_, _) =>
        {
            if (_suppressAuditFilterReload) return;
            _auditPage = 1;
            await LoadAuditLogsAsync();
        };
        _dtAuditRange.ClearClick += async (_, _) =>
        {
            if (_suppressAuditFilterReload) return;
            _dtAuditRange.Value = null;
            _auditPage = 1;
            await LoadAuditLogsAsync();
        };

        var btnClearAuditFilters = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Clear",
            Size = new Size(84, 38),
            CornerRadius = AppTheme.Radii.InputLarge,
            Margin = new Padding(0),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold)
        };
        btnClearAuditFilters.Click += async (_, _) =>
        {
            _suppressAuditFilterReload = true;
            _cboAuditModule.SelectedItem = "All Modules";
            _cboAuditAction.SelectedItem = "All Actions";
            _cboAuditCompany.SelectedItem = "All Companies";
            _dtAuditRange.Value = null;
            _suppressAuditFilterReload = false;

            _auditPage = 1;
            await LoadAuditLogsAsync();
        };

        auditFilterPanel.Controls.Add(_cboAuditModule);
        auditFilterPanel.Controls.Add(_cboAuditAction);
        auditFilterPanel.Controls.Add(_cboAuditCompany);
        auditFilterPanel.Controls.Add(_dtAuditRange);
        auditFilterPanel.Controls.Add(btnClearAuditFilters);

        _auditGrid = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 36);
        _auditGrid.Columns =
        [
            new AntdUI.Column("TimestampLocal", "TIMESTAMP", AntdUI.ColumnAlign.Left) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Actor", "ACTOR", AntdUI.ColumnAlign.Left) { Width = "14%", Ellipsis = true },
            new AntdUI.Column("Company", "COMPANY", AntdUI.ColumnAlign.Left) { Width = "15%", Ellipsis = true },
            new AntdUI.Column("Module", "MODULE", AntdUI.ColumnAlign.Center) { Width = "10%", Ellipsis = true },
            new AntdUI.Column("Action", "ACTION", AntdUI.ColumnAlign.Center)
            {
                Width = "15%",
                Style = new AntdUI.Table.CellStyleInfo { Font = AppTheme.Typography.CreateFont(8.5f, FontStyle.Bold) }
            },
            new AntdUI.Column("Target", "TARGET", AntdUI.ColumnAlign.Left) { Width = "15%", Ellipsis = true },
            new AntdUI.Column("View", "DETAILS", AntdUI.ColumnAlign.Center) { Width = "8%" }
        ];
        _auditGrid.CellButtonClick += (_, e) =>
        {
            if (e.Record is AuditRow row)
            {
                OpenAuditEntryModal(row);
            }
        };
        _auditGrid.CellDoubleClick += (_, e) =>
        {
            if (e.Record is AuditRow row)
            {
                OpenAuditEntryModal(row);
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
            string previousSelection = _cboAuditCompany.SelectedItem;
            var companyOptions = new List<string> { "All Companies" };
            companyOptions.AddRange(_companies.Select(c => c.CompanyName));
            string nextSelection = companyOptions.Contains(previousSelection)
                ? previousSelection
                : "All Companies";
            _cboAuditCompany.SetItems(companyOptions, nextSelection);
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
            string? mod = _cboAuditModule.SelectedItem != "All Modules" ? _cboAuditModule.SelectedItem : null;
            string? act = _cboAuditAction.SelectedItem != "All Actions" ? _cboAuditAction.SelectedItem : null;
            long? companyId = null;
            if (_cboAuditCompany.SelectedItem != "All Companies")
            {
                string selectedName = _cboAuditCompany.SelectedItem;
                companyId = _companies.FirstOrDefault(c => c.CompanyName == selectedName)?.CompanyId;
            }

            DateTimeOffset? fromUtc = _dtAuditRange.Value is { Length: >= 1 } rangeStart
                ? new DateTimeOffset(rangeStart[0].Date, TimeSpan.Zero)
                : null;
            DateTimeOffset? toUtc = _dtAuditRange.Value is { Length: >= 2 } rangeEnd
                ? new DateTimeOffset(rangeEnd[1].Date.AddDays(1).AddTicks(-1), TimeSpan.Zero)
                : null;

            var result = await AppServices.AuditLogs.QueryAsync(
                AppSession.SessionToken,
                new AuditLogQueryFilter(mod, act, companyId, fromUtc, toUtc, _auditPage, AuditPageSize));

            if (AppServices.HandleAuthorizationFailure(result, FindForm()) || result.Data is null)
            {
                return;
            }

            _cardAuditEvents.Value = result.Data.TotalCount.ToString("N0");

            const string eyeSvg = "<svg viewBox=\"0 0 24 24\"><path d=\"M12 5C7 5 2.73 8.11 1 12.5 2.73 16.89 7 20 12 20s9.27-3.11 11-7.5C21.27 8.11 17 5 12 5zm0 12.5A5 5 0 1 1 12 7.5a5 5 0 0 1 0 10zm0-8a3 3 0 1 0 0 6 3 3 0 0 0 0-6z\"/></svg>";

            _auditGrid.DataSource = result.Data.Items.Select(a => new AuditRow
            {
                TimestampLocal = a.CreatedAt.LocalDateTime.ToString("MMM dd, yyyy hh:mm tt"),
                TimestampUtc = a.CreatedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                Actor = a.ActorName,
                Company = string.Equals(a.CompanyName, "(Global / Deleted)", StringComparison.OrdinalIgnoreCase) ? "Global" : a.CompanyName,
                Module = a.Module,
                ActionName = a.Action,
                Action = CreateAuditActionTag(a.Action),
                Target = a.RecordId.HasValue ? $"{a.TableName} #{a.RecordId}" : a.TableName,
                Details = FormatAuditDetails(a.NewValues ?? a.OldValues),
                PreviousValues = FormatAuditDetails(a.OldValues),
                NewValues = FormatAuditDetails(a.NewValues),
                View = new AntdUI.CellButton("view", string.Empty, AntdUI.TTypeMini.Default)
                {
                    IconSvg = eyeSvg,
                    Ghost = true,
                    BorderWidth = 0f
                }
            }).ToList();

            _auditPagination.SetPageInfo(result.Data.Items.Count, result.Data.TotalCount, result.Data.Page, result.Data.TotalPages, "audit events");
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
        string title = nextActive ? "Reactivate Account" : "Deactivate Account";
        string message = nextActive
            ? $"Reactivate {user.FullName} ({user.Email})? This account will be able to sign in again."
            : $"Deactivate {user.FullName} ({user.Email})? Any active sessions will be signed out immediately and this account will no longer be able to sign in.";

        if (!ConfirmModal.Show(
            FindForm(),
            title,
            message,
            confirmText: nextActive ? "Reactivate" : "Deactivate",
            isDestructive: !nextActive))
        {
            return;
        }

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

    private void OpenAuditEntryModal(AuditRow row)
    {
        RowSummaryModal.Show(
            FindForm(),
            "Audit Log Entry",
            $"{row.Module} • {row.ActionName}",
            ("Timestamp (Local)", row.TimestampLocal),
            ("Timestamp (UTC)", row.TimestampUtc),
            ("Actor", row.Actor),
            ("Company", row.Company),
            ("Module", row.Module),
            ("Action", row.ActionName),
            ("Target", row.Target),
            ("Previous Values", row.PreviousValues),
            ("New Values", row.NewValues));
    }

    private static AntdUI.CellTag CreateAuditActionTag(string action)
    {
        var normalized = (action ?? string.Empty).Trim().ToUpperInvariant();
        var type = normalized switch
        {
            "LOGIN_SUCCESS" or "CREATE" or "REACTIVATE" => AntdUI.TTypeMini.Success,
            "UPDATE" or "REASSIGN" or "IMPORT" or "GENERATE_PAYROLL" or "DOWNLOAD_PAYSLIP" => AntdUI.TTypeMini.Primary,
            "DEACTIVATE" or "RESET" => AntdUI.TTypeMini.Warn,
            "DELETE" or "LOGIN_FAILED" or "ACCESS_DENIED" => AntdUI.TTypeMini.Error,
            _ => AntdUI.TTypeMini.Default
        };

        return new AntdUI.CellTag(string.IsNullOrWhiteSpace(action) ? "-" : action, type);
    }

    private static string FormatAuditDetails(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return "-";
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                var lines = new List<string>();
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var valText = prop.Value.ValueKind switch
                    {
                        System.Text.Json.JsonValueKind.String => prop.Value.GetString() ?? "",
                        System.Text.Json.JsonValueKind.Null => "null",
                        _ => prop.Value.ToString()
                    };
                    lines.Add($"{prop.Name}: {valText}");
                }

                return lines.Count > 0 ? string.Join(Environment.NewLine, lines) : "-";
            }

            return System.Text.Json.JsonSerializer.Serialize(
                doc.RootElement,
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }
        catch (System.Text.Json.JsonException)
        {
            return rawJson.Trim();
        }
    }
}
