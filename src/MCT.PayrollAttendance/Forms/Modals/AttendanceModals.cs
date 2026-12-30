using System.Globalization;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Payroll;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Interactive editor for cleaning a single staged row in a DRAFT attendance import batch.
/// </summary>
public sealed class StagedRowEditorModal : SaveModal
{
    public AttendanceDraftBatchDto? UpdatedBatch { get; private set; }
    public ServiceErrorCode? LastErrorCode { get; private set; }

    public StagedRowEditorModal(
        long attendanceFileId,
        StagedAttendanceRowDto row,
        IReadOnlyList<StagedEmployeeOption> availableEmployees)
    {
        Size = new Size(640, 720);
        MinimumSize = new Size(600, 680);
        ApplyModalSize(ModalSize.Large);

        var empItems = new List<string> { "(Unassigned)" };
        empItems.AddRange(availableEmployees.Select(e => $"{e.EmployeeName} ({e.EmployeeCode})"));
        string selectedEmpLabel = "(Unassigned)";
        if (row.MatchedEmployeeId.HasValue)
        {
            var found = availableEmployees.FirstOrDefault(e => e.EmployeeId == row.MatchedEmployeeId.Value);
            if (found is not null)
            {
                selectedEmpLabel = $"{found.EmployeeName} ({found.EmployeeCode})";
            }
        }

        FilterDropdown ddEmployee = UiKit.Dropdown(empItems, selectedEmpLabel);
        AntdUI.DatePicker dtDate = UiKit.DatePicker(row.AttendanceDate ?? DateOnly.FromDateTime(DateTime.Today));

        AppTextBox firstIn = TimeField("1st Timezone In", row.AmIn);
        AppTextBox firstOut = TimeField("1st Timezone Out", row.AmOut);
        AppTextBox secondIn = TimeField("2nd Timezone In", row.PmIn);
        AppTextBox secondOut = TimeField("2nd Timezone Out", row.PmOut);
        AppTextBox otIn = TimeField("OT In", row.OtIn);
        AppTextBox otOut = TimeField("OT Out", row.OtOut);
        AppTextBox remarks = UiKit.Field("Remarks", row.Remarks ?? string.Empty, "Optional notes");
        remarks.MaxLength = 250;

        firstIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "1st Timezone In", out _);
        firstOut.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "1st Timezone Out", out _);
        secondIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "2nd Timezone In", out _);
        secondOut.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "2nd Timezone Out", out _);
        otIn.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "OT In", out _);
        otOut.CustomValidator = raw => FieldValidationRules.ValidateOptionalTime(raw, "OT Out", out _);

        string[] conflictChoices = row.ConflictsWithProjected
            ? ["RECONCILE_PROJECTED (Auto)"]
            : ["(None)", AttendanceImportService.ConflictOverwrite, AttendanceImportService.ConflictKeep];
        string selectedConflict = row.ConflictsWithProjected
            ? "RECONCILE_PROJECTED (Auto)"
            : (row.ConflictResolution is AttendanceImportService.ConflictOverwrite or AttendanceImportService.ConflictKeep
                ? row.ConflictResolution
                : "(None)");
        FilterDropdown ddConflict = UiKit.Dropdown(conflictChoices, selectedConflict);
        ddConflict.Enabled = !row.ConflictsWithProjected && row.Status == AttendanceImportService.RowStatusWarningConflict;

        var chkExclude = new CheckBox
        {
            Text = "Exclude this row from commit",
            Checked = row.IsExcluded,
            AutoSize = true,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            Margin = new Padding(6, 10, 6, 4)
        };

        string headerText = $"Row #{row.RowNumber}"
            + (string.IsNullOrWhiteSpace(row.SourceSheet) ? string.Empty : $" · Sheet {row.SourceSheet}")
            + $" · Status: {row.Status}";
        Label lblInfo = UiKit.Text(headerText, AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold), AppTheme.Colors.TextDark);
        lblInfo.Height = 28;
        lblInfo.Margin = new Padding(6, 0, 6, 0);

        Label lblError = UiKit.Text(
            string.IsNullOrWhiteSpace(row.ErrorMessage) ? "Leave all six punches blank for Absent." : row.ErrorMessage,
            AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            string.IsNullOrWhiteSpace(row.ErrorMessage) ? AppTheme.Colors.TextSecondary : AppTheme.Colors.ErrorText);
        lblError.Height = 36;
        lblError.Margin = new Padding(6, 0, 6, 4);

        Build(
            $"Clean Staged Row #{row.RowNumber}",
            "Save Row",
            UiKit.FormGrid(
                (lblInfo, null),
                (lblError, null),
                (UiKit.Labeled("Matched Employee", ddEmployee), UiKit.Labeled("Attendance Date", dtDate)),
                (firstIn, firstOut),
                (secondIn, secondOut),
                (otIn, otOut),
                (UiKit.Labeled("Conflict Resolution", ddConflict), remarks),
                (chkExclude, null)),
            async () =>
            {
                if (!chkExclude.Checked)
                {
                    bool valid = firstIn.Validate() & firstOut.Validate() & secondIn.Validate() & secondOut.Validate()
                        & otIn.Validate() & otOut.Validate();
                    if (!valid)
                    {
                        return false;
                    }
                }

                FieldValidationRules.ValidateOptionalTime(firstIn.Text, "1st Timezone In", out var aTs);
                FieldValidationRules.ValidateOptionalTime(firstOut.Text, "1st Timezone Out", out var bTs);
                FieldValidationRules.ValidateOptionalTime(secondIn.Text, "2nd Timezone In", out var cTs);
                FieldValidationRules.ValidateOptionalTime(secondOut.Text, "2nd Timezone Out", out var dTs);
                FieldValidationRules.ValidateOptionalTime(otIn.Text, "OT In", out var eTs);
                FieldValidationRules.ValidateOptionalTime(otOut.Text, "OT Out", out var fTs);

                StagedEmployeeOption? chosen = availableEmployees.FirstOrDefault(
                    e => $"{e.EmployeeName} ({e.EmployeeCode})" == ddEmployee.SelectedItem);

                string? resolution = row.ConflictsWithProjected
                    ? AttendanceImportService.ConflictReconcileProjected
                    : ddConflict.SelectedItem is AttendanceImportService.ConflictOverwrite or AttendanceImportService.ConflictKeep
                        ? ddConflict.SelectedItem
                        : null;

                var req = new UpdateStagedRowRequest(
                    ImportId: row.ImportId,
                    MatchedEmployeeId: chosen?.EmployeeId,
                    EmployeeCode: chosen?.EmployeeCode ?? row.EmployeeCode,
                    AttendanceDate: UiKit.ValueOf(dtDate),
                    AmIn: aTs.HasValue ? TimeOnly.FromTimeSpan(aTs.Value) : null,
                    AmOut: bTs.HasValue ? TimeOnly.FromTimeSpan(bTs.Value) : null,
                    PmIn: cTs.HasValue ? TimeOnly.FromTimeSpan(cTs.Value) : null,
                    PmOut: dTs.HasValue ? TimeOnly.FromTimeSpan(dTs.Value) : null,
                    OtIn: eTs.HasValue ? TimeOnly.FromTimeSpan(eTs.Value) : null,
                    OtOut: fTs.HasValue ? TimeOnly.FromTimeSpan(fTs.Value) : null,
                    Remarks: remarks.Text,
                    IsExcluded: chkExclude.Checked,
                    ConflictResolution: resolution,
                    ConfirmNameMatch: false);

                var result = await AppServices.ForActiveCompanyAsync(
                    (token, company) => AppServices.Attendance.UpdateStagedRowAsync(token, company, attendanceFileId, req));

                if (!result.IsSuccess)
                {
                    LastErrorCode = result.ErrorCode;
                }

                if (AppServices.HandleAuthorizationFailure(result, this) || result.Data is null)
                {
                    return LastErrorCode is ServiceErrorCode.Conflict or ServiceErrorCode.NotFound;
                }

                LastErrorCode = null;
                UpdatedBatch = result.Data;
                return true;
            });
    }

    private static AppTextBox TimeField(string label, TimeOnly? value) =>
        UiKit.Field(label, value?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty, "HH:mm");
}

/// <summary>
/// Declares, updates, or removes Projected Attendance for today or future working days in the active cutoff.
/// </summary>
public sealed class ProjectedAttendanceModal : BaseModalForm
{
    private readonly PayrollPeriod _period;
    private readonly IReadOnlyList<StagedEmployeeOption> _employees;
    private readonly CheckedListBox _empList;
    private readonly AntdUI.DatePicker _dtFrom;
    private readonly AntdUI.DatePicker _dtTo;
    private readonly FilterDropdown _ddStatus;
    private readonly AppTextBox _txtRemarks;

    public ProjectedUpdateSummary? ResultSummary { get; private set; }

    public ProjectedAttendanceModal(
        PayrollPeriod period,
        IReadOnlyList<StagedEmployeeOption> employees,
        long? preselectedEmployeeId = null,
        DateOnly? preselectedDate = null)
    {
        _period = period;
        _employees = employees;

        Text = "Projected Attendance";
        Size = new Size(620, 640);
        MinimumSize = new Size(580, 600);
        ApplyModalSize(ModalSize.Large);

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        DateOnly defaultDate = preselectedDate.HasValue && preselectedDate.Value >= today
            ? preselectedDate.Value
            : (today < period.Start ? period.Start : (today > period.End ? period.End : today));

        _dtFrom = UiKit.DatePicker(defaultDate);
        _dtTo = UiKit.DatePicker(defaultDate);
        _ddStatus = UiKit.Dropdown(["PRESENT", "HALF_DAY", "ABSENT"], "PRESENT");
        _txtRemarks = UiKit.Field("Remarks", "Projected Attendance", "Optional note");
        _txtRemarks.MaxLength = 250;

        _empList = new CheckedListBox
        {
            CheckOnClick = true,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular)
        };
        var empListCard = UiKit.RoundedListCard(_empList, DockStyle.Fill);
        foreach (StagedEmployeeOption emp in employees)
        {
            int idx = _empList.Items.Add($"{emp.EmployeeName} ({emp.EmployeeCode})");
            if (preselectedEmployeeId.HasValue ? emp.EmployeeId == preselectedEmployeeId.Value : true)
            {
                _empList.SetItemChecked(idx, true);
            }
        }

        var btnSelectAll = UiKit.Button("Select All", AppButtonVariant.SecondaryOutline, () =>
        {
            for (int i = 0; i < _empList.Items.Count; i++) _empList.SetItemChecked(i, true);
        }, 30);
        var btnClearAll = UiKit.Button("Clear All", AppButtonVariant.SecondaryOutline, () =>
        {
            for (int i = 0; i < _empList.Items.Count; i++) _empList.SetItemChecked(i, false);
        }, 30);

        var empHeader = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.Transparent };
        empHeader.Controls.Add(UiKit.Text($"Employees ({employees.Count} active)", AppTheme.Typography.Label(), AppTheme.Colors.TextPrimary));
        var empBtns = UiKit.Row(btnSelectAll, btnClearAll);
        empBtns.Dock = DockStyle.Right;
        empHeader.Controls.Add(empBtns);

        var empBox = new Panel { Dock = DockStyle.Top, Height = 210, Padding = new Padding(6, 4, 6, 4), BackColor = Color.Transparent };
        empBox.Controls.Add(empListCard);
        empBox.Controls.Add(empHeader);

        Label hint = UiKit.Text(
            $"Cutoff: {period.Label}. Non-working days and existing actual attendance rows are automatically skipped.",
            AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            AppTheme.Colors.TextSecondary);
        hint.Height = 32;
        hint.Margin = new Padding(6, 4, 6, 4);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(22, 14, 22, 10)
        };
        var formGrid = UiKit.FormGrid(
            (UiKit.Labeled("From Date", _dtFrom), UiKit.Labeled("To Date", _dtTo)),
            (UiKit.Labeled("Projected Status", _ddStatus), _txtRemarks),
            (hint, null));
        formGrid.Dock = DockStyle.Top;
        body.Controls.Add(formGrid);
        body.Controls.Add(empBox);

        AppButton cancel = UiKit.Button("Cancel", AppButtonVariant.SecondaryOutline, () =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }, 42);
        AppButton btnRemove = UiKit.Button("Remove Projected", AppButtonVariant.Danger, RemoveProjectedAsync, 42);
        AppButton btnSave = UiKit.Button("Declare Projected", AppButtonVariant.PrimaryStandard, SaveProjectedAsync, 42);

        Controls.Add(body);
        Controls.Add(BuildUnifiedFooter(cancel, btnRemove, btnSave));
        Controls.Add(BuildUnifiedHeader("Declare or Remove Projected Attendance"));
        AcceptButton = btnSave;
    }

    private (List<long> EmpIds, List<DateOnly> Dates)? GatherSelection()
    {
        var empIds = new List<long>();
        foreach (int idx in _empList.CheckedIndices)
        {
            empIds.Add(_employees[idx].EmployeeId);
        }
        if (empIds.Count == 0)
        {
            UiKit.Warn(this, "Select at least one employee.");
            return null;
        }

        DateOnly from = UiKit.ValueOf(_dtFrom);
        DateOnly to = UiKit.ValueOf(_dtTo);
        if (to < from)
        {
            UiKit.Warn(this, "To Date must be on or after From Date.");
            return null;
        }

        var dates = new List<DateOnly>();
        for (DateOnly d = from; d <= to; d = d.AddDays(1))
        {
            dates.Add(d);
        }
        return (empIds, dates);
    }

    private async Task SaveProjectedAsync()
    {
        var sel = GatherSelection();
        if (sel is null) return;

        SetProjectedAttendanceRequest BuildReq(bool confirm) => new(
            _period.Start,
            sel.Value.EmpIds,
            sel.Value.Dates,
            _ddStatus.SelectedItem ?? "PRESENT",
            _txtRemarks.Text.Trim(),
            ConfirmReopenApproved: confirm);

        var res = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.Attendance.SetProjectedAttendanceAsync(token, company, BuildReq(false)));

        if (!res.IsSuccess && res.ErrorCode == ServiceErrorCode.ApprovedCutoffConfirmationRequired)
        {
            if (!ConfirmModal.Show(this, "Reopen Approved Payroll?", res.Message, "Reopen and Declare", isDestructive: true))
            {
                return;
            }
            res = await AppServices.ForActiveCompanyAsync(
                (token, company) => AppServices.Attendance.SetProjectedAttendanceAsync(token, company, BuildReq(true)));
        }

        if (AppServices.HandleAuthorizationFailure(res, this) || res.Data is null)
        {
            return;
        }

        ResultSummary = res.Data;
        DialogResult = DialogResult.OK;
        Close();
    }

    private async Task RemoveProjectedAsync()
    {
        var sel = GatherSelection();
        if (sel is null) return;

        RemoveProjectedAttendanceRequest BuildReq(bool confirm) => new(
            _period.Start,
            sel.Value.EmpIds,
            sel.Value.Dates,
            ConfirmReopenApproved: confirm);

        var res = await AppServices.ForActiveCompanyAsync(
            (token, company) => AppServices.Attendance.RemoveProjectedAttendanceAsync(token, company, BuildReq(false)));

        if (!res.IsSuccess && res.ErrorCode == ServiceErrorCode.ApprovedCutoffConfirmationRequired)
        {
            if (!ConfirmModal.Show(this, "Reopen Approved Payroll?", res.Message, "Reopen and Remove", isDestructive: true))
            {
                return;
            }
            res = await AppServices.ForActiveCompanyAsync(
                (token, company) => AppServices.Attendance.RemoveProjectedAttendanceAsync(token, company, BuildReq(true)));
        }

        if (AppServices.HandleAuthorizationFailure(res, this) || res.Data is null)
        {
            return;
        }

        ResultSummary = res.Data;
        DialogResult = DialogResult.OK;
        Close();
    }
}

/// <summary>
/// Creates a post-distribution attendance adjustment in payroll_adjustments with live pay_delta preview.
/// </summary>
public sealed class PostDistributionAdjustmentModal : SaveModal
{
    public AttendanceAdjustmentDto? CreatedAdjustment { get; private set; }

    public PostDistributionAdjustmentModal(
        IReadOnlyList<PayrollPeriod> periods,
        IReadOnlyList<StagedEmployeeOption> employees,
        DateOnly? defaultPeriodStart = null,
        long? defaultEmployeeId = null,
        DateOnly? defaultDate = null)
    {
        Size = new Size(640, 720);
        MinimumSize = new Size(600, 680);
        ApplyModalSize(ModalSize.Large);

        PayrollPeriod initialPeriod = periods.FirstOrDefault(p => defaultPeriodStart.HasValue && p.Start == defaultPeriodStart.Value)
            ?? periods.First();
        FilterDropdown ddPeriod = UiKit.Dropdown(periods.Select(p => p.Label), initialPeriod.Label);

        StagedEmployeeOption? initialEmp = employees.FirstOrDefault(e => defaultEmployeeId.HasValue && e.EmployeeId == defaultEmployeeId.Value)
            ?? employees.FirstOrDefault();
        FilterDropdown ddEmp = UiKit.Dropdown(
            employees.Select(e => $"{e.EmployeeName} ({e.EmployeeCode})"),
            initialEmp is null ? null : $"{initialEmp.EmployeeName} ({initialEmp.EmployeeCode})");

        AntdUI.DatePicker dtDate = UiKit.DatePicker(defaultDate ?? initialPeriod.Start);

        AppTextBox txtDays = UiKit.Field("Corrected Days Worked (0 - 1)", "1.00", "e.g. 1.00 or 0.50");
        AppTextBox txtOt = UiKit.Field("Corrected Overtime (hrs)", "0.00", "e.g. 2.00");
        AppTextBox txtUt = UiKit.Field("Corrected Undertime (hrs)", "0.00", "e.g. 0.00");
        AppTextBox txtLate = UiKit.Field("Corrected Late (min)", "0", "e.g. 0");
        AppTextBox txtNight = UiKit.Field("Corrected Night Diff (min)", "0", "e.g. 0");
        AppTextBox txtReason = UiKit.Field("Reason (Required)", string.Empty, "Explain discrepancy in distributed payroll");
        txtReason.MaxLength = 250;

        Label lblPreview = UiKit.Text(
            "Click 'Preview Pay Delta' to compute the exact adjustment amount from the distributed payroll's daily rate.",
            AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            AppTheme.Colors.PrimaryDeep);
        lblPreview.Height = 46;
        lblPreview.Margin = new Padding(6, 4, 6, 4);

        CreatePostDistributionAdjustmentRequest? TryBuildRequest(out string? validationError)
        {
            validationError = null;
            PayrollPeriod? selectedPeriod = periods.FirstOrDefault(p => p.Label == ddPeriod.SelectedItem);
            StagedEmployeeOption? selectedEmp = employees.FirstOrDefault(e => $"{e.EmployeeName} ({e.EmployeeCode})" == ddEmp.SelectedItem);
            if (selectedPeriod is null || selectedEmp is null)
            {
                validationError = "Select a distributed payroll cutoff and an employee.";
                return null;
            }
            if (!UiKit.TryParseNumber(txtDays.Text, out decimal days) || days is < 0m or > 1m)
            {
                validationError = "Corrected Days Worked must be a number between 0 and 1.";
                return null;
            }
            if (!UiKit.TryParseNumber(txtOt.Text, out decimal ot) || ot < 0m)
            {
                validationError = "Corrected Overtime Hours must be 0 or greater.";
                return null;
            }
            if (!UiKit.TryParseNumber(txtUt.Text, out decimal ut) || ut < 0m)
            {
                validationError = "Corrected Undertime Hours must be 0 or greater.";
                return null;
            }
            if (!int.TryParse(txtLate.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int late) || late < 0)
            {
                validationError = "Corrected Late Minutes must be a whole number >= 0.";
                return null;
            }
            if (!int.TryParse(txtNight.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int night) || night < 0)
            {
                validationError = "Corrected Night Minutes must be a whole number >= 0.";
                return null;
            }

            return new CreatePostDistributionAdjustmentRequest(
                selectedPeriod.Start,
                selectedEmp.EmployeeId,
                UiKit.ValueOf(dtDate),
                days,
                ot,
                ut,
                late,
                night,
                txtReason.Text.Trim());
        }

        AppButton btnPreview = UiKit.Button("Preview Pay Delta", AppButtonVariant.SecondaryOutline, async () =>
        {
            var req = TryBuildRequest(out string? err);
            if (req is null)
            {
                lblPreview.ForeColor = AppTheme.Colors.ErrorText;
                lblPreview.Text = err!;
                return;
            }

            var preview = await AppServices.ForActiveCompanyAsync(
                (token, company) => AppServices.Attendance.PreviewPostDistributionAdjustmentAsync(token, company, req));
            if (!preview.IsSuccess || preview.Data is null)
            {
                lblPreview.ForeColor = AppTheme.Colors.ErrorText;
                lblPreview.Text = preview.Message;
                return;
            }

            var p = preview.Data;
            string sign = p.ComputedPayDelta > 0 ? "+" : string.Empty;
            lblPreview.ForeColor = p.ComputedPayDelta == 0 ? AppTheme.Colors.ErrorText : AppTheme.Colors.StatusActiveFg;
            lblPreview.Text = $"Original: {p.OriginalDaysWorked:0.##}d, {p.OriginalOvertimeHours:0.##}h OT, {p.OriginalLateMinutes}m late · Rate: {UiKit.Peso(p.DailyRateUsed)}/day\nComputed Pay Delta: {sign}{UiKit.Peso(p.ComputedPayDelta)}";
        }, 36);

        var previewHost = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(6, 4, 6, 4), BackColor = Color.Transparent };
        btnPreview.Dock = DockStyle.Left;
        previewHost.Controls.Add(btnPreview);

        Build(
            "New Post-Distribution Adjustment",
            "Create Adjustment",
            UiKit.FormGrid(
                (UiKit.Labeled("Distributed Cutoff", ddPeriod), UiKit.Labeled("Employee", ddEmp)),
                (UiKit.Labeled("Attendance Date", dtDate), txtDays),
                (txtOt, txtUt),
                (txtLate, txtNight),
                (previewHost, null),
                (lblPreview, null),
                (txtReason, null)),
            async () =>
            {
                var req = TryBuildRequest(out string? err);
                if (req is null)
                {
                    UiKit.Warn(this, err!);
                    return false;
                }
                if (string.IsNullOrWhiteSpace(req.Reason))
                {
                    UiKit.Warn(this, "Reason is required.");
                    return false;
                }

                var result = await AppServices.ForActiveCompanyAsync(
                    (token, company) => AppServices.Attendance.CreatePostDistributionAdjustmentAsync(token, company, req));
                if (AppServices.HandleAuthorizationFailure(result, this) || result.Data is null)
                {
                    return false;
                }

                CreatedAdjustment = result.Data;
                return true;
            });
    }
}

/// <summary>Simple modal prompt for a required void reason when cancelling a PENDING attendance adjustment.</summary>
public sealed class VoidAdjustmentReasonModal : SaveModal
{
    public string VoidReason { get; private set; } = string.Empty;

    public VoidAdjustmentReasonModal(AttendanceAdjustmentDto adjustment)
    {
        Size = new Size(520, 320);
        MinimumSize = new Size(480, 300);
        ApplyModalSize(ModalSize.Small);

        Label info = UiKit.Text(
            $"Void pending adjustment for {adjustment.EmployeeName} ({adjustment.EmployeeCode}) on {UiKit.Date(adjustment.AttendanceDate)} ({UiKit.Peso(adjustment.Amount)})?",
            AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            AppTheme.Colors.TextDark);
        info.Height = 40;
        info.Margin = new Padding(6, 0, 6, 6);

        AppTextBox txtReason = UiKit.Field("Void Reason (Required)", string.Empty, "e.g. Entered on wrong date");
        txtReason.MaxLength = 250;
        txtReason.CustomValidator = raw => string.IsNullOrWhiteSpace(raw) ? "A void reason is required." : null;

        Build(
            "Void Pending Adjustment",
            "Void Adjustment",
            UiKit.FormGrid((info, null), (txtReason, null)),
            () =>
            {
                if (!txtReason.Validate())
                {
                    return Task.FromResult(false);
                }
                VoidReason = txtReason.Text.Trim();
                return Task.FromResult(true);
            });
    }
}
