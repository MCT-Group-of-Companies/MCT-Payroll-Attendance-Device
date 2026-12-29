using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Forms.Validation;

namespace MCT.PayrollAttendance.Controls;

/// <summary>
/// Shared payroll and statutory benefit fields control used by AddEmployeeModal and UserAccountEditorModal.
/// </summary>
public sealed class EmployeePayrollFieldsControl : UserControl
{
    private readonly AppTextBox _txtSalary;
    private readonly FilterDropdown _cmbShift;
    private readonly AntdUI.DatePicker _dtpDateHired;
    private readonly Label _lblDateHiredError;
    private readonly Label _lblWorkingDaysError;
    private readonly Label _deductionsNote;
    private readonly bool[] _workingDays = [false, true, true, true, true, true, false];
    private readonly List<Panel> _dayButtons = new(7);
    private readonly ToolTip _dayToolTip = new() { InitialDelay = 250, ReshowDelay = 100 };
    private static readonly string[] DayShortNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    private static readonly string[] DayFullNames = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
    private bool _isBusy;

    public event EventHandler? FieldsChanged;

    public string BasicSalaryText => _txtSalary.Text;
    public string SelectedShift => _cmbShift.SelectedItem;
    public DateOnly DateHired => UiKit.ValueOf(_dtpDateHired);
    public bool[] WorkingDays => (bool[])_workingDays.Clone();

    /// <summary>Off for admin and supervisor accounts, which are not paid here and have no Payroll &amp; Deductions tab.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowsDeductionsNote
    {
        get => _deductionsNote.Visible;
        set => _deductionsNote.Visible = value;
    }

    public EmployeePayrollFieldsControl()
    {
        BackColor = Color.Transparent;
        AutoSize = true;
        Dock = DockStyle.Top;

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _txtSalary = CreateField("Basic Salary (PHP)", "25000");
        _txtSalary.TextChanged += (_, _) => FieldsChanged?.Invoke(this, EventArgs.Empty);

        _cmbShift = CreateDropdown(["Morning", "Night"]);
        _cmbShift.SelectedItemChanged += (_, _) => FieldsChanged?.Invoke(this, EventArgs.Empty);

        _dtpDateHired = UiKit.DatePicker(DateOnly.FromDateTime(DateTime.Today));
        _dtpDateHired.ValueChanged += (_, _) => FieldsChanged?.Invoke(this, EventArgs.Empty);

        _lblDateHiredError = CreateInlineErrorLabel();
        _lblWorkingDaysError = CreateInlineErrorLabel();

        var dateHiredPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 88,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(6, 4, 6, 4),
            BackColor = Color.Transparent
        };
        dateHiredPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
        dateHiredPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
        dateHiredPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
        dateHiredPanel.Controls.Add(new Label
        {
            Text = "Date Hired",
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        }, 0, 0);
        dateHiredPanel.Controls.Add(_dtpDateHired, 0, 1);
        dateHiredPanel.Controls.Add(_lblDateHiredError, 0, 2);

        grid.Controls.Add(_txtSalary, 0, 0);
        grid.Controls.Add(WrapLabeled("Shift", _cmbShift), 1, 0);

        grid.Controls.Add(dateHiredPanel, 0, 1);
        grid.SetColumnSpan(dateHiredPanel, 2);

        var workingDaysSection = BuildWorkingDaysSection();
        grid.Controls.Add(workingDaysSection, 0, 2);
        grid.SetColumnSpan(workingDaysSection, 2);

        _deductionsNote = new Label
        {
            Text = "Deductions follow the company rates. Change them in Payroll & Deductions.",
            Font = AppTheme.Typography.Body(),
            ForeColor = AppTheme.Colors.TextMuted,
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(6, 10, 6, 6),
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        grid.Controls.Add(_deductionsNote, 0, 3);
        grid.SetColumnSpan(_deductionsNote, 2);

        Controls.Add(grid);

        LoadDefaults();
    }

    public void LoadDefaults()
    {
        _txtSalary.Text = string.Empty;
        _cmbShift.SelectedItem = "Morning";
        _dtpDateHired.Value = DateTime.Today;
        SetWorkingDays([false, true, true, true, true, true, false]);
    }

    public void LoadValues(
        decimal basicSalary,
        string shift,
        DateTime dateHired,
        bool[]? workingDays)
    {
        _txtSalary.Text = basicSalary > 0m ? basicSalary.ToString("0.##") : string.Empty;
        _cmbShift.SelectedItem = shift.Equals("Night", StringComparison.OrdinalIgnoreCase) ? "Night" : "Morning";
        _dtpDateHired.Value = dateHired == default ? DateTime.Today : dateHired;
        SetWorkingDays(workingDays);
    }

    public void ApplyValidationErrors(EmployeeFormValidationResult validation)
    {
        _txtSalary.ErrorMessage = validation.BasicSalaryError ?? string.Empty;
        ShowInlineError(_lblDateHiredError, validation.DateHiredError);
        ShowInlineError(_lblWorkingDaysError, validation.WorkingDaysError);
    }

    public void ClearErrors()
    {
        _txtSalary.ErrorMessage = string.Empty;
        ShowInlineError(_lblDateHiredError, null);
        ShowInlineError(_lblWorkingDaysError, null);
    }

    public void SetBusy(bool busy)
    {
        _isBusy = busy;
        _txtSalary.Enabled = !busy;
        _cmbShift.Enabled = !busy;
        _dtpDateHired.Enabled = !busy;
    }

    private void SetWorkingDays(bool[]? days)
    {
        if (days is { Length: 7 })
        {
            Array.Copy(days, _workingDays, 7);
        }
        else
        {
            Array.Copy(new[] { false, true, true, true, true, true, false }, _workingDays, 7);
        }

        for (int i = 0; i < _dayButtons.Count; i++)
        {
            UpdateDayToolTip(i);
            _dayButtons[i].Invalidate();
        }
    }

    private void UpdateDayToolTip(int dayIndex)
    {
        if (dayIndex < 0 || dayIndex >= _dayButtons.Count) return;
        string state = _workingDays[dayIndex] ? "Working day (click to set off)" : "Off day (click to set working)";
        _dayToolTip.SetToolTip(_dayButtons[dayIndex], $"{DayFullNames[dayIndex]} — {state}");
    }

    private Control BuildWorkingDaysSection()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 96,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(6, 4, 6, 4),
            BackColor = Color.Transparent
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 50f));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));

        panel.Controls.Add(new Label
        {
            Text = "Working Days",
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        }, 0, 0);

        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 6, 0, 0),
            BackColor = Color.Transparent
        };

        for (int i = 0; i < 7; i++)
        {
            int dayIndex = i;
            var dayBtn = new Panel
            {
                Size = new Size(64, 38),
                BackColor = AppTheme.Colors.SurfaceModal,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, i == 6 ? 0 : 10, 0)
            };

            dayBtn.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                bool active = _workingDays[dayIndex];
                var rect = new Rectangle(1, 1, dayBtn.Width - 3, dayBtn.Height - 3);
                using var path = AppTheme.CreateRoundedRectPath(rect, AppTheme.Radii.InputLarge);
                using var bgBrush = new SolidBrush(active ? AppTheme.Colors.Primary : AppTheme.Colors.SurfaceOffDay);
                using var fgBrush = new SolidBrush(active ? Color.White : AppTheme.Colors.TextSecondary);
                using var font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                e.Graphics.FillPath(bgBrush, path);
                e.Graphics.DrawString(DayShortNames[dayIndex], font, fgBrush, rect, sf);
            };
            dayBtn.Click += (_, _) =>
            {
                if (_isBusy) return;
                _workingDays[dayIndex] = !_workingDays[dayIndex];
                UpdateDayToolTip(dayIndex);
                dayBtn.Invalidate();
                ShowInlineError(_lblWorkingDaysError, null);
                FieldsChanged?.Invoke(this, EventArgs.Empty);
            };

            _dayButtons.Add(dayBtn);
            UpdateDayToolTip(dayIndex);
            row.Controls.Add(dayBtn);
        }

        panel.Controls.Add(row, 0, 1);
        panel.Controls.Add(_lblWorkingDaysError, 0, 2);
        return panel;
    }

    private static AppTextBox CreateField(string label, string placeholder) => new()
    {
        LabelText = label,
        PlaceholderText = placeholder,
        BoxFillColor = AppTheme.Colors.SurfaceWhite,
        DefaultBorderColor = AppTheme.Colors.BorderInput,
        CornerRadius = AppTheme.Radii.InputLarge,
        Dock = DockStyle.Fill,
        Height = 76,
        Margin = new Padding(6, 4, 6, 4)
    };

    private static FilterDropdown CreateDropdown(string[] items)
    {
        var dd = new FilterDropdown
        {
            Dock = DockStyle.Top,
            Height = 40
        };
        dd.SetItems(items);
        return dd;
    }

    private static Control WrapLabeled(string label, Control input)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 76,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(6, 4, 6, 4),
            BackColor = Color.Transparent
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        panel.Controls.Add(new Label
        {
            Text = label,
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        }, 0, 0);
        panel.Controls.Add(input, 0, 1);
        return panel;
    }

    private static Label CreateInlineErrorLabel() => new()
    {
        AutoSize = true,
        Font = AppTheme.Typography.CreateFont(8.5f, FontStyle.Bold),
        ForeColor = AppTheme.Colors.ErrorText,
        Dock = DockStyle.Fill,
        Visible = false,
        UseCompatibleTextRendering = true,
        UseMnemonic = false
    };

    private static void ShowInlineError(Label label, string? error)
    {
        label.Text = error ?? string.Empty;
        label.Visible = !string.IsNullOrWhiteSpace(error);
    }
}
