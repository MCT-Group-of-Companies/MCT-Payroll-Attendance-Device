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
    private readonly DateTimePicker _dtpDateHired;
    private readonly Label _lblDateHiredError;
    private readonly Label _lblWorkingDaysError;
    private readonly Label _deductionsNote;
    private readonly bool[] _workingDays = [false, true, true, true, true, true, false];
    private readonly List<Panel> _dayButtons = new(7);
    private bool _isBusy;

    public event EventHandler? FieldsChanged;

    public string BasicSalaryText => _txtSalary.Text;
    public string SelectedShift => _cmbShift.SelectedItem;
    public DateOnly DateHired => DateOnly.FromDateTime(_dtpDateHired.Value.Date);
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

        _dtpDateHired = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Font = AppTheme.Typography.Body(),
            Value = DateTime.Today
        };
        _dtpDateHired.ValueChanged += (_, _) => FieldsChanged?.Invoke(this, EventArgs.Empty);

        var dateClipHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal
        };
        dateClipHost.Layout += (_, _) =>
        {
            _dtpDateHired.Location = new Point(-2, -2);
            _dtpDateHired.Size = new Size(dateClipHost.Width + 4, dateClipHost.Height + 4);
        };
        dateClipHost.Controls.Add(_dtpDateHired);

        var dateWrap = new RoundedPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceModal,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(10, 6, 10, 6)
        };
        dateWrap.Controls.Add(dateClipHost);

        _lblDateHiredError = CreateInlineErrorLabel();
        _lblWorkingDaysError = CreateInlineErrorLabel();

        var dateHiredPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 92,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(6, 4, 6, 4),
            BackColor = Color.Transparent
        };
        dateHiredPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
        dateHiredPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
        dateHiredPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
        dateHiredPanel.Controls.Add(new Label
        {
            Text = "Date Hired",
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        }, 0, 0);
        dateHiredPanel.Controls.Add(dateWrap, 0, 1);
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

        foreach (var btn in _dayButtons)
        {
            btn.Invalidate();
        }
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

        string[] dayLetters = ["S", "M", "T", "W", "T", "F", "S"];
        for (int i = 0; i < 7; i++)
        {
            int dayIndex = i;
            var circleBtn = new Panel
            {
                Size = new Size(38, 38),
                BackColor = AppTheme.Colors.SurfaceModal,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, i == 6 ? 0 : 12, 0)
            };

            circleBtn.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                bool active = _workingDays[dayIndex];
                var rect = new Rectangle(1, 1, circleBtn.Width - 3, circleBtn.Height - 3);
                using var bgBrush = new SolidBrush(active ? AppTheme.Colors.Primary : AppTheme.Colors.SurfaceOffDay);
                using var fgBrush = new SolidBrush(active ? AppTheme.Colors.AccentChipText : AppTheme.Colors.TextMuted);
                using var font = AppTheme.Typography.CreateFont(11f, FontStyle.Bold);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                e.Graphics.FillEllipse(bgBrush, rect);
                e.Graphics.DrawString(dayLetters[dayIndex], font, fgBrush, rect, sf);
            };
            circleBtn.Click += (_, _) =>
            {
                if (_isBusy) return;
                _workingDays[dayIndex] = !_workingDays[dayIndex];
                circleBtn.Invalidate();
                ShowInlineError(_lblWorkingDaysError, null);
                FieldsChanged?.Invoke(this, EventArgs.Empty);
            };

            _dayButtons.Add(circleBtn);
            row.Controls.Add(circleBtn);
        }

        panel.Controls.Add(row, 0, 1);
        panel.Controls.Add(_lblWorkingDaysError, 0, 2);
        return panel;
    }

    private static AppTextBox CreateField(string label, string placeholder) => new()
    {
        LabelText = label,
        PlaceholderText = placeholder,
        BoxFillColor = AppTheme.Colors.SurfaceModal,
        DefaultBorderColor = AppTheme.Colors.BorderModal,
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
