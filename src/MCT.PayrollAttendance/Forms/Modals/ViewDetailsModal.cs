using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Employee information preview modal using the unified SurfaceModal UI system.
/// </summary>
public class ViewDetailsModal : BaseModalForm
{
    public ViewDetailsModal(EmployeeRecord employee)
    {
        (string initials, string name, string company) = (employee.Initials, employee.FullName, employee.Company);
        Size = new Size(640, 656);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader("Employee Information");

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(32, 20, 32, 16),
            BackColor = AppTheme.Colors.SurfaceModal,
            Margin = new Padding(0)
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        for (int i = 0; i < 5; i++)
        {
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        // 1. Profile summary header
        var profileRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 88,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 14)
        };
        profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84f));
        profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        var avatar = new AvatarBadge
        {
            Initials = initials,
            Size = new Size(68, 68),
            Font = AppTheme.Typography.CreateFont(19f, FontStyle.Bold),
            Margin = new Padding(0, 4, 0, 0)
        };

        var nameStack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 6, 0, 0)
        };
        nameStack.Controls.Add(new Label
        {
            Text = name,
            Font = AppTheme.Typography.CreateFont(20f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Margin = new Padding(0)
        });
        nameStack.Controls.Add(new Label
        {
            Text = company,
            Font = AppTheme.Typography.CreateFont(12f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 0)
        });
        profileRow.Controls.Add(avatar, 0, 0);
        profileRow.Controls.Add(nameStack, 1, 0);

        // 2. Contact & Salary Card
        var infoCard = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 148,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(20, 14, 20, 14),
            Margin = new Padding(0, 0, 0, 14)
        };

        var infoGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent
        };
        infoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
        infoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
        infoGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        infoGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        infoGrid.Controls.Add(CreateFieldBlock("Email address", string.IsNullOrWhiteSpace(employee.Email) ? "-" : employee.Email), 0, 0);
        infoGrid.Controls.Add(CreateFieldBlock("Contact number", string.IsNullOrWhiteSpace(employee.Phone) ? "-" : employee.Phone), 1, 0);
        infoGrid.Controls.Add(CreateFieldBlock("Company", company.ToUpperInvariant()), 0, 1);
        infoGrid.Controls.Add(CreateFieldBlock(employee.SalaryType == "DAILY" ? "Daily rate" : "Monthly salary", UiKit.Peso(employee.BasicSalary)), 1, 1);
        infoCard.Controls.Add(infoGrid);

        // 3. Working days card
        bool[] days = employee.WorkingDays;
        int activeCount = days.Count(d => d);

        var daysCard = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 96,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(20, 12, 20, 12),
            Margin = new Padding(0, 0, 0, 14)
        };

        var daysHeader = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = Color.Transparent };
        daysHeader.Controls.Add(new Label
        {
            Text = "Working days",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Dock = DockStyle.Left
        });
        daysHeader.Controls.Add(new Label
        {
            Text = $"{activeCount} working days",
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Dock = DockStyle.Right
        });

        var daysStrip = new WorkingDaysStrip
        {
            DisplayMode = WorkingDaysDisplayMode.ExpandedChips,
            WorkingDays = days,
            Dock = DockStyle.Fill
        };
        daysCard.Controls.Add(daysStrip);
        daysCard.Controls.Add(daysHeader);

        // 4. Attendance summary row
        var attendanceCard = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 84,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(20, 12, 20, 12),
            Margin = new Padding(0)
        };

        var attLeft = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 300,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent
        };
        attLeft.Controls.Add(new Label
        {
            Text = "Attendance",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Margin = new Padding(0)
        });
        attLeft.Controls.Add(new Label
        {
            Text = "Latest attendance records",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Margin = new Padding(0)
        });

        var lnkSeeAll = new LinkLabel
        {
            Text = "See All  →",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
            LinkColor = AppTheme.Colors.PrimaryDeep,
            ActiveLinkColor = AppTheme.Colors.PrimaryFocus,
            LinkBehavior = LinkBehavior.HoverUnderline,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Dock = DockStyle.Right,
            TextAlign = ContentAlignment.MiddleRight
        };
        lnkSeeAll.LinkClicked += (_, _) =>
        {
            using var attModal = new EmployeeAttendanceModal(initials, name, company, employee.Department, employee.EmployeeId);
            attModal.ShowDialog(this);
        };
        attendanceCard.Controls.Add(attLeft);
        attendanceCard.Controls.Add(lnkSeeAll);

        body.Controls.Add(profileRow, 0, 0);
        body.Controls.Add(infoCard, 0, 1);
        body.Controls.Add(daysCard, 0, 2);
        body.Controls.Add(attendanceCard, 0, 3);

        // Footer
        var btnClose = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Close",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
            Size = new Size(110, 44),
            Margin = new Padding(0, 0, 12, 0)
        };
        btnClose.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var btnAttendance = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "View Attendance",
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
            Size = new Size(176, 44)
        };
        btnAttendance.Click += (_, _) =>
        {
            using var attModal = new EmployeeAttendanceModal(initials, name, company, employee.Department, employee.EmployeeId);
            attModal.ShowDialog(this);
        };

        var footer = BuildUnifiedFooter(btnClose, btnAttendance);

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);
    }

    private static Control CreateFieldBlock(string caption, string value)
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        panel.Controls.Add(new Label
        {
            Text = caption,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Margin = new Padding(0)
        });
        panel.Controls.Add(new Label
        {
            Text = value,
            Font = AppTheme.Typography.CreateFont(11.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 0)
        });
        return panel;
    }
}
