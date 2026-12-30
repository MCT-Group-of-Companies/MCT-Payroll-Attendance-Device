using System.Globalization;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Full daily punch review and cleaning modal for a single employee inside an active DRAFT attendance import batch.
/// </summary>
public sealed class StagedEmployeeAttendanceModal : BaseModalForm
{
    private sealed class DailyStagedRow
    {
        public required StagedAttendanceRowDto Source { get; init; }
        public required string Date { get; init; }
        public required string FirstTimezone { get; init; }
        public required string SecondTimezone { get; init; }
        public required string Ot { get; init; }
        public required string Late { get; init; }
        public required string Overtime { get; init; }
        public required string Undertime { get; init; }
        public required AntdUI.CellTag Status { get; init; }
        public required AntdUI.CellLink Action { get; init; }
    }

    private readonly long? _matchedEmployeeId;
    private readonly string? _employeeCode;
    private readonly string? _rawEmployeeName;
    private readonly string _displayName;

    private AttendanceDraftBatchDto _batch;
    private List<StagedAttendanceRowDto> _employeeRows = [];

    private readonly Label _lblSummary;
    private readonly AntdUI.Table _grid;
    private readonly EmptyState _empty;
    private readonly AppButton _btnRemove;
    private readonly AppButton _btnClose;

    private Form? _hoverTooltip;
    private long? _hoverImportId;

    public AttendanceDraftBatchDto? UpdatedBatch { get; private set; }
    public bool DraftRefreshRequired { get; private set; }
    public bool EmployeeWasRemoved { get; private set; }

    public StagedEmployeeAttendanceModal(
        AttendanceDraftBatchDto batch,
        long? matchedEmployeeId,
        string? employeeCode,
        string? rawEmployeeName,
        string displayName)
    {
        _batch = batch ?? throw new ArgumentNullException(nameof(batch));
        _matchedEmployeeId = matchedEmployeeId;
        _employeeCode = employeeCode;
        _rawEmployeeName = rawEmployeeName;
        _displayName = displayName;

        Text = $"Staged Attendance - {displayName}";
        Size = new Size(1060, 660);
        MinimumSize = new Size(920, 560);
        ApplyModalSize(ModalSize.Large);
        BackColor = AppTheme.Colors.SurfaceWhite;

        var header = BuildUnifiedHeader($"Staged Attendance · {displayName}");

        var summaryCard = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 52,
            CornerRadius = AppTheme.Radii.Card,
            BackColor = AppTheme.Colors.SurfaceMuted,
            BorderColor = AppTheme.Colors.BorderSubtle,
            BorderThickness = 1f,
            Padding = new Padding(16, 10, 16, 10),
            Margin = new Padding(0, 0, 0, 12)
        };
        _lblSummary = new Label
        {
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            TextAlign = ContentAlignment.MiddleLeft,
            UseCompatibleTextRendering = true
        };
        summaryCard.Controls.Add(_lblSummary);

        var gridHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite
        };

        _grid = MctTableHelper.CreateTable(rowHeight: 38, headerHeight: 36);
        _grid.Columns =
        [
            new AntdUI.Column("Date", "DATE", AntdUI.ColumnAlign.Center) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("FirstTimezone", "1ST TIMEZONE", AntdUI.ColumnAlign.Center) { Width = "13%", Ellipsis = true },
            new AntdUI.Column("SecondTimezone", "2ND TIMEZONE", AntdUI.ColumnAlign.Center) { Width = "13%", Ellipsis = true },
            new AntdUI.Column("Ot", "OT", AntdUI.ColumnAlign.Center) { Width = "11%", Ellipsis = true },
            new AntdUI.Column("Late", "LATE", AntdUI.ColumnAlign.Center) { Width = "8%", Ellipsis = true },
            new AntdUI.Column("Overtime", "OVERTIME", AntdUI.ColumnAlign.Center) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Undertime", "UNDERTIME", AntdUI.ColumnAlign.Center) { Width = "9%", Ellipsis = true },
            new AntdUI.Column("Status", "STATUS", AntdUI.ColumnAlign.Center) { Width = "15%" },
            new AntdUI.Column("Action", "ACTION", AntdUI.ColumnAlign.Center) { Width = "11%" }
        ];
        _grid.CellHover += (_, e) => HandleCellHover(e);
        _grid.MouseLeave += (_, _) => DismissTooltip();
        _grid.CellButtonClick += (_, e) =>
        {
            DismissTooltip();
            if (e.Record is not DailyStagedRow row || e.Btn.Id != "edit")
            {
                return;
            }
            OpenRowEditor(row.Source);
        };

        _empty = new EmptyState
        {
            Title = "No staged daily rows",
            Description = "No staged daily records remain for this employee in the draft batch.",
            ActionText = string.Empty,
            Visible = false
        };

        gridHost.Controls.Add(_grid);
        gridHost.Controls.Add(_empty);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(24, 14, 24, 14)
        };
        var summarySpacer = new Panel
        {
            Dock = DockStyle.Top,
            Height = 10,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        body.Controls.Add(gridHost);
        body.Controls.Add(summarySpacer);
        body.Controls.Add(summaryCard);

        _btnRemove = new AppButton
        {
            Variant = AppButtonVariant.Danger,
            CornerRadius = AppTheme.Radii.Button,
            Text = "Remove Employee",
            Size = new Size(164, 40),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            Margin = new Padding(0)
        };
        _btnRemove.Click += async (_, _) => await RemoveEmployeeAsync();

        _btnClose = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            CornerRadius = AppTheme.Radii.Button,
            Text = "Close",
            Size = new Size(110, 40),
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            Margin = new Padding(0)
        };
        _btnClose.Click += (_, _) =>
        {
            DialogResult = UpdatedBatch is not null || DraftRefreshRequired ? DialogResult.OK : DialogResult.Cancel;
            Close();
        };

        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 68,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Padding = new Padding(24, 14, 24, 14)
        };
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(AppTheme.Colors.Divider, 1f);
            e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };
        _btnRemove.Dock = DockStyle.Left;
        _btnClose.Dock = DockStyle.Right;
        footer.Controls.Add(_btnRemove);
        footer.Controls.Add(_btnClose);

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);

        Disposed += (_, _) => DismissTooltip();
        FormClosing += (_, _) => DismissTooltip();

        BindData();
    }

    private void BindData()
    {
        DismissTooltip();

        _employeeRows = FilterRowsForEmployee(_batch.Rows, _matchedEmployeeId, _employeeCode, _rawEmployeeName)
            .OrderBy(r => r.AttendanceDate ?? DateOnly.MaxValue)
            .ThenBy(r => r.RowNumber)
            .ToList();

        StagedAttendanceRowDto? first = _employeeRows.FirstOrDefault();
        string totalPresent = _matchedEmployeeId.HasValue && first is not null
            ? first.TotalPresent.ToString("0.##", CultureInfo.InvariantCulture)
            : "-";
        string totalAbsent = _matchedEmployeeId.HasValue && first is not null
            ? first.TotalAbsent.ToString("0.##", CultureInfo.InvariantCulture)
            : "-";

        int validCount = _employeeRows.Count(r => !r.IsExcluded && r.Status == AttendanceImportService.RowStatusValid);
        int errorCount = _employeeRows.Count(r => !r.IsExcluded && r.Status == AttendanceImportService.RowStatusError);
        int incompleteCount = _employeeRows.Count(r => !r.IsExcluded && r.Status == AttendanceImportService.RowStatusWarningIncomplete);
        int conflictCount = _employeeRows.Count(r => !r.IsExcluded && r.Status == AttendanceImportService.RowStatusWarningConflict);
        int excludedCount = _employeeRows.Count(r => r.IsExcluded || r.Status == AttendanceImportService.RowStatusExcluded);

        string excludedSegment = excludedCount > 0 ? $"  ·  Excluded: {excludedCount}" : string.Empty;
        _lblSummary.Text =
            $"Total Present: {totalPresent}  ·  Total Absent: {totalAbsent}  ·  Valid: {validCount}  ·  Errors: {errorCount}  ·  Incomplete: {incompleteCount}  ·  Conflicts: {conflictCount}{excludedSegment}";

        bool hasRows = _employeeRows.Count > 0;
        _btnRemove.Enabled = hasRows;
        _grid.DataSource = hasRows
            ? _employeeRows.Select(r => new DailyStagedRow
            {
                Source = r,
                Date = r.AttendanceDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-",
                FirstTimezone = FormatStagedTimePair(r.AmIn, r.AmOut),
                SecondTimezone = FormatStagedTimePair(r.PmIn, r.PmOut),
                Ot = FormatStagedTimePair(r.OtIn, r.OtOut),
                Late = FormatLateMinutes(r.LateMinutes),
                Overtime = FormatCompactHours(r.OvertimeHours),
                Undertime = FormatCompactHours(r.UndertimeHours),
                Status = MctTableHelper.CreateStatusTag(FormatStagedRowStatusLabel(r)),
                Action = new AntdUI.CellLink("edit", "Edit")
            }).ToList()
            : null;
        _grid.Visible = hasRows;
        _empty.Visible = !hasRows;
    }

    private void OpenRowEditor(StagedAttendanceRowDto row)
    {
        using var editor = new StagedRowEditorModal(_batch.AttendanceFileId, row, _batch.AvailableEmployees);
        DialogResult result = editor.ShowDialog(this);
        if (editor.LastErrorCode is ServiceErrorCode.Conflict or ServiceErrorCode.NotFound)
        {
            DraftRefreshRequired = true;
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        if (result == DialogResult.OK && editor.UpdatedBatch is not null)
        {
            _batch = editor.UpdatedBatch;
            UpdatedBatch = editor.UpdatedBatch;
            BindData();

            if (_employeeRows.Count == 0)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        }
    }

    private async Task RemoveEmployeeAsync()
    {
        DismissTooltip();
        if (_employeeRows.Count == 0)
        {
            return;
        }

        string codeLabel = !string.IsNullOrWhiteSpace(_employeeCode)
            ? _employeeCode.Trim()
            : (_employeeRows.FirstOrDefault()?.MatchedEmployeeCode ?? _employeeRows.FirstOrDefault()?.EmployeeCode ?? "-");

        bool confirmed = ConfirmModal.Show(
            this,
            "Remove Employee from Draft?",
            $"Remove {_displayName} (Code: {codeLabel}) and permanently delete all {_employeeRows.Count} staged daily row(s) from this draft batch?\n\nYou can re-upload the original file later if this employee was removed by mistake.",
            "Remove Employee",
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        _btnRemove.Enabled = false;
        _btnClose.Enabled = false;
        try
        {
            var res = await AppServices.ForActiveCompanyAsync((token, company) =>
                AppServices.Attendance.RemoveStagedEmployeeAsync(
                    token,
                    company,
                    _batch.AttendanceFileId,
                    _matchedEmployeeId,
                    _employeeCode,
                    _rawEmployeeName));

            if (!res.IsSuccess && res.ErrorCode is ServiceErrorCode.Conflict or ServiceErrorCode.NotFound)
            {
                AppServices.HandleAuthorizationFailure(res, this);
                DraftRefreshRequired = true;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (AppServices.HandleAuthorizationFailure(res, this) || res.Data is null)
            {
                return;
            }

            _batch = res.Data;
            UpdatedBatch = res.Data;
            EmployeeWasRemoved = true;
            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            if (!IsDisposed)
            {
                _btnRemove.Enabled = _employeeRows.Count > 0;
                _btnClose.Enabled = true;
            }
        }
    }

    private void HandleCellHover(AntdUI.TableHoverEventArgs e)
    {
        if (e.Record is not DailyStagedRow row || e.Rect is not { } rect)
        {
            DismissTooltip();
            return;
        }

        string? tip = !string.IsNullOrWhiteSpace(row.Source.ErrorMessage)
            ? row.Source.ErrorMessage
            : (!string.IsNullOrWhiteSpace(row.Source.Remarks) ? row.Source.Remarks : null);

        if (string.IsNullOrWhiteSpace(tip))
        {
            DismissTooltip();
            return;
        }

        if (_hoverImportId == row.Source.ImportId && _hoverTooltip is { IsDisposed: false })
        {
            return;
        }

        DismissTooltip();
        _hoverImportId = row.Source.ImportId;
        _hoverTooltip = AntdUI.Tooltip.open(_grid, tip, rect, AntdUI.TAlign.Top);
    }

    private void DismissTooltip()
    {
        _hoverImportId = null;
        if (_hoverTooltip is { IsDisposed: false })
        {
            _hoverTooltip.Close();
        }
        _hoverTooltip = null;
    }

    internal static IEnumerable<StagedAttendanceRowDto> FilterRowsForEmployee(
        IReadOnlyList<StagedAttendanceRowDto> allRows,
        long? matchedEmployeeId,
        string? employeeCode,
        string? rawEmployeeName)
    {
        if (matchedEmployeeId.HasValue)
        {
            return allRows.Where(r => r.MatchedEmployeeId == matchedEmployeeId.Value);
        }

        string targetCode = (employeeCode ?? string.Empty).Trim();
        string targetName = (rawEmployeeName ?? string.Empty).Trim();
        return allRows.Where(r => r.MatchedEmployeeId == null
            && string.Equals((r.EmployeeCode ?? string.Empty).Trim(), targetCode, StringComparison.OrdinalIgnoreCase)
            && string.Equals((r.RawEmployeeName ?? string.Empty).Trim(), targetName, StringComparison.OrdinalIgnoreCase));
    }

    internal static string FormatStagedRowStatusLabel(StagedAttendanceRowDto r)
    {
        if (r.IsExcluded || r.Status == AttendanceImportService.RowStatusExcluded)
        {
            return "Excluded";
        }
        if (r.Status == AttendanceImportService.RowStatusError)
        {
            return "Error";
        }
        if (r.Status == AttendanceImportService.RowStatusWarningIncomplete)
        {
            return "Incomplete";
        }
        if (r.Status == AttendanceImportService.RowStatusWarningConflict)
        {
            return r.ConflictResolution switch
            {
                AttendanceImportService.ConflictOverwrite => "Overwrite",
                AttendanceImportService.ConflictKeep => "Keep",
                AttendanceImportService.ConflictReconcileProjected => "Reconcile",
                _ => "Conflict"
            };
        }
        return "Valid";
    }

    internal static string FormatStagedTimePair(TimeOnly? a, TimeOnly? b)
    {
        if (a is null && b is null) return "-";
        string s = a?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "??";
        string e = b?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "??";
        return $"{s}-{e}";
    }

    private static string FormatLateMinutes(int? minutes) =>
        minutes is > 0 ? $"{minutes.Value}m" : "-";

    private static string FormatCompactHours(decimal? hours) =>
        hours is > 0m ? $"{hours.Value:0.##}h" : "-";
}
