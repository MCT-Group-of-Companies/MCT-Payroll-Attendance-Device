using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Admin-only modal to configure an existing supervisor's assigned departments (1 or more) and accessible modules.
/// </summary>
public class ConfigureSupervisorModal : BaseModalForm
{
    private readonly UserAccountRecord _supervisor;
    private readonly CheckedListBox _chkDepartments;
    private readonly CheckedListBox _chkModules;
    private readonly Label _lblError;

    public UserAccountRecord? UpdatedAccount { get; private set; }

    public ConfigureSupervisorModal(UserAccountRecord supervisor)
    {
        _supervisor = supervisor;

        Text = "Configure Supervisor Access";
        Size = new Size(580, 460);
        Padding = new Padding(1);

        var header = BuildUnifiedHeader("Configure Supervisor Access");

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

        var btnSave = new AppButton
        {
            Variant = AppButtonVariant.PrimaryStandard,
            Text = "Save Configuration",
            Size = new Size(176, 40),
            Dock = DockStyle.Right
        };
        btnSave.Click += (_, _) => Save();

        var spacer = new Panel { Dock = DockStyle.Right, Width = 10, BackColor = Color.Transparent };
        footer.Controls.Add(btnSave);
        footer.Controls.Add(spacer);
        footer.Controls.Add(btnCancel);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 16, 24, 12)
        };

        var lblSupervisorInfo = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            UseCompatibleTextRendering = true,
            Text = $"{supervisor.FullName}  ({supervisor.Email})"
        };

        var checklistsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(0, 6, 0, 6)
        };
        checklistsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        checklistsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        checklistsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _chkDepartments = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            CheckOnClick = true,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            BackColor = AppTheme.Colors.SurfaceModal,
            ForeColor = AppTheme.Colors.TextDark
        };
        foreach (string dept in AdminStore.Shared.GetDepartmentNames())
        {
            bool isAssigned = supervisor.Departments.Any(d => d.Equals(dept, StringComparison.OrdinalIgnoreCase));
            _chkDepartments.Items.Add(dept, isAssigned);
        }

        _chkModules = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            CheckOnClick = true,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            BackColor = AppTheme.Colors.SurfaceModal,
            ForeColor = AppTheme.Colors.TextDark
        };
        foreach (var (key, label) in PayrollModules.All)
        {
            bool isAllowed = supervisor.AllowedModules.Any(m => m.Equals(key, StringComparison.OrdinalIgnoreCase));
            _chkModules.Items.Add(label, isAllowed);
        }

        checklistsRow.Controls.Add(WrapChecklist("Assigned Departments (1 or more)", _chkDepartments, new Padding(0, 0, 8, 0)), 0, 0);
        checklistsRow.Controls.Add(WrapChecklist("Allowed System Access", _chkModules, new Padding(8, 0, 0, 0)), 1, 0);

        _lblError = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 24,
            Font = AppTheme.Typography.CreateFont(9f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            Text = string.Empty
        };

        body.Controls.Add(checklistsRow);
        body.Controls.Add(_lblError);
        body.Controls.Add(lblSupervisorInfo);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = btnSave;
    }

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

        var selectedDepts = _chkDepartments.CheckedItems.Cast<string>().ToList();
        if (selectedDepts.Count == 0)
        {
            _lblError.Text = "Select at least one department for this supervisor.";
            return;
        }

        var selectedModules = new List<string>();
        foreach (int idx in _chkModules.CheckedIndices)
        {
            if (idx >= 0 && idx < PayrollModules.All.Length)
            {
                selectedModules.Add(PayrollModules.All[idx].Key);
            }
        }

        if (selectedModules.Count == 0)
        {
            _lblError.Text = "Select at least one payroll module this supervisor can access.";
            return;
        }

        try
        {
            UpdatedAccount = AdminStore.Shared.UpdateSupervisorAccess(
                SessionContext.CurrentUser,
                _supervisor.AccountId,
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
