using System.ComponentModel;
using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Attendance;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Modal dialog for adding a new employee record to the directory.
/// </summary>
public class AddEmployeeModal : BaseModalForm
{
    private readonly AppTextBox _txtFullName;
    private readonly AppTextBox _txtPosition;
    private readonly AppTextBox _txtEmail;
    private readonly AppTextBox _txtPhone;
    private readonly AppTextBox _txtSalary;
    private readonly FilterDropdown _cmbCompany;
    private readonly FilterDropdown _cmbEmploymentType;
    private readonly FilterDropdown _cmbStatus;
    private readonly DateTimePicker _dtpDateHired;
    private readonly FilterDropdown _cmbShift;
    private readonly Label _lblDateError;
    private readonly IReadOnlyList<(long CompanyId, string Name)> _companies;
    private readonly string? _currentCompany;
    private readonly long? _currentShiftId;
    private Dictionary<string, long> _shifts = [];
    private readonly bool[] _workingDays = [false, true, true, true, true, true, false];
    private readonly string _nextEmployeeId;

    public EmployeeRecord? CreatedEmployee { get; private set; }

    /// <summary>Null while the shifts could not be read: an employee then keeps their shift, or starts on the default.</summary>
    public long? SelectedShiftId => _shifts.TryGetValue(_cmbShift.SelectedItem, out long id) ? id : null;

    public AddEmployeeModal(
        string nextEmployeeId,
        EmployeeRecord? existingEmployee,
        IReadOnlyList<(long CompanyId, string Name)> companies,
        bool lockCompany = false,
        long? shiftId = null)
    {
        _companies = companies;
        _currentCompany = existingEmployee?.Company;
        _currentShiftId = shiftId;
        _nextEmployeeId = existingEmployee?.EmployeeId ?? nextEmployeeId;
        if (existingEmployee?.WorkingDays is { Length: 7 } days)
        {
            Array.Copy(days, _workingDays, 7);
        }

        Size = new Size(760, 840);
        MinimumSize = new Size(640, 620);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader(existingEmployee is null ? "Add Employee" : "Edit Employee", asBadge: false);

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Cancel",
            Size = new Size(110, 42)
        };
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var btnSave = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Save Employee",
            Size = new Size(150, 42),
            Margin = new Padding(12, 0, 0, 0)
        };
        btnSave.Click += (_, _) => HandleSave();

        var footer = BuildUnifiedFooter(btnCancel, btnSave);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 16, 24, 16)
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = AppTheme.Colors.SurfaceModal
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _txtFullName = CreateField("Full Name", "e.g. Juan Dela Cruz");
        _txtFullName.IsRequired = true;
        _txtFullName.MaxLength = 100;

        _txtPosition = CreateField("Position", "e.g. Operations Supervisor");
        _txtPosition.IsRequired = true;
        _txtPosition.MaxLength = 80;

        _txtEmail = CreateField("Email Address", "juan.delacruz@mct.com");
        _txtEmail.InputMode = AppInputMode.Email;
        _txtEmail.IsRequired = true;
        _txtEmail.MaxLength = 100;

        _txtPhone = CreateField("Contact Number", "209 555-0188");
        _txtPhone.InputMode = AppInputMode.Phone;
        _txtPhone.IsRequired = false;
        _txtPhone.MaxLength = 25;

        _txtSalary = CreateField("Daily rate (PHP)", "e.g. 650");
        _txtSalary.InputMode = AppInputMode.Money;
        _txtSalary.IsRequired = true;
        _txtSalary.MinValue = 0.01m;
        _txtSalary.MaxValue = PayrollConfigValidator.MaxMoneyValue;

        _cmbCompany = CreateDropdown(companies.Select(c => c.Name).ToArray());
        _cmbEmploymentType = CreateDropdown(["Regular", "Probationary", "Contractual"]);
        _cmbStatus = CreateDropdown(["Active", "Inactive"]);
        _cmbShift = CreateDropdown([ScreenLoader.LoadingText]);

        _dtpDateHired = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Font = AppTheme.Typography.Body(),
            Value = DateTime.Today,
            MaxDate = DateTime.Today,
            MinDate = new DateTime(1950, 1, 1)
        };
        _lblDateError = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Font = AppTheme.Typography.Validation(),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            Visible = false
        };
        _dtpDateHired.ValueChanged += (_, _) => _lblDateError.Visible = false;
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

        grid.Controls.Add(_txtFullName, 0, 0);
        grid.Controls.Add(_txtPosition, 1, 0);
        grid.Controls.Add(_txtEmail, 0, 1);
        grid.Controls.Add(_txtPhone, 1, 1);
        var companyWrap = WrapLabeled("Company", _cmbCompany);
        grid.Controls.Add(companyWrap, 0, 2);
        grid.SetColumnSpan(companyWrap, 2);
        grid.Controls.Add(WrapLabeled("Employment Type", _cmbEmploymentType), 0, 3);
        grid.Controls.Add(WrapLabeled("Status", _cmbStatus), 1, 3);
        grid.Controls.Add(WrapLabeled("Shift", _cmbShift), 0, 4);
        grid.Controls.Add(_txtSalary, 1, 4);
        var dateField = WrapLabeled("Date Hired", dateWrap);
        dateField.Controls.Add(_lblDateError);
        dateField.Controls.SetChildIndex(_lblDateError, 0);
        grid.Controls.Add(dateField, 0, 5);

        var workingDaysSection = BuildWorkingDaysSection();
        grid.Controls.Add(workingDaysSection, 0, 6);
        grid.SetColumnSpan(workingDaysSection, 2);

        body.Controls.Add(grid);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        if (existingEmployee is not null)
        {
            _txtFullName.Text = existingEmployee.FullName;
            _txtPosition.Text = existingEmployee.Position;
            _txtEmail.Text = existingEmployee.Email;
            _txtPhone.Text = existingEmployee.Phone;
            _txtSalary.Text = existingEmployee.BasicSalary.ToString("0.##");
            _cmbCompany.SelectedItem = existingEmployee.Company;
            _cmbEmploymentType.SelectedItem = existingEmployee.EmploymentType;
            _cmbStatus.SelectedItem = existingEmployee.Status;
            _dtpDateHired.Value = existingEmployee.DateHired;
        }

        if (lockCompany)
        {
            _cmbCompany.Enabled = false;
        }
        else if (AppSession.IsSupervisor && !string.IsNullOrWhiteSpace(AppSession.ActiveCompanyName))
        {
            _cmbCompany.SetItems([AppSession.ActiveCompanyName], AppSession.ActiveCompanyName);
            _cmbCompany.Enabled = false;
        }

        _cmbCompany.SelectedItemChanged += (_, _) => LoadShifts();
        LoadShifts();
    }

    /// <summary>Lists the chosen company's shifts, starting on the employee's own or the company's default.</summary>
    private void LoadShifts()
    {
        string company = _cmbCompany.SelectedItem;
        long? companyId = _companies.Where(c => c.Name == company).Select(c => (long?)c.CompanyId).FirstOrDefault();
        ShowShiftMessage(companyId is null ? "Choose a company first" : ScreenLoader.LoadingText);
        if (companyId is not { } id)
        {
            return;
        }

        ScreenLoader.Run(this, () => AppServices.LoadShiftOptionsAsync(id), result =>
        {
            if (_cmbCompany.SelectedItem != company)
            {
                return; // another company was chosen in the meantime
            }
            if (result.Data is not { Count: > 0 } options)
            {
                ShowShiftMessage("Shifts are not available");
                return;
            }

            static string Label(ShiftOption shift) => $"{shift.Name} ({shift.Times.Hours})";
            ShiftOption selected = options.FirstOrDefault(o => company == _currentCompany && o.ShiftId == _currentShiftId)
                ?? options.FirstOrDefault(o => o.IsDefault)
                ?? options[0];
            _shifts = options.ToDictionary(Label, o => o.ShiftId);
            _cmbShift.SetItems(_shifts.Keys, Label(selected));
            _cmbShift.Enabled = true;
        });
    }

    private void ShowShiftMessage(string text)
    {
        _shifts = [];
        _cmbShift.SetItems([text], text);
        _cmbShift.Enabled = false;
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

    private void HandleSave()
    {
        bool valid = _txtFullName.Validate();
        valid &= _txtPosition.Validate();
        valid &= _txtEmail.Validate();
        valid &= _txtPhone.Validate();
        valid &= _txtSalary.Validate();

        if (_dtpDateHired.Value.Date > DateTime.Today)
        {
            _lblDateError.Text = "Date Hired cannot be in the future.";
            _lblDateError.Visible = true;
            valid = false;
        }
        else
        {
            _lblDateError.Visible = false;
        }

        decimal.TryParse(_txtSalary.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal salary);

        if (!_workingDays.Contains(true))
        {
            UiKit.Warn(this, "Choose at least one working day.");
            valid = false;
        }

        if (!valid)
        {
            return;
        }

        string name = _txtFullName.Text.Trim();
        CreatedEmployee = new EmployeeRecord(
            EmployeeId: _nextEmployeeId,
            Initials: EmployeeDirectoryService.ComputeInitials(name),
            FullName: name,
            Company: _cmbCompany.SelectedItem,
            Position: _txtPosition.Text.Trim(),
            EmploymentType: _cmbEmploymentType.SelectedItem,
            Status: _cmbStatus.SelectedItem,
            DateHired: _dtpDateHired.Value.Date,
            Email: _txtEmail.Text.Trim(),
            Phone: _txtPhone.Text.Trim(),
            BasicSalary: salary,
            Allowances: 0m,
            WorkingDays: (bool[])_workingDays.Clone());

        DialogResult = DialogResult.OK;
        Close();
    }

    private Control BuildWorkingDaysSection()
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
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        panel.Controls.Add(new Label
        {
            Text = "Working Days (the other days are rest days)",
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
                _workingDays[dayIndex] = !_workingDays[dayIndex];
                circleBtn.Invalidate();
            };

            row.Controls.Add(circleBtn);
        }

        panel.Controls.Add(row, 0, 1);
        return panel;
    }
}
