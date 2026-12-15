using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Employee Attendance Details modal matching Figma FINAL UI, backed by AttendanceStore.
/// </summary>
public class EmployeeAttendanceModal : BaseModalForm
{
    private readonly IReadOnlyList<AttendanceRecord> _employeeRecords;
    private readonly DataGridView _grid;
    private string _statusFilter = "All";

    public EmployeeAttendanceModal(
        string initials = "BB",
        string name = "Bernadette Balagot",
        string company = "MCT Hotel",
        string role = "Supervisor",
        string empId = "EMP-2026-001")
    {
        Size = new Size(774, 683);
        BackColor = AppTheme.Colors.SurfaceModal;

        _employeeRecords = AttendanceStore.Shared.GetForEmployee(empId, name);
        var summary = AttendanceStore.Shared.ComputeEmployeeSummary(empId, name);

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
            BackColor = Color.Transparent,
            Text = "View Details",
            Size = new Size(92, 30),
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold),
            Location = new Point(236, 16)
        };
        btnViewDetails.Click += (_, _) =>
        {
            var emp = EmployeeDirectoryService.CreateDefaultEmployees()
                .FirstOrDefault(e =>
                    e.EmployeeId.Equals(empId, StringComparison.OrdinalIgnoreCase) ||
                    e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase));

            using var view = emp is not null
                ? new ViewDetailsModal(emp.Initials, emp.FullName, emp.Company, emp.Email, emp.Phone, $"₱{emp.BasicSalary:N0}", emp.WorkingDays)
                : new ViewDetailsModal(initials, name, company);
            view.ShowDialog(this);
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

        string avgHoursDisplay = FormatHours(summary.AvgWorkHours);
        string avgOtDisplay = summary.AvgOvertimeMinutes > 0
            ? AttendanceRecord.FormatDuration(summary.AvgOvertimeMinutes)
            : "0 mins";

        AddMetadataRow(detailsCard, 375, 22, "Company", company, false);
        AddMetadataRow(detailsCard, 375, 62, "Role", role, false);
        AddMetadataRow(detailsCard, 375, 102, "Avg. Work Hours", avgHoursDisplay, true);
        AddMetadataRow(detailsCard, 375, 142, "Avg. Overtime", avgOtDisplay, true);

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
        AddSummaryColumn(summaryBox, 16, "Total Present Days", $"{summary.PresentDays} {(summary.PresentDays == 1 ? "day" : "days")}");
        AddSummaryColumn(summaryBox, 259, "Total Absent Days", $"{summary.AbsentDays} {(summary.AbsentDays == 1 ? "Day" : "Days")}");
        AddSummaryColumn(summaryBox, 502, "Total Leave Days", $"{summary.LeaveDays} {(summary.LeaveDays == 1 ? "Day" : "Days")}");

        string periodText = _employeeRecords.Count > 0
            ? _employeeRecords[0].Date.ToString("MMMM yyyy")
            : DateTime.Today.ToString("MMMM yyyy");

        var lblMonth = new Label
        {
            Text = periodText,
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
        btnExport.Click += (_, _) => ExportEmployeeCsv(name);

        var btnFilter = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            CornerRadius = 6,
            Text = "Filter: All",
            ShowDropdownChevron = true,
            Size = new Size(116, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Location = new Point(636, 446)
        };
        btnExport.Location = new Point(492, 446);

        var filterMenu = new ContextMenuStrip
        {
            Renderer = new MctMenuRenderer(),
            ShowImageMargin = false,
            BackColor = AppTheme.Colors.SurfaceWhite,
            Font = AppTheme.Typography.Body()
        };
        foreach (string option in new[] { "All", "Early", "Late", "Absent" })
        {
            var item = new ToolStripMenuItem(option);
            item.Click += (_, _) =>
            {
                _statusFilter = option;
                btnFilter.Text = $"Filter: {option}";
                BindGridRows();
            };
            filterMenu.Items.Add(item);
        }
        btnFilter.Click += (_, _) => filterMenu.Show(btnFilter, new Point(0, btnFilter.Height + 4));

        _grid = new DataGridView
        {
            Location = new Point(22, 496),
            Size = new Size(730, 165),
            BackgroundColor = AppTheme.Colors.SurfaceWhite,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = AppTheme.Colors.Divider,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            EnableHeadersVisualStyles = false,
            AllowUserToAddRows = false,
            RowHeadersVisible = false,
            ReadOnly = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeight = 40,
            RowTemplate = { Height = 50 }
        };
        _grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = AppTheme.Colors.PrimarySolid,
            SelectionBackColor = AppTheme.Colors.PrimarySolid,
            ForeColor = Color.White,
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold)
        };
        _grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = AppTheme.Colors.SurfaceWhite,
            ForeColor = AppTheme.Colors.TextPrimary,
            SelectionBackColor = AppTheme.Colors.SurfaceInput,
            SelectionForeColor = AppTheme.Colors.TextPrimary,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular)
        };
        _grid.Columns.Add("Date", "Start Date");
        _grid.Columns.Add("Clock", "Clock in - Clock Out");
        _grid.Columns.Add("Overtime", "Overtime");
        _grid.Columns.Add("Location", "Location");
        _grid.Columns.Add("Status", "Status");

        BindGridRows();

        Controls.Add(header);
        Controls.Add(detailsCard);
        Controls.Add(lblSummaryHeading);
        Controls.Add(summaryBox);
        Controls.Add(lblMonth);
        Controls.Add(btnExport);
        Controls.Add(btnFilter);
        Controls.Add(_grid);
    }

    private void BindGridRows()
    {
        _grid.Rows.Clear();
        var rows = _statusFilter == "All"
            ? _employeeRecords
            : _employeeRecords.Where(r => r.Status.Equals(_statusFilter, StringComparison.OrdinalIgnoreCase)).ToList();

        foreach (var rec in rows)
        {
            _grid.Rows.Add(rec.FormattedDate, rec.ClockWindowCombined, rec.OvertimeDisplay, rec.Location, rec.Status);
        }
    }

    private void ExportEmployeeCsv(string employeeName)
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Export Employee Attendance CSV",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"{employeeName.Replace(' ', '_')}_attendance_{DateTime.Today:yyyyMMdd}.csv"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("EmployeeId,Name,Company,Role,Date,AmIn,AmOut,PmIn,PmOut,OvertimeMinutes,LateMinutes,WorkedHours,Location,Status");
        foreach (var r in _employeeRecords)
        {
            sb.AppendLine(string.Join(",",
                Escape(r.EmployeeId),
                Escape(r.EmployeeName),
                Escape(r.Company),
                Escape(r.Role),
                r.Date.ToString("yyyy-MM-dd"),
                r.AmIn?.ToString(@"hh\:mm") ?? "",
                r.AmOut?.ToString(@"hh\:mm") ?? "",
                r.PmIn?.ToString(@"hh\:mm") ?? "",
                r.PmOut?.ToString(@"hh\:mm") ?? "",
                r.OvertimeMinutes,
                r.LateMinutes,
                r.WorkedHours,
                Escape(r.Location),
                Escape(r.Status)));
        }

        File.WriteAllText(dialog.FileName, sb.ToString());
        MessageBox.Show(this, $"Exported {_employeeRecords.Count} record(s).", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static string Escape(string s) => s.Contains(',') || s.Contains('"') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;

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

    private static void AddMetadataRow(Control parent, int x, int y, string label, string value, bool asChip)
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
        }
        else
        {
            parent.Controls.Add(new Label
            {
                Text = value,
                Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
                ForeColor = AppTheme.Colors.TextSecondary,
                UseCompatibleTextRendering = true,
                AutoSize = true,
                Location = new Point(x + 180, y)
            });
        }
    }

    private static void AddSummaryColumn(Control parent, int x, string title, string value)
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
        parent.Controls.Add(new Label
        {
            Text = value,
            Font = AppTheme.Typography.CreateFont(12f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(x, 38)
        });
    }
}
