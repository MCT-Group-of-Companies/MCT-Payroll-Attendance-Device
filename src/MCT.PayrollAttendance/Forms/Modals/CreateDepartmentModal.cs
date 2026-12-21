using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Admin-only modal for creating a new company department.
/// </summary>
public class CreateDepartmentModal : BaseModalForm
{
    private readonly AppTextBox _txtName;
    private readonly AppTextBox _txtDescription;
    private readonly Label _lblError;

    public DepartmentRecord? CreatedDepartment { get; private set; }

    public CreateDepartmentModal()
    {
        Text = "Create Department";
        Size = new Size(520, 390);
        Padding = new Padding(1);

        var header = BuildUnifiedHeader("Create Department");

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
            Text = "Create Department",
            Size = new Size(170, 40),
            Dock = DockStyle.Right,
            Margin = new Padding(0, 0, 10, 0)
        };
        btnCreate.Click += (_, _) => Save();

        var spacer = new Panel { Dock = DockStyle.Right, Width = 10, BackColor = Color.Transparent };
        footer.Controls.Add(btnCreate);
        footer.Controls.Add(spacer);
        footer.Controls.Add(btnCancel);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 18, 24, 12)
        };

        _txtName = new AppTextBox
        {
            LabelText = "Department Name",
            PlaceholderText = "e.g. Engineering, Marketing, Security",
            Dock = DockStyle.Top,
            Height = 68,
            BoxHeight = 40,
            Margin = new Padding(0, 0, 0, 12)
        };

        _txtDescription = new AppTextBox
        {
            LabelText = "Description (Optional)",
            PlaceholderText = "Brief summary of department responsibilities",
            Dock = DockStyle.Top,
            Height = 68,
            BoxHeight = 40,
            Margin = new Padding(0, 12, 0, 8)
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
        body.Controls.Add(_txtDescription);
        body.Controls.Add(_txtName);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = btnCreate;
    }

    private void Save()
    {
        _lblError.Text = string.Empty;
        string name = _txtName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            _txtName.ErrorMessage = "Department name is required.";
            _txtName.Height = 84;
            return;
        }

        _txtName.ErrorMessage = string.Empty;
        _txtName.Height = 68;

        try
        {
            CreatedDepartment = AdminStore.Shared.CreateDepartment(
                SessionContext.CurrentUser,
                name,
                _txtDescription.Text);

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _lblError.Text = ex.Message;
        }
    }
}
