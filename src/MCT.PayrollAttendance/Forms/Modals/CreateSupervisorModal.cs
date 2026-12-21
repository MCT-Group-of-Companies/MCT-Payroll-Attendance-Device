using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Admin-only modal for creating a supervisor account with one or more assigned departments and module permissions.
/// </summary>
public class CreateSupervisorModal : BaseModalForm
{
    private readonly AppTextBox _txtFullName;
    private readonly AppTextBox _txtEmail;
    private readonly CheckedListBox _chkDepartments;
    private readonly CheckedListBox _chkModules;
    private readonly AppTextBox _txtPassword;
    private readonly AppTextBox _txtConfirmPassword;
    private readonly Label _lblError;

    public UserAccountRecord? CreatedAccount { get; private set; }

    public CreateSupervisorModal(string? preselectedDepartment = null)
    {
        Text = "Create Supervisor Account";
        Size = new Size(620, 680);
        Padding = new Padding(1);

        var header = BuildUnifiedHeader("Create Supervisor Account");

        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 68,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 14, 24, 14)
        };
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(AppTheme.Colors.BorderModal, 1f);
            e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            Text = "Cancel",
            Size = new Size(110, 40),
            Dock = DockStyle.Right
        };
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var btnCreate = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Create Supervisor",
            Size = new Size(170, 40),
            Dock = DockStyle.Right
        };
        btnCreate.Click += (_, _) => Save();

        var spacer = new Panel { Dock = DockStyle.Right, Width = 10, BackColor = Color.Transparent };
        footer.Controls.Add(btnCreate);
        footer.Controls.Add(spacer);
        footer.Controls.Add(btnCancel);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 16, 24, 12)
        };

        _txtFullName = new AppTextBox
        {
            LabelText = "Supervisor Full Name",
            PlaceholderText = "e.g. Bernadette Balagot",
            Dock = DockStyle.Top,
            Height = 68,
            BoxHeight = 40
        };

        _txtEmail = new AppTextBox
        {
            LabelText = "Email Address (Login Username)",
            PlaceholderText = "e.g. supervisor.ops@mct.com",
            Dock = DockStyle.Top,
            Height = 68,
            BoxHeight = 40
        };

        // Two-column checklist row: Assigned Departments (multi-select) + Allowed Modules
        var checklistsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 166,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceModal,
            Margin = new Padding(0, 4, 0, 8)
        };
        checklistsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        checklistsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        checklistsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _chkDepartments = CreateChecklist();
        var departments = AdminStore.Shared.GetDepartmentNames();
        foreach (string dept in departments)
        {
            bool check = !string.IsNullOrWhiteSpace(preselectedDepartment)
                ? dept.Equals(preselectedDepartment, StringComparison.OrdinalIgnoreCase)
                : _chkDepartments.Items.Count == 0;
            _chkDepartments.Items.Add(dept, check);
        }

        _chkModules = CreateChecklist();
        foreach (var (_, label) in PayrollModules.All)
        {
            _chkModules.Items.Add(label, true);
        }

        checklistsRow.Controls.Add(WrapChecklist("Assigned Departments (1 or more)", _chkDepartments, new Padding(0, 0, 8, 0)), 0, 0);
        checklistsRow.Controls.Add(WrapChecklist("Allowed System Access", _chkModules, new Padding(8, 0, 0, 0)), 1, 0);

        _txtPassword = new AppTextBox
        {
            LabelText = "Password (min. 6 characters)",
            PlaceholderText = "Enter temporary password",
            UseSystemPasswordChar = true,
            ShowPasswordToggle = true,
            Dock = DockStyle.Top,
            Height = 68,
            BoxHeight = 40
        };

        _txtConfirmPassword = new AppTextBox
        {
            LabelText = "Confirm Password",
            PlaceholderText = "Re-enter password",
            UseSystemPasswordChar = true,
            ShowPasswordToggle = true,
            Dock = DockStyle.Top,
            Height = 68,
            BoxHeight = 40
        };

        _lblError = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            Text = string.Empty
        };

        body.Controls.Add(_lblError);
        body.Controls.Add(_txtConfirmPassword);
        body.Controls.Add(_txtPassword);
        body.Controls.Add(checklistsRow);
        body.Controls.Add(_txtEmail);
        body.Controls.Add(_txtFullName);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = btnCreate;
    }

    private static CheckedListBox CreateChecklist() => new()
    {
        Dock = DockStyle.Fill,
        BorderStyle = BorderStyle.None,
        CheckOnClick = true,
        Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
        BackColor = AppTheme.Colors.SurfaceModal,
        ForeColor = AppTheme.Colors.TextDark
    };

    private static Panel WrapChecklist(string label, CheckedListBox list, Padding margin)
    {
        var host = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = margin
        };
        var lbl = new Label
        {
            Text = label,
            Dock = DockStyle.Top,
            Height = 22,
            Font = AppTheme.Typography.Label(),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true
        };
        var box = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            CornerRadius = AppTheme.Radii.InputLarge,
            BackColor = AppTheme.Colors.SurfaceModal,
            BorderColor = AppTheme.Colors.BorderModal,
            BorderThickness = 1f,
            Padding = new Padding(8, 6, 8, 6)
        };
        box.Controls.Add(list);
        host.Controls.Add(box);
        host.Controls.Add(lbl);
        return host;
    }

    private void Save()
    {
        _lblError.Text = string.Empty;
        bool valid = true;

        if (string.IsNullOrWhiteSpace(_txtFullName.Text))
        {
            _txtFullName.ErrorMessage = "Full name is required.";
            _txtFullName.Height = 84;
            valid = false;
        }
        else
        {
            _txtFullName.ErrorMessage = string.Empty;
            _txtFullName.Height = 68;
        }

        if (string.IsNullOrWhiteSpace(_txtEmail.Text) || !_txtEmail.Text.Contains('@'))
        {
            _txtEmail.ErrorMessage = "Valid email address is required.";
            _txtEmail.Height = 84;
            valid = false;
        }
        else
        {
            _txtEmail.ErrorMessage = string.Empty;
            _txtEmail.Height = 68;
        }

        if (string.IsNullOrWhiteSpace(_txtPassword.Text) || _txtPassword.Text.Length < 6)
        {
            _txtPassword.ErrorMessage = "Password must be at least 6 characters.";
            _txtPassword.Height = 84;
            valid = false;
        }
        else
        {
            _txtPassword.ErrorMessage = string.Empty;
            _txtPassword.Height = 68;
        }

        if (_txtConfirmPassword.Text != _txtPassword.Text)
        {
            _txtConfirmPassword.ErrorMessage = "Passwords do not match.";
            _txtConfirmPassword.Height = 84;
            valid = false;
        }
        else
        {
            _txtConfirmPassword.ErrorMessage = string.Empty;
            _txtConfirmPassword.Height = 68;
        }

        var selectedDepts = _chkDepartments.CheckedItems.Cast<string>().ToList();
        var selectedModules = new List<string>();
        foreach (int idx in _chkModules.CheckedIndices)
        {
            if (idx >= 0 && idx < PayrollModules.All.Length)
            {
                selectedModules.Add(PayrollModules.All[idx].Key);
            }
        }

        if (selectedDepts.Count == 0)
        {
            _lblError.Text = "Select at least one department for this supervisor.";
            valid = false;
        }
        else if (selectedModules.Count == 0)
        {
            _lblError.Text = "Select at least one payroll module this supervisor can access.";
            valid = false;
        }

        if (!valid)
        {
            return;
        }

        try
        {
            CreatedAccount = AdminStore.Shared.CreateSupervisorAccount(
                SessionContext.CurrentUser,
                _txtFullName.Text,
                _txtEmail.Text,
                _txtPassword.Text,
                selectedDepts,
                selectedModules);

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _lblError.Text = ex.Message;
        }
    }
}
