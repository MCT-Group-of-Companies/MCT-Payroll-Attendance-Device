using System.ComponentModel;
using System.Drawing.Drawing2D;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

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
    private readonly CheckBox _chkSss;
    private readonly CheckBox _chkPhilHealth;
    private readonly CheckBox _chkPagIbig;
    private readonly AppTextBox _txtSssAmount;
    private readonly AppTextBox _txtPhilHealthAmount;
    private readonly AppTextBox _txtPagIbigAmount;
    private readonly bool[] _workingDays = [false, true, true, true, true, true, false];
    private readonly string _nextEmployeeId;
    private readonly EmployeeRecord? _existingEmployee;

    public EmployeeRecord? CreatedEmployee { get; private set; }

    public AddEmployeeModal(
        string nextEmployeeId,
        EmployeeRecord? existingEmployee = null,
        IReadOnlyList<string>? availableCompanies = null,
        bool lockCompany = false)
    {
        _nextEmployeeId = existingEmployee?.EmployeeId ?? nextEmployeeId;
        _existingEmployee = existingEmployee;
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
        _txtPosition = CreateField("Position", "e.g. Operations Supervisor");
        _txtEmail = CreateField("Email Address", "juan.delacruz@mct.com");
        _txtPhone = CreateField("Contact Number", "209 555-0188");
        _txtSalary = CreateField("Basic Salary (PHP)", "25000");

        string[] companies = availableCompanies is { Count: > 0 }
            ? availableCompanies.ToArray()
            : [];
        _cmbCompany = CreateDropdown(companies);
        _cmbEmploymentType = CreateDropdown(["Regular", "Probationary", "Contractual"]);
        _cmbStatus = CreateDropdown(["Active", "Inactive"]);

        _dtpDateHired = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Font = AppTheme.Typography.Body(),
            Value = DateTime.Today
        };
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
        grid.Controls.Add(_txtSalary, 0, 4);
        grid.Controls.Add(WrapLabeled("Date Hired", dateWrap), 1, 4);

        var workingDaysSection = BuildWorkingDaysSection();
        grid.Controls.Add(workingDaysSection, 0, 5);
        grid.SetColumnSpan(workingDaysSection, 2);

        _chkSss = CreateBenefitCheckBox("SSS", true);
        _chkPhilHealth = CreateBenefitCheckBox("PhilHealth", true);
        _chkPagIbig = CreateBenefitCheckBox("Pag-IBIG", true);
        _txtSssAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "e.g. 1125");
        _txtPhilHealthAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "e.g. 625");
        _txtPagIbigAmount = CreateBenefitAmountBox("Monthly Amount (PHP)", "e.g. 200");
        WireBenefitToggle(_chkSss, _txtSssAmount, () => ParseSalaryOrDefault() * 0.045m);
        WireBenefitToggle(_chkPhilHealth, _txtPhilHealthAmount, () => ParseSalaryOrDefault() * 0.025m);
        WireBenefitToggle(_chkPagIbig, _txtPagIbigAmount, () => 200m);
        var benefitsSection = BuildBenefitsSection();
        grid.Controls.Add(benefitsSection, 0, 6);
        grid.SetColumnSpan(benefitsSection, 2);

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
            _txtSalary.Text = existingEmployee.BasicSalary.ToString("0");
            _cmbCompany.SelectedItem = existingEmployee.Company;
            _cmbEmploymentType.SelectedItem = existingEmployee.EmploymentType;
            _cmbStatus.SelectedItem = existingEmployee.Status;
            _dtpDateHired.Value = existingEmployee.DateHired;
            _chkSss.Checked = existingEmployee.HasSss;
            _chkPhilHealth.Checked = existingEmployee.HasPhilHealth;
            _chkPagIbig.Checked = existingEmployee.HasPagIbig;
            _txtSssAmount.Text = (existingEmployee.SssAmount ?? 0m).ToString("0.##");
            _txtPhilHealthAmount.Text = (existingEmployee.PhilHealthAmount ?? 0m).ToString("0.##");
            _txtPagIbigAmount.Text = (existingEmployee.PagIbigAmount ?? 0m).ToString("0.##");
            _txtSssAmount.Enabled = existingEmployee.HasSss;
            _txtPhilHealthAmount.Enabled = existingEmployee.HasPhilHealth;
            _txtPagIbigAmount.Enabled = existingEmployee.HasPagIbig;
        }
        else
        {
            _txtSssAmount.Text = Math.Round(25000m * 0.045m, 2).ToString("0.##");
            _txtPhilHealthAmount.Text = Math.Round(25000m * 0.025m, 2).ToString("0.##");
            _txtPagIbigAmount.Text = "200";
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
        bool valid = true;
        if (string.IsNullOrWhiteSpace(_txtFullName.Text))
        {
            _txtFullName.ErrorMessage = "Full Name is required.";
            valid = false;
        }
        else
        {
            _txtFullName.ErrorMessage = string.Empty;
        }

        if (string.IsNullOrWhiteSpace(_txtPosition.Text))
        {
            _txtPosition.ErrorMessage = "Position is required.";
            valid = false;
        }
        else
        {
            _txtPosition.ErrorMessage = string.Empty;
        }

        if (string.IsNullOrWhiteSpace(_txtEmail.Text) || !_txtEmail.Text.Contains('@'))
        {
            _txtEmail.ErrorMessage = "Valid email is required.";
            valid = false;
        }
        else
        {
            _txtEmail.ErrorMessage = string.Empty;
        }

        if (!decimal.TryParse(_txtSalary.Text.Trim(), out decimal salary) || salary <= 0)
        {
            _txtSalary.ErrorMessage = "Enter a valid positive salary.";
            valid = false;
        }
        else
        {
            _txtSalary.ErrorMessage = string.Empty;
        }

        decimal sssAmt = 0m;
        if (_chkSss.Checked && (!decimal.TryParse(_txtSssAmount.Text.Trim(), out sssAmt) || sssAmt < 0))
        {
            _txtSssAmount.ErrorMessage = "Enter >= 0";
            valid = false;
        }
        else
        {
            _txtSssAmount.ErrorMessage = string.Empty;
        }

        decimal phAmt = 0m;
        if (_chkPhilHealth.Checked && (!decimal.TryParse(_txtPhilHealthAmount.Text.Trim(), out phAmt) || phAmt < 0))
        {
            _txtPhilHealthAmount.ErrorMessage = "Enter >= 0";
            valid = false;
        }
        else
        {
            _txtPhilHealthAmount.ErrorMessage = string.Empty;
        }

        decimal piAmt = 0m;
        if (_chkPagIbig.Checked && (!decimal.TryParse(_txtPagIbigAmount.Text.Trim(), out piAmt) || piAmt < 0))
        {
            _txtPagIbigAmount.ErrorMessage = "Enter >= 0";
            valid = false;
        }
        else
        {
            _txtPagIbigAmount.ErrorMessage = string.Empty;
        }

        if (!valid)
        {
            return;
        }

        string name = _txtFullName.Text.Trim();
        CreatedEmployee = new EmployeeRecord(
            EmployeeId: _nextEmployeeId,
            Initials: ComputeInitials(name),
            FullName: name,
            Company: _cmbCompany.SelectedItem,
            Position: _txtPosition.Text.Trim(),
            EmploymentType: _cmbEmploymentType.SelectedItem,
            Status: _cmbStatus.SelectedItem,
            DateHired: _dtpDateHired.Value.Date,
            Email: _txtEmail.Text.Trim(),
            Phone: string.IsNullOrWhiteSpace(_txtPhone.Text) ? "209 555-0100" : _txtPhone.Text.Trim(),
            BasicSalary: salary,
            Allowances: _existingEmployee?.Allowances ?? 3000m,
            WorkingDays: (bool[])_workingDays.Clone(),
            HasSss: _chkSss.Checked,
            HasPhilHealth: _chkPhilHealth.Checked,
            HasPagIbig: _chkPagIbig.Checked,
            SssAmount: _chkSss.Checked ? Math.Round(sssAmt, 2) : 0m,
            PhilHealthAmount: _chkPhilHealth.Checked ? Math.Round(phAmt, 2) : 0m,
            PagIbigAmount: _chkPagIbig.Checked ? Math.Round(piAmt, 2) : 0m);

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
                _workingDays[dayIndex] = !_workingDays[dayIndex];
                circleBtn.Invalidate();
            };

            row.Controls.Add(circleBtn);
        }

        panel.Controls.Add(row, 0, 1);
        return panel;
    }

    private decimal ParseSalaryOrDefault() =>
        decimal.TryParse(_txtSalary.Text.Trim(), out decimal s) && s > 0 ? s : 25000m;

    private static AppTextBox CreateBenefitAmountBox(string label, string placeholder) => new()
    {
        LabelText = label,
        PlaceholderText = placeholder,
        BoxFillColor = AppTheme.Colors.SurfaceWhite,
        DefaultBorderColor = AppTheme.Colors.BorderModal,
        CornerRadius = AppTheme.Radii.InputLarge,
        Dock = DockStyle.Top,
        Height = 72,
        Margin = new Padding(0, 2, 0, 0)
    };

    private static void WireBenefitToggle(CheckBox chk, AppTextBox txt, Func<decimal> defaultProvider)
    {
        chk.CheckedChanged += (_, _) =>
        {
            txt.Enabled = chk.Checked;
            if (!chk.Checked)
            {
                txt.Text = "0";
                txt.ErrorMessage = string.Empty;
            }
            else if (string.IsNullOrWhiteSpace(txt.Text) || txt.Text.Trim() == "0")
            {
                txt.Text = Math.Round(defaultProvider(), 2).ToString("0.##");
            }
        };
    }

    private static CheckBox CreateBenefitCheckBox(string text, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        AutoSize = true,
        Font = AppTheme.Typography.BodyMedium(),
        ForeColor = AppTheme.Colors.TextDark,
        Cursor = Cursors.Hand,
        Margin = new Padding(0, 0, 0, 4),
        UseCompatibleTextRendering = true
    };

    private Control BuildBenefitsSection()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 138,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(6, 6, 6, 4),
            BackColor = Color.Transparent
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        panel.Controls.Add(new Label
        {
            Text = "Statutory Benefits (Monthly PHP Amount)",
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        }, 0, 0);

        var card = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(12, 8, 12, 8),
            Margin = new Padding(0, 4, 0, 0)
        };

        var cols = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
        cols.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        cols.Controls.Add(BuildBenefitColumn(_chkSss, _txtSssAmount, rightPad: 8), 0, 0);
        cols.Controls.Add(BuildBenefitColumn(_chkPhilHealth, _txtPhilHealthAmount, rightPad: 8), 1, 0);
        cols.Controls.Add(BuildBenefitColumn(_chkPagIbig, _txtPagIbigAmount, rightPad: 0), 2, 0);

        card.Controls.Add(cols);
        panel.Controls.Add(card, 0, 1);
        return panel;
    }

    private static Control BuildBenefitColumn(CheckBox chk, AppTextBox txt, int rightPad)
    {
        var col = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 0, rightPad, 0)
        };
        txt.Dock = DockStyle.Top;
        chk.Dock = DockStyle.Top;
        col.Controls.Add(txt);
        col.Controls.Add(chk);
        return col;
    }

    private static string ComputeInitials(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "EM";
        }

        string[] parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            return parts[0].Length >= 2 ? parts[0][..2].ToUpperInvariant() : parts[0].ToUpperInvariant();
        }

        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }
}
