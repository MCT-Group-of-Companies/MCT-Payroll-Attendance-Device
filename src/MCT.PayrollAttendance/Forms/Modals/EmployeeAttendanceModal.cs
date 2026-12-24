using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Operations;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Employee Attendance Details modal matching Figma FINAL UI, showing the active company's saved attendance.
/// </summary>
public class EmployeeAttendanceModal : BaseModalForm
{
    private sealed class AttendanceModalRow
    {
        public required string Date { get; init; }
        public required string Clock { get; init; }
        public required string Overtime { get; init; }
        public required string Location { get; init; }
        public required AntdUI.CellTag Status { get; init; }
    }

    private IReadOnlyList<AttendanceRecord> _employeeRecords = [];
    private readonly AntdUI.Table _grid;
    private string _statusFilter = "All";

    public EmployeeAttendanceModal(
        string initials,
        string name,
        string company,
        string role,
        string empId)
    {
        Size = new Size(774, 683);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader("Employee Attendance Details", asBadge: true);

        // Top Employee Details Card (730x214)
        var detailsCard = new RoundedPanel
        {
            Location = new Point(22, 90),
            Size = new Size(730, 214),
            CornerRadius = 14,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderSubtle
        };

        var profileCard = new RoundedPanel
        {
            Location = new Point(6, 6),
            Size = new Size(346, 200),
            CornerRadius = 9,
            BorderThickness = 0f,
            UseBrandGradient = true,
            GradientAngle = 196f
        };

        var avatar = new AvatarBadge
        {
            Initials = initials,
            ShowOnlineIndicator = true,
            BackColor = Color.Transparent,
            Size = new Size(68, 68),
            Font = AppTheme.Typography.CreateFont(18f, FontStyle.Bold),
            Location = new Point(22, 20)
        };

        var btnViewDetails = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.Chip,
            CanvasBackColor = Color.FromArgb(215, 237, 250),
            Text = "View Details",
            Size = new Size(96, 30),
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold),
            Location = new Point(232, 16)
        };
        btnViewDetails.Click += (_, _) =>
        {
            btnViewDetails.Enabled = false;
            ScreenLoader.Run(this, () => CompanyScopeLoader.LoadActiveCompanyEmployeesAsync(Permission.ManageEmployees, this), employees =>
            {
                btnViewDetails.Enabled = true;
                if (employees.FirstOrDefault(e => e.EmployeeId.Equals(empId, StringComparison.OrdinalIgnoreCase)) is { } emp)
                {
                    using var view = new ViewDetailsModal(emp);
                    view.ShowDialog(this);
                }
            });
        };

        var lblEmpId = new Label
        {
            Text = empId,
            BackColor = Color.Transparent,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(20, 98)
        };

        var lblEmpName = new Label
        {
            Text = name,
            BackColor = Color.Transparent,
            Font = AppTheme.Typography.CreateFont(13f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(20, 134)
        };

        var activePill = new StatusPill
        {
            Kind = StatusPillKind.Active,
            BackColor = Color.Transparent,
            Size = new Size(70, 21),
            Location = new Point(200, 135)
        };

        var lblRoleSub = new Label
        {
            Text = role,
            BackColor = Color.Transparent,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(20, 166)
        };

        profileCard.Controls.Add(avatar);
        profileCard.Controls.Add(btnViewDetails);
        profileCard.Controls.Add(lblEmpId);
        profileCard.Controls.Add(lblEmpName);
        profileCard.Controls.Add(activePill);
        profileCard.Controls.Add(lblRoleSub);
        detailsCard.Controls.Add(profileCard);

        AddMetadataRow(detailsCard, 375, 22, "Company", company, false);
        AddMetadataRow(detailsCard, 375, 62, "Role", role, false);
        Control avgHours = AddMetadataRow(detailsCard, 375, 102, "Avg. Work Hours", "-", true);
        Control avgOvertime = AddMetadataRow(detailsCard, 375, 142, "Avg. Overtime", "-", true);

        // Attendance Summary (730x107)
        var lblSummaryHeading = new Label
        {
            Text = "Attendance Summary",
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(22, 322)
        };

        var summaryBox = new RoundedPanel
        {
            Location = new Point(22, 348),
            Size = new Size(730, 74),
            CornerRadius = 5,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderSubtle
        };
        summaryBox.Paint += (_, e) =>
        {
            using var pen = new Pen(AppTheme.Colors.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 243, 0, 243, 74);
            e.Graphics.DrawLine(pen, 486, 0, 486, 74);
        };
        Label present = AddSummaryColumn(summaryBox, 16, "Total Present Days", "-");
        Label absent = AddSummaryColumn(summaryBox, 259, "Total Absent Days", "-");
        Label late = AddSummaryColumn(summaryBox, 502, "Total Late Days", "-");

        var lblMonth = new Label
        {
            Text = DateTime.Today.ToString("MMMM yyyy"),
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(22, 456)
        };

        var btnExport = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = 6,
            Text = "Export CSV",
            LeadingIcon = AppButtonIcon.Export,
            Size = new Size(134, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Location = new Point(492, 446)
        };
        btnExport.Enabled = false;
        btnExport.Click += (_, _) => ExportEmployeeCsv(name);

        var filterDropdown = new FilterDropdown
        {
            Size = new Size(146, 40),
            Location = new Point(606, 444)
        };
        filterDropdown.SetItems(["All", "Early", "Late", "Half Day", "Absent", "Unconfirmed"], "All");
        filterDropdown.SelectedItemChanged += (_, val) =>
        {
            _statusFilter = val;
            BindGridRows();
        };
        btnExport.Location = new Point(458, 446);

        _grid = MctTableHelper.CreateTable(rowHeight: 40, headerHeight: 38);
        _grid.Dock = DockStyle.None;
        _grid.Location = new Point(22, 496);
        _grid.Size = new Size(730, 165);
        _grid.Columns =
        [
            new AntdUI.Column("Date", "Start Date", AntdUI.ColumnAlign.Left) { Width = "22%", Ellipsis = true },
            new AntdUI.Column("Clock", "Clock in - Clock Out", AntdUI.ColumnAlign.Left) { Ellipsis = true },
            new AntdUI.Column("Overtime", "Overtime", AntdUI.ColumnAlign.Left) { Width = "16%", Ellipsis = true },
            new AntdUI.Column("Location", "Remarks", AntdUI.ColumnAlign.Left) { Width = "18%", Ellipsis = true },
            new AntdUI.Column("Status", "Status", AntdUI.ColumnAlign.Center) { Width = "16%" }
        ];

        string emptyText = _grid.EmptyText ?? string.Empty;
        _grid.EmptyText = ScreenLoader.LoadingText;
        BindGridRows();

        Controls.Add(header);
        Controls.Add(detailsCard);
        Controls.Add(lblSummaryHeading);
        Controls.Add(summaryBox);
        Controls.Add(lblMonth);
        Controls.Add(btnExport);
        Controls.Add(filterDropdown);
        Controls.Add(_grid);

        ScreenLoader.Run(this, () => CompanyScopeLoader.LoadActiveCompanyAttendanceAsync(), records =>
        {
            _employeeRecords = records.Where(r => r.EmployeeId.Equals(empId, StringComparison.OrdinalIgnoreCase)).ToList();
            var summary = CompanyScopeLoader.ComputeAttendanceSummary(_employeeRecords);
            avgHours.Text = FormatHours(summary.AvgWorkHours);
            avgOvertime.Text = summary.AvgOvertimeMinutes > 0
                ? AttendanceRecord.FormatDuration(summary.AvgOvertimeMinutes)
                : "0 mins";
            present.Text = $"{summary.PresentDays} {(summary.PresentDays == 1 ? "day" : "days")}";
            absent.Text = $"{summary.AbsentDays} {(summary.AbsentDays == 1 ? "Day" : "Days")}";
            late.Text = $"{summary.LateDays} {(summary.LateDays == 1 ? "Day" : "Days")}";
            if (_employeeRecords.Count > 0)
            {
                lblMonth.Text = _employeeRecords[0].Date.ToString("MMMM yyyy");
            }
            btnExport.Enabled = true;
            _grid.EmptyText = emptyText;
            BindGridRows();
        });
    }

    private void BindGridRows()
    {
        var rows = _statusFilter == "All"
            ? _employeeRecords
            : _employeeRecords.Where(r => r.Status.Equals(_statusFilter, StringComparison.OrdinalIgnoreCase)).ToList();

        _grid.DataSource = rows.Select(rec => new AttendanceModalRow
        {
            Date = rec.FormattedDate,
            Clock = rec.ClockWindowCombined,
            Overtime = rec.OvertimeDisplay,
            Location = rec.Location,
            Status = MctTableHelper.CreateStatusTag(rec.Status)
        }).ToList();
    }

    private void ExportEmployeeCsv(string employeeName)
    {
        var sb = new StringBuilder();
        sb.AppendLine("EmployeeId,Name,Company,Role,Date,AmIn,AmOut,PmIn,PmOut,OvertimeMinutes,LateMinutes,WorkedHours,Remarks,Status");
        foreach (var r in _employeeRecords)
        {
            sb.AppendLine(string.Join(",",
                UiKit.Csv(r.EmployeeId),
                UiKit.Csv(r.EmployeeName),
                UiKit.Csv(r.Company),
                UiKit.Csv(r.Role),
                r.Date.ToString("yyyy-MM-dd"),
                r.AmIn?.ToString(@"hh\:mm") ?? "",
                r.AmOut?.ToString(@"hh\:mm") ?? "",
                r.PmIn?.ToString(@"hh\:mm") ?? "",
                r.PmOut?.ToString(@"hh\:mm") ?? "",
                r.OvertimeMinutes,
                r.LateMinutes,
                r.WorkedHours,
                UiKit.Csv(r.Location),
                UiKit.Csv(r.Status)));
        }

        UiKit.SaveText(this, $"{employeeName.Replace(' ', '_')}_attendance_{DateTime.Today:yyyyMMdd}.csv", sb.ToString());
    }

    private static string FormatHours(double hours)
    {
        if (hours <= 0)
        {
            return "0hrs 0 mins";
        }
        int totalMins = (int)Math.Round(hours * 60);
        int h = totalMins / 60;
        int m = totalMins % 60;
        return $"{h}hrs {m} mins";
    }

    private static Control AddMetadataRow(Control parent, int x, int y, string label, string value, bool asChip)
    {
        parent.Controls.Add(new Label
        {
            Text = label,
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(x, y)
        });

        if (asChip)
        {
            var chip = new StatusPill
            {
                Kind = StatusPillKind.Duration,
                Text = value,
                Size = new Size(106, 24),
                Location = new Point(x + 180, y - 2)
            };
            parent.Controls.Add(chip);
            return chip;
        }
        else
        {
            var text = new Label
            {
                Text = value,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
                ForeColor = AppTheme.Colors.TextSecondary,
                UseCompatibleTextRendering = true,
                AutoSize = true,
                Location = new Point(x + 180, y)
            };
            parent.Controls.Add(text);
            return text;
        }
    }

    private static Label AddSummaryColumn(Control parent, int x, string title, string value)
    {
        parent.Controls.Add(new Label
        {
            Text = title,
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(x, 12)
        });
        var number = new Label
        {
            Text = value,
            Font = AppTheme.Typography.CreateFont(12f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(x, 38)
        };
        parent.Controls.Add(number);
        return number;
    }
}
