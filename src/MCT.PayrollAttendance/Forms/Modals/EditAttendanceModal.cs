using System.Globalization;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Modal for adjusting or correcting an employee's daily attendance record (AM/PM clock times, status, location, remarks).
/// </summary>
public class EditAttendanceModal : BaseModalForm
{
    private readonly AttendanceRecord _source;
    private readonly AppTextBox _txtAmIn;
    private readonly AppTextBox _txtAmOut;
    private readonly AppTextBox _txtPmIn;
    private readonly AppTextBox _txtPmOut;
    private readonly FilterDropdown _cmbStatus;
    private readonly AppTextBox _txtLocation;
    private readonly AppTextBox _txtRemarks;
    private readonly Label _lblMetrics;
    private readonly Label _lblError;

    public AttendanceRecord? UpdatedRecord { get; private set; }

    public EditAttendanceModal(AttendanceRecord record)
    {
        _source = record;
        Text = "Adjust Attendance Record";
        Size = new Size(560, 560);
        Padding = new Padding(1);

        var header = BuildUnifiedHeader("Adjust Attendance Record");

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Cancel",
            Size = new Size(110, 40)
        };
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var btnSave = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Save Adjustment",
            Size = new Size(164, 40),
            Margin = new Padding(10, 0, 0, 0)
        };
        btnSave.Click += async (_, _) => await SaveAsync();

        var footer = BuildUnifiedFooter(btnCancel, btnSave);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 14, 24, 12)
        };

        var infoCard = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 62,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(14, 8, 14, 8),
            Margin = new Padding(0, 0, 0, 12)
        };
        var lblEmp = new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            Text = $"{record.EmployeeName} ({record.EmployeeId})",
            Font = AppTheme.Typography.CreateFont(11f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true
        };
        var lblDate = new Label
        {
            Dock = DockStyle.Top,
            Height = 20,
            Text = $"{record.FormattedDate} · {record.Company}",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true
        };
        infoCard.Controls.Add(lblDate);
        infoCard.Controls.Add(lblEmp);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = AppTheme.Colors.SurfaceModal
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _txtAmIn = CreateField("AM In (e.g. 08:00)", FormatTimeForEdit(record.AmIn));
        _txtAmOut = CreateField("AM Out (e.g. 12:00)", FormatTimeForEdit(record.AmOut));
        _txtPmIn = CreateField("PM In (e.g. 13:00)", FormatTimeForEdit(record.PmIn));
        _txtPmOut = CreateField("PM Out (e.g. 17:00)", FormatTimeForEdit(record.PmOut));
        _txtLocation = CreateField("Location", record.Location);

        _cmbStatus = new FilterDropdown { Dock = DockStyle.Top, Height = 40 };
        _cmbStatus.SetItems(["Early", "Late", "Absent", "On Leave"], record.Status);

        var statusWrap = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 76,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = AppTheme.Colors.SurfaceModal,
            Margin = new Padding(6, 4, 6, 4)
        };
        statusWrap.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
        statusWrap.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
        statusWrap.Controls.Add(new Label
        {
            Text = "Status",
            Dock = DockStyle.Fill,
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true
        }, 0, 0);
        statusWrap.Controls.Add(_cmbStatus, 0, 1);

        _txtRemarks = CreateField("Adjustment Reason / Remarks", record.Remarks);

        grid.Controls.Add(_txtAmIn, 0, 0);
        grid.Controls.Add(_txtAmOut, 1, 0);
        grid.Controls.Add(_txtPmIn, 0, 1);
        grid.Controls.Add(_txtPmOut, 1, 1);
        grid.Controls.Add(statusWrap, 0, 2);
        grid.Controls.Add(_txtLocation, 1, 2);
        grid.Controls.Add(_txtRemarks, 0, 3);
        grid.SetColumnSpan(_txtRemarks, 2);

        _lblMetrics = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.PrimaryDeep,
            UseCompatibleTextRendering = true,
            Text = $"Worked: {record.WorkedHours:0.##}h  ·  Late: {record.LateMinutes}m  ·  Undertime: {record.UndertimeMinutes}m  ·  OT: {record.OvertimeMinutes}m"
        };

        _lblError = new Label
        {
            Dock = DockStyle.Top,
            Height = 24,
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            Text = string.Empty
        };

        body.Controls.Add(_lblError);
        body.Controls.Add(_lblMetrics);
        body.Controls.Add(grid);
        body.Controls.Add(infoCard);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = btnSave;
    }

    private static AppTextBox CreateField(string label, string value) => new()
    {
        LabelText = label,
        Text = value,
        BoxFillColor = AppTheme.Colors.SurfaceModal,
        DefaultBorderColor = AppTheme.Colors.BorderModal,
        CornerRadius = AppTheme.Radii.InputLarge,
        Dock = DockStyle.Fill,
        Height = 76,
        Margin = new Padding(6, 4, 6, 4)
    };

    private static string FormatTimeForEdit(TimeSpan? t) =>
        t.HasValue ? DateTime.Today.Add(t.Value).ToString("HH:mm", CultureInfo.InvariantCulture) : string.Empty;

    private static bool TryParseOptionalTime(string text, out TimeSpan? result)
    {
        string trimmed = text.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed == "-")
        {
            result = null;
            return true;
        }

        string[] formats = ["HH:mm", "H:mm", "h:mm tt", "hh:mm tt"];
        if (DateTime.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            result = dt.TimeOfDay;
            return true;
        }

        result = null;
        return false;
    }

    private async Task SaveAsync()
    {
        _lblError.Text = string.Empty;

        if (!TryParseOptionalTime(_txtAmIn.Text, out var amIn) ||
            !TryParseOptionalTime(_txtAmOut.Text, out var amOut) ||
            !TryParseOptionalTime(_txtPmIn.Text, out var pmIn) ||
            !TryParseOptionalTime(_txtPmOut.Text, out var pmOut))
        {
            _lblError.Text = "Invalid time format. Use HH:mm (e.g. 08:00, 17:00) or leave blank.";
            return;
        }

        string selectedStatus = _cmbStatus.SelectedItem;
        double workedHours = 0;
        int lateMinutes = 0;
        int undertimeMinutes = 0;
        int overtimeMinutes = 0;

        if (!selectedStatus.Equals("Absent", StringComparison.OrdinalIgnoreCase) &&
            !selectedStatus.Equals("On Leave", StringComparison.OrdinalIgnoreCase))
        {
            var schedule = PayrollConfigStore.Shared.GetShiftSchedule();
            (workedHours, lateMinutes, undertimeMinutes, overtimeMinutes, _) =
                AttendanceCsvImportService.ComputeMetricsForTimes(amIn, amOut, pmIn, pmOut, schedule);
        }

        UpdatedRecord = _source with
        {
            AmIn = amIn,
            AmOut = amOut,
            PmIn = pmIn,
            PmOut = pmOut,
            WorkedHours = workedHours,
            LateMinutes = lateMinutes,
            UndertimeMinutes = undertimeMinutes,
            OvertimeMinutes = overtimeMinutes,
            Location = string.IsNullOrWhiteSpace(_txtLocation.Text) ? _source.Location : _txtLocation.Text.Trim(),
            Status = selectedStatus,
            Source = "Manual Adjustment",
            Remarks = _txtRemarks.Text.Trim()
        };

        if (AppSession.ActiveCompanyId is long companyId)
        {
            var auditRes = await AppServices.Operations.RecordAttendanceUpdatedAsync(
                AppSession.SessionToken,
                companyId,
                UpdatedRecord.EmployeeId,
                UpdatedRecord.EmployeeName,
                UpdatedRecord.Date,
                new
                {
                    am_in = _source.AmIn,
                    am_out = _source.AmOut,
                    pm_in = _source.PmIn,
                    pm_out = _source.PmOut,
                    status = _source.Status,
                    location = _source.Location,
                    remarks = _source.Remarks
                },
                new
                {
                    am_in = UpdatedRecord.AmIn,
                    am_out = UpdatedRecord.AmOut,
                    pm_in = UpdatedRecord.PmIn,
                    pm_out = UpdatedRecord.PmOut,
                    status = UpdatedRecord.Status,
                    location = UpdatedRecord.Location,
                    remarks = UpdatedRecord.Remarks
                });

            if (AppServices.HandleAuthorizationFailure(auditRes, this))
            {
                return;
            }
        }

        AttendanceStore.Shared.UpsertRecord(UpdatedRecord);
        DialogResult = DialogResult.OK;
        Close();
    }
}
