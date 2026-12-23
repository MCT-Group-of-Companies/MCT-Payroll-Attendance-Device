using System.Globalization;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Modals;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>
/// Tabbed Payroll Configuration page covering Salary Computation Rules, Schedules &amp; Periods,
/// Overtime/Late/Undertime Rates, Allowance Configuration, Contribution Rates, and Tax Settings.
/// </summary>
public class PayrollConfigControl : UserControl
{
    private sealed class PeriodRow
    {
        public required PayrollPeriodRecord Source { get; init; }
        public required string PeriodId { get; init; }
        public required string Label { get; init; }
        public required string CutoffType { get; init; }
        public required string PayDate { get; init; }
        public required AntdUI.CellTag Status { get; init; }
    }

    private sealed class AllowanceRow
    {
        public required AllowanceRuleRecord Source { get; init; }
        public required string Name { get; init; }
        public required string Amount { get; init; }
        public required string Taxable { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private readonly Dictionary<string, AppButton> _tabButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Control> _tabPanels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Panel _tabContentHost;
    private string _activeTab = "Salary";

    private readonly AppTextBox _txtWorkingDays;
    private readonly AppTextBox _txtHoursPerDay;
    private readonly AppTextBox _txtSemiDivisor;

    private readonly AppTextBox _txtOtMultiplier;
    private readonly AppTextBox _txtLateMultiplier;
    private readonly AppTextBox _txtUndertimeMultiplier;
    private readonly AppTextBox _txtGraceMinutes;
    private readonly AppTextBox _txtShiftStart;
    private readonly AppTextBox _txtShiftEnd;

    private readonly AppTextBox _txtSssRate;
    private readonly AppTextBox _txtPhilHealthRate;
    private readonly AppTextBox _txtPagIbigFixed;

    private readonly CheckBox _chkEnableTax;
    private readonly AppTextBox _txtTaxThreshold;
    private readonly AppTextBox _txtTaxRate;

    private readonly AntdUI.Table _periodsGrid;
    private readonly AntdUI.Table _allowancesGrid;

    public PayrollConfigControl()
    {
        DoubleBuffered = true;
        BackColor = AppTheme.Colors.SurfaceWhite;
        Dock = DockStyle.Fill;
        Padding = new Padding(AppTheme.Spacing.PagePadding, 8, AppTheme.Spacing.PagePadding, 16);

        // 1. Top Action Bar (Reset + Save)
        var actionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 0, 0, 8)
        };

        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };

        var btnReset = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Reset Defaults",
            Size = new Size(136, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Margin = new Padding(0)
        };
        btnReset.Click += async (_, _) =>
        {
            if (ConfirmModal.Show(FindForm(), "Reset Configuration", "Restore all payroll computation rules, rates, and tax settings to defaults?", "Reset", isDestructive: true))
            {
                var previous = PayrollConfigStore.Shared.Current;
                var auditRes = await AppServices.Operations.RecordPayrollConfigChangedAsync(
                    AppSession.SessionToken,
                    AppSession.ActiveCompanyId,
                    "RESET",
                    "payroll_config",
                    previous,
                    PayrollConfiguration.Default);

                if (AppServices.HandleAuthorizationFailure(auditRes, FindForm()))
                {
                    return;
                }

                PayrollConfigStore.Shared.ResetToDefaults();
                LoadFromStore();
            }
        };

        actionFlow.Controls.Add(btnReset);
        actionBar.Controls.Add(actionFlow);

        // 2. Tab Bar
        var tabBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 48,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 2, 0, 10)
        };

        (string Key, string Label)[] tabs =
        [
            ("Salary", "Salary Rules"),
            ("Schedules", "Schedules & Periods"),
            ("TimeRates", "OT, Late & Undertime"),
            ("Allowances", "Allowances"),
            ("Contributions", "Contribution Rates"),
            ("Tax", "Tax Settings")
        ];

        foreach (var (key, label) in tabs)
        {
            var tabBtn = new AppButton
            {
                Variant = AppButtonVariant.SecondaryOutline,
                Text = label,
                AutoSize = false,
                Size = new Size(TextRenderer.MeasureText(label, AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold)).Width + 28, 34),
                Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
                Margin = new Padding(0, 0, 8, 0)
            };
            tabBtn.Click += (_, _) => SelectTab(key);
            _tabButtons[key] = tabBtn;
            tabBar.Controls.Add(tabBtn);
        }

        // 3. Tab Content Host
        _tabContentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(0, 4, 0, 0)
        };

        // Tab 1: Salary Computation Rules
        var salaryCard = new SectionCard
        {
            Dock = DockStyle.Top,
            Height = 200,
            Title = "Salary Computation Rules",
            Subtitle = "Monthly working days, daily hours, and semi-monthly divisor used across payroll computations."
        };
        var salaryGrid = Create3ColGrid();
        _txtWorkingDays = CreateNumField("Working Days / Month");
        _txtHoursPerDay = CreateNumField("Hours / Day");
        _txtSemiDivisor = CreateNumField("Semi-Monthly Divisor");
        salaryGrid.Controls.Add(_txtWorkingDays, 0, 0);
        salaryGrid.Controls.Add(_txtHoursPerDay, 1, 0);
        salaryGrid.Controls.Add(_txtSemiDivisor, 2, 0);
        salaryCard.BodyHost.Controls.Add(salaryGrid);
        salaryCard.SetHeaderAction(CreateTabSaveButton());
        _tabPanels["Salary"] = salaryCard;

        // Tab 2: Payroll Schedules & Periods
        var periodsCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Title = "Payroll Schedules & Periods",
            Subtitle = "Semi-monthly cutoffs (15th & End of Month) shared with Payroll Processing and Payslip Management."
        };
        var btnAddPeriod = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "+ Next Period",
            Size = new Size(124, 32),
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold),
            Margin = new Padding(0, 0, 8, 0)
        };
        btnAddPeriod.Click += async (_, _) => await AddNextSemiMonthlyPeriodAsync();
        periodsCard.SetHeaderAction(CreateActionRow(btnAddPeriod, CreateTabSaveButton()));

        _periodsGrid = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 36);
        _periodsGrid.Columns =
        [
            new AntdUI.Column("PeriodId", "CODE", AntdUI.ColumnAlign.Left) { Width = "14%", Ellipsis = true },
            new AntdUI.Column("Label", "PAYROLL PERIOD", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("CutoffType", "CUTOFF", AntdUI.ColumnAlign.Center) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("PayDate", "PAY DATE", AntdUI.ColumnAlign.Center) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "14%" }
        ];
        periodsCard.BodyHost.Controls.Add(_periodsGrid);
        _tabPanels["Schedules"] = periodsCard;

        // Tab 3: Overtime, Late, and Undertime Rates
        var timeRatesCard = new SectionCard
        {
            Dock = DockStyle.Top,
            Height = 276,
            Title = "Overtime, Late & Undertime Rates",
            Subtitle = "Multipliers, grace period, and standard shift hours."
        };
        var timeGrid = Create3ColGrid(2);
        _txtOtMultiplier = CreateNumField("OT Multiplier (e.g. 1.25)");
        _txtLateMultiplier = CreateNumField("Late Multiplier (e.g. 1.0)");
        _txtUndertimeMultiplier = CreateNumField("Undertime Mult. (e.g. 1.0)");
        _txtGraceMinutes = CreateNumField("Grace Period (mins)");
        _txtShiftStart = CreateNumField("Shift Start (HH:mm)");
        _txtShiftEnd = CreateNumField("Shift End (HH:mm)");
        timeGrid.Controls.Add(_txtOtMultiplier, 0, 0);
        timeGrid.Controls.Add(_txtLateMultiplier, 1, 0);
        timeGrid.Controls.Add(_txtUndertimeMultiplier, 2, 0);
        timeGrid.Controls.Add(_txtGraceMinutes, 0, 1);
        timeGrid.Controls.Add(_txtShiftStart, 1, 1);
        timeGrid.Controls.Add(_txtShiftEnd, 2, 1);
        timeRatesCard.BodyHost.Controls.Add(timeGrid);
        timeRatesCard.SetHeaderAction(CreateTabSaveButton());
        _tabPanels["TimeRates"] = timeRatesCard;

        // Tab 4: Allowance Configuration
        var allowancesCard = new SectionCard
        {
            Dock = DockStyle.Fill,
            Title = "Allowance Configuration",
            Subtitle = "Standard company allowance types, default monthly amounts, and taxability."
        };
        var btnAddAllowance = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "+ Add Allowance",
            Size = new Size(134, 32),
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold),
            Margin = new Padding(0, 0, 8, 0)
        };
        btnAddAllowance.Click += (_, _) => PromptAddAllowance();
        allowancesCard.SetHeaderAction(CreateActionRow(btnAddAllowance, CreateTabSaveButton()));

        _allowancesGrid = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 36);
        _allowancesGrid.Columns =
        [
            new AntdUI.Column("Name", "ALLOWANCE", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Amount", "MONTHLY", AntdUI.ColumnAlign.Left) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Taxable", "TAXABLE", AntdUI.ColumnAlign.Center) { Width = "14%" },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "14%" },
            new AntdUI.Column("Action", "TOGGLE", AntdUI.ColumnAlign.Center) { Width = "14%" }
        ];
        _allowancesGrid.CellClick += async (_, e) =>
        {
            if (e.Record is AllowanceRow row && e.Column?.Key == "Action")
            {
                bool nextActive = !row.Source.IsActive;
                var auditRes = await AppServices.Operations.RecordPayrollConfigChangedAsync(
                    AppSession.SessionToken,
                    AppSession.ActiveCompanyId,
                    nextActive ? "REACTIVATE" : "DEACTIVATE",
                    "allowance_rules",
                    new { allowance_id = row.Source.AllowanceId, name = row.Source.Name, is_active = row.Source.IsActive },
                    new { allowance_id = row.Source.AllowanceId, name = row.Source.Name, is_active = nextActive });

                if (AppServices.HandleAuthorizationFailure(auditRes, FindForm()))
                {
                    return;
                }

                PayrollConfigStore.Shared.ToggleAllowanceActive(row.Source.AllowanceId);
                BindGrids();
            }
        };
        allowancesCard.BodyHost.Controls.Add(_allowancesGrid);
        _tabPanels["Allowances"] = allowancesCard;

        // Tab 5: Deduction & Contribution Rates
        var contribCard = new SectionCard
        {
            Dock = DockStyle.Top,
            Height = 200,
            Title = "Deduction & Contribution Rates",
            Subtitle = "Default employee statutory shares (SSS, PhilHealth, Pag-IBIG)."
        };
        var contribGrid = Create3ColGrid();
        _txtSssRate = CreateNumField("SSS Rate (% of Basic)");
        _txtPhilHealthRate = CreateNumField("PhilHealth Rate (% of Basic)");
        _txtPagIbigFixed = CreateNumField("Pag-IBIG Monthly (PHP)");
        contribGrid.Controls.Add(_txtSssRate, 0, 0);
        contribGrid.Controls.Add(_txtPhilHealthRate, 1, 0);
        contribGrid.Controls.Add(_txtPagIbigFixed, 2, 0);
        contribCard.BodyHost.Controls.Add(contribGrid);
        contribCard.SetHeaderAction(CreateTabSaveButton());
        _tabPanels["Contributions"] = contribCard;

        // Tab 6: Tax Computation Settings
        var taxCard = new SectionCard
        {
            Dock = DockStyle.Top,
            Height = 230,
            Title = "Tax Computation Settings",
            Subtitle = "BIR withholding tax threshold and marginal rate."
        };
        var taxBody = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        _chkEnableTax = new CheckBox
        {
            Text = "Enable Withholding Tax Computation",
            Dock = DockStyle.Top,
            Height = 32,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark
        };
        var taxGrid = Create2ColGrid();
        _txtTaxThreshold = CreateNumField("Tax-Exempt Threshold (PHP/mo)");
        _txtTaxRate = CreateNumField("Withholding Tax Rate (%)");
        taxGrid.Controls.Add(_txtTaxThreshold, 0, 0);
        taxGrid.Controls.Add(_txtTaxRate, 1, 0);
        taxBody.Controls.Add(taxGrid);
        taxBody.Controls.Add(_chkEnableTax);
        taxCard.BodyHost.Controls.Add(taxBody);
        taxCard.SetHeaderAction(CreateTabSaveButton());
        _tabPanels["Tax"] = taxCard;

        foreach (var panel in _tabPanels.Values)
        {
            panel.Visible = false;
            _tabContentHost.Controls.Add(panel);
        }

        Controls.Add(_tabContentHost);
        Controls.Add(tabBar);
        Controls.Add(actionBar);

        LoadFromStore();
        SelectTab("Salary");
    }

    private void SelectTab(string tabKey)
    {
        _activeTab = tabKey;
        foreach (var (key, btn) in _tabButtons)
        {
            btn.Variant = key == _activeTab ? AppButtonVariant.PrimaryStandard : AppButtonVariant.SecondaryOutline;
            btn.Invalidate();
        }

        foreach (var (key, panel) in _tabPanels)
        {
            panel.Visible = key == _activeTab;
        }
    }

    private AppButton CreateTabSaveButton()
    {
        var btn = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Save",
            Size = new Size(92, 32),
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold)
        };
        btn.Click += async (_, _) => await SaveConfigurationAsync();
        return btn;
    }

    private static FlowLayoutPanel CreateActionRow(params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        foreach (var c in controls)
        {
            row.Controls.Add(c);
        }
        return row;
    }

    private static TableLayoutPanel Create3ColGrid(int rows = 1)
    {
        var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = rows, BackColor = AppTheme.Colors.SurfaceWhite };
        for (int i = 0; i < 3; i++) g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        for (int r = 0; r < rows; r++) g.RowStyles.Add(new RowStyle(SizeType.Absolute, 74f));
        return g;
    }

    private static TableLayoutPanel Create2ColGrid()
    {
        var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = AppTheme.Colors.SurfaceWhite };
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        g.RowStyles.Add(new RowStyle(SizeType.Absolute, 74f));
        return g;
    }

    private static AppTextBox CreateNumField(string label) => new()
    {
        LabelText = label,
        Dock = DockStyle.Fill,
        Height = 68,
        BoxHeight = 36,
        Margin = new Padding(0, 2, 12, 4)
    };

    private void LoadFromStore()
    {
        var c = PayrollConfigStore.Shared.Current;
        _txtWorkingDays.Text = c.WorkingDaysPerMonth.ToString();
        _txtHoursPerDay.Text = c.HoursPerDay.ToString();
        _txtSemiDivisor.Text = c.SemiMonthlyDivisor.ToString();

        _txtOtMultiplier.Text = c.OvertimeRateMultiplier.ToString("0.##", CultureInfo.InvariantCulture);
        _txtLateMultiplier.Text = c.LateDeductionMultiplier.ToString("0.##", CultureInfo.InvariantCulture);
        _txtUndertimeMultiplier.Text = c.UndertimeDeductionMultiplier.ToString("0.##", CultureInfo.InvariantCulture);
        _txtGraceMinutes.Text = c.GracePeriodMinutes.ToString();
        _txtShiftStart.Text = c.ShiftStart;
        _txtShiftEnd.Text = c.ShiftEnd;

        _txtSssRate.Text = (c.SssEmployeeRate * 100m).ToString("0.##", CultureInfo.InvariantCulture);
        _txtPhilHealthRate.Text = (c.PhilHealthEmployeeRate * 100m).ToString("0.##", CultureInfo.InvariantCulture);
        _txtPagIbigFixed.Text = c.PagIbigMonthlyFixed.ToString("0.##", CultureInfo.InvariantCulture);

        _chkEnableTax.Checked = c.EnableWithholdingTax;
        _txtTaxThreshold.Text = c.TaxExemptMonthlyThreshold.ToString("0.##", CultureInfo.InvariantCulture);
        _txtTaxRate.Text = (c.WithholdingTaxRate * 100m).ToString("0.##", CultureInfo.InvariantCulture);

        BindGrids();
    }

    private void BindGrids()
    {
        var periods = PayrollConfigStore.Shared.GetPeriods();
        var allowances = PayrollConfigStore.Shared.GetAllowances();

        _periodsGrid.DataSource = periods.Select(p => new PeriodRow
        {
            Source = p,
            PeriodId = p.PeriodId,
            Label = p.Label,
            CutoffType = p.CutoffType,
            PayDate = p.PayDate.ToString("MMM d, yyyy"),
            Status = MctTableHelper.CreateStatusTag(p.Status == "Open" ? "Active" : p.Status)
        }).ToList();

        _allowancesGrid.DataSource = allowances.Select(a => new AllowanceRow
        {
            Source = a,
            Name = a.Name,
            Amount = $"₱{a.DefaultMonthlyAmount:N2}",
            Taxable = a.IsTaxable ? "Yes" : "No",
            Status = MctTableHelper.CreateStatusTag(a.IsActive ? "Active" : "Inactive"),
            Action = new AntdUI.CellLink("toggle", a.IsActive ? "Disable" : "Enable")
        }).ToList();
    }

    private async Task SaveConfigurationAsync()
    {
        try
        {
            int workingDays = int.Parse(_txtWorkingDays.Text, CultureInfo.InvariantCulture);
            int hoursPerDay = int.Parse(_txtHoursPerDay.Text, CultureInfo.InvariantCulture);
            int semiDivisor = int.Parse(_txtSemiDivisor.Text, CultureInfo.InvariantCulture);

            decimal otMult = decimal.Parse(_txtOtMultiplier.Text, CultureInfo.InvariantCulture);
            decimal lateMult = decimal.Parse(_txtLateMultiplier.Text, CultureInfo.InvariantCulture);
            decimal utMult = decimal.Parse(_txtUndertimeMultiplier.Text, CultureInfo.InvariantCulture);
            int grace = int.Parse(_txtGraceMinutes.Text, CultureInfo.InvariantCulture);

            decimal sssRate = decimal.Parse(_txtSssRate.Text, CultureInfo.InvariantCulture) / 100m;
            decimal phRate = decimal.Parse(_txtPhilHealthRate.Text, CultureInfo.InvariantCulture) / 100m;
            decimal piFixed = decimal.Parse(_txtPagIbigFixed.Text, CultureInfo.InvariantCulture);

            decimal taxThresh = decimal.Parse(_txtTaxThreshold.Text, CultureInfo.InvariantCulture);
            decimal taxRate = decimal.Parse(_txtTaxRate.Text, CultureInfo.InvariantCulture) / 100m;

            var updated = PayrollConfigStore.Shared.Current with
            {
                WorkingDaysPerMonth = workingDays,
                HoursPerDay = hoursPerDay,
                SemiMonthlyDivisor = semiDivisor,
                OvertimeRateMultiplier = otMult,
                LateDeductionMultiplier = lateMult,
                UndertimeDeductionMultiplier = utMult,
                GracePeriodMinutes = grace,
                ShiftStart = _txtShiftStart.Text.Trim(),
                ShiftEnd = _txtShiftEnd.Text.Trim(),
                SssEmployeeRate = sssRate,
                PhilHealthEmployeeRate = phRate,
                PagIbigMonthlyFixed = piFixed,
                EnableWithholdingTax = _chkEnableTax.Checked,
                TaxExemptMonthlyThreshold = taxThresh,
                WithholdingTaxRate = taxRate
            };

            if (!ConfirmModal.Show(
                FindForm(),
                "Save Payroll Configuration",
                "Are you sure you want to save and apply these payroll configuration changes?",
                confirmText: "Save Changes"))
            {
                return;
            }

            var previous = PayrollConfigStore.Shared.Current;
            var auditRes = await AppServices.Operations.RecordPayrollConfigChangedAsync(
                AppSession.SessionToken,
                AppSession.ActiveCompanyId,
                "UPDATE",
                "payroll_config",
                previous,
                updated);

            if (AppServices.HandleAuthorizationFailure(auditRes, FindForm()))
            {
                return;
            }

            PayrollConfigStore.Shared.UpdateConfiguration(updated);
            MessageBox.Show(FindForm(), "Payroll configuration saved and applied.", "Configuration Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(FindForm(), $"Please check numeric inputs.\n\n{ex.Message}", "Invalid Configuration", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task AddNextSemiMonthlyPeriodAsync()
    {
        var latest = PayrollConfigStore.Shared.GetPeriods().FirstOrDefault();
        DateTime nextStart = latest is not null ? latest.EndDate.AddDays(1) : new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        DateTime nextEnd;
        string cutoffType;

        if (nextStart.Day <= 15)
        {
            nextStart = new DateTime(nextStart.Year, nextStart.Month, 1);
            nextEnd = new DateTime(nextStart.Year, nextStart.Month, 15);
            cutoffType = "15th";
        }
        else
        {
            nextStart = new DateTime(nextStart.Year, nextStart.Month, 16);
            nextEnd = new DateTime(nextStart.Year, nextStart.Month, DateTime.DaysInMonth(nextStart.Year, nextStart.Month));
            cutoffType = "End of Month";
        }

        try
        {
            var created = PayrollConfigStore.Shared.CreatePeriod(nextStart, nextEnd, nextEnd, cutoffType);
            var auditRes = await AppServices.Operations.RecordPayrollConfigChangedAsync(
                AppSession.SessionToken,
                AppSession.ActiveCompanyId,
                "CREATE",
                "payroll_periods",
                null,
                created);

            AppServices.HandleAuthorizationFailure(auditRes, FindForm());
            BindGrids();
        }
        catch (Exception ex)
        {
            MessageBox.Show(FindForm(), ex.Message, "Add Period", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void PromptAddAllowance()
    {
        using var dlg = new Form
        {
            Text = "Add Allowance Rule",
            Size = new Size(420, 290),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = AppTheme.Colors.SurfaceModal
        };
        var txtName = new AppTextBox { LabelText = "Allowance Name", PlaceholderText = "e.g. Hazard Pay", Dock = DockStyle.Top, Height = 68, BoxHeight = 38 };
        var txtAmt = new AppTextBox { LabelText = "Default Monthly Amount (PHP)", PlaceholderText = "1000", Dock = DockStyle.Top, Height = 68, BoxHeight = 38 };
        var chkTax = new CheckBox { Text = "Taxable Allowance", Dock = DockStyle.Top, Height = 28 };
        var btnOk = new AppButton { Variant = AppButtonVariant.PrimaryStandard, Text = "Add Allowance", Dock = DockStyle.Bottom, Height = 38 };
        btnOk.Click += async (_, _) =>
        {
            if (decimal.TryParse(txtAmt.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amt))
            {
                try
                {
                    var created = PayrollConfigStore.Shared.AddAllowanceRule(txtName.Text, amt, chkTax.Checked);
                    var auditRes = await AppServices.Operations.RecordPayrollConfigChangedAsync(
                        AppSession.SessionToken,
                        AppSession.ActiveCompanyId,
                        "CREATE",
                        "allowance_rules",
                        null,
                        created);

                    AppServices.HandleAuthorizationFailure(auditRes, dlg);
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(dlg, ex.Message, "Add Allowance", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        };
        dlg.Padding = new Padding(18);
        dlg.Controls.Add(btnOk);
        dlg.Controls.Add(chkTax);
        dlg.Controls.Add(txtAmt);
        dlg.Controls.Add(txtName);
        if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
        {
            BindGrids();
        }
    }
}
