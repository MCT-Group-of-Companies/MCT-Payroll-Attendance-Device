using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>One payslip with its Download and Print buttons, shared by the payslip pages and the employee profile.</summary>
public sealed class PayslipPreview : SectionCard
{
    private readonly PayslipActions _actions;
    private readonly AppButton _download;
    private readonly AppButton _print;
    private readonly Panel _content;
    private readonly TableLayoutPanel _buttons;
    private readonly AntdUI.Tag _status = new()
    {
        Size = new Size(66, 24),
        Font = AppTheme.Typography.CreateFont(9f, FontStyle.Regular),
        AccessibleName = "Payslip status"
    };
    private Payslip? _slip;

    public PayslipPreview(PayslipActions actions)
    {
        _actions = actions;
        Dock = DockStyle.Fill;
        Margin = new Padding(12, 0, 0, 4);
        Title = "Payslip Preview";
        SetHeaderAction(_status);

        _content = new Panel { Dock = DockStyle.Fill, BackColor = AppTheme.Colors.SurfaceWhite };
        _download = UiKit.PlainButton("Download Payslip", AppButtonVariant.CompactAction);
        _print = UiKit.PlainButton("Print", AppButtonVariant.SecondaryOutline);
        _download.Click += (_, _) => _ = _slip is { } slip ? _actions.DownloadAsync(slip) : Task.CompletedTask;
        _print.Click += (_, _) => _ = _slip is { } slip ? _actions.PrintAsync([slip]) : Task.CompletedTask;
        _download.Dock = _print.Dock = DockStyle.Fill;
        _download.Margin = new Padding(0, 0, 6, 0);
        _print.Margin = new Padding(6, 0, 0, 0);

        _buttons = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceWhite
        };
        _buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
        _buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
        _buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        _buttons.Controls.Add(_download, 0, 0);
        _buttons.Controls.Add(_print, 1, 0);

        BodyHost.Controls.Add(_content);
        BodyHost.Controls.Add(_buttons);
        _actions.BusyChanged += UpdateButtons;
        ShowMessage("No payslip selected");
    }

    private void UpdateButtons() => _download.Enabled = _print.Enabled = _slip is not null && !_actions.IsBusy;

    /// <summary>Shows why there is no payslip here.</summary>
    public void ShowMessage(string message)
    {
        Reset(null);
        Subtitle = "-";
        _content.Controls.Add(UiKit.Text(message, AppTheme.Typography.Body(), AppTheme.Colors.TextMuted, ContentAlignment.MiddleCenter));
    }

    public void ShowPayslip(Payslip slip)
    {
        Reset(slip);
        Subtitle = slip.Period.Label;
        _status.Text = slip.Status;
        _status.Type = MctTableHelper.CreateStatusTag(slip.Status).Type;

        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = AppTheme.Colors.SurfaceWhite };
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));

        var employee = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 56,
            CornerRadius = 10,
            BackColor = AppTheme.Colors.SurfaceMuted,
            BorderColor = AppTheme.Colors.BorderDefault,
            BorderThickness = 1f,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(0, 0, 0, 6)
        };
        Label name = UiKit.Text(
            $"{slip.Details.EmployeeName} ({slip.Details.EmployeeCode})", AppTheme.Typography.CreateFont(11f, FontStyle.Bold), AppTheme.Colors.TextDark);
        Label meta = UiKit.Text(
            $"{slip.Details.CompanyName} · {slip.Details.Shift} Shift", AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular), AppTheme.Colors.TextSecondary);
        name.Dock = meta.Dock = DockStyle.Top;
        name.AutoEllipsis = meta.AutoEllipsis = true;
        name.Height = 22;
        meta.Height = 18;
        employee.Controls.Add(meta);
        employee.Controls.Add(name);

        PayrollResult pay = slip.Pay;
        var details = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = AppTheme.Colors.SurfaceWhite, Margin = new Padding(0, 0, 0, 6) };
        details.Controls.Add(UiKit.Lines(
        [
            .. pay.Lines.Where(l => l.Kind == PayLineKind.Earning).Select(l => (l.Label, UiKit.Peso(l.Amount), false)),
            ("Gross Pay", UiKit.Peso(pay.GrossPay), true),
            .. pay.Lines.Where(l => l.Kind == PayLineKind.Deduction).Select(l => (l.Label, UiKit.Peso(-l.Amount), false)),
            ("Total Deductions", UiKit.Peso(-pay.TotalDeductions), true)
        ], 22f));

        var net = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            CornerRadius = 10,
            BackColor = AppTheme.Colors.StatusActiveBg,
            BorderColor = Color.FromArgb(203, 231, 220),
            BorderThickness = 1f,
            Padding = new Padding(14, 0, 14, 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        Label netTitle = UiKit.Text("NET PAY", AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold), AppTheme.Colors.StatusActiveFg);
        netTitle.Dock = DockStyle.Left;
        netTitle.Width = 70;
        net.Controls.Add(UiKit.Text(
            UiKit.Peso(pay.NetPay), AppTheme.Typography.CreateFont(13.5f, FontStyle.Bold), AppTheme.Colors.StatusActiveFg, ContentAlignment.MiddleRight));
        net.Controls.Add(netTitle);

        stack.Controls.Add(employee, 0, 0);
        stack.Controls.Add(details, 0, 1);
        stack.Controls.Add(net, 0, 2);
        _content.Controls.Add(stack);
    }

    private void Reset(Payslip? slip)
    {
        _slip = slip;
        _buttons.Visible = _status.Visible = slip is not null;
        foreach (Control control in _content.Controls.Cast<Control>().ToArray())
        {
            control.Dispose();
        }
        UpdateButtons();
    }
}
