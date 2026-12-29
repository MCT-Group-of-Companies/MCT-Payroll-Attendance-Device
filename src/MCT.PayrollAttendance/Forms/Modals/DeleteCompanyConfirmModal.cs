using Microsoft.EntityFrameworkCore;
using Npgsql;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Confirmation modal for permanently deleting a company, requiring exact ordinal company name entry.
/// </summary>
public sealed class DeleteCompanyConfirmModal : BaseModalForm
{
    private readonly CompanyDto _company;
    private readonly Func<Task<ServiceResult<DeleteCompanyResult>>> _onConfirmDeleteAsync;
    private readonly AppTextBox _txtConfirmName;
    private readonly Panel _errorBanner;
    private readonly Label _lblErrorBanner;
    private readonly AppButton _btnCancel;
    private readonly AppButton _btnDelete;
    private bool _isSubmitting;

    public ServiceResult<DeleteCompanyResult>? LastResult { get; private set; }

    public DeleteCompanyConfirmModal(
        CompanyDto company,
        Func<Task<ServiceResult<DeleteCompanyResult>>> onConfirmDeleteAsync)
    {
        _company = company ?? throw new ArgumentNullException(nameof(company));
        _onConfirmDeleteAsync = onConfirmDeleteAsync ?? throw new ArgumentNullException(nameof(onConfirmDeleteAsync));

        Size = new Size(640, 430);
        MinimumSize = new Size(600, 400);
        ApplyModalSize(ModalSize.Medium);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader("Permanently Delete Company", asBadge: false);

        _btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Cancel",
            Size = new Size(108, 42),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
        };
        _btnCancel.Click += (_, _) =>
        {
            if (_isSubmitting) return;
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _btnDelete = new AppButton
        {
            Variant = AppButtonVariant.Danger,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Delete Permanently",
            Size = new Size(176, 42),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(10, 0, 0, 0),
            Enabled = false
        };
        _btnDelete.Click += async (_, _) => await ConfirmDeleteAsync();

        var footer = BuildUnifiedFooter(_btnCancel, _btnDelete);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(32, 22, 32, 12)
        };

        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = AppTheme.Colors.SurfaceModal
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _errorBanner = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            MinimumSize = new Size(0, 36),
            BackColor = Color.FromArgb(254, 242, 242),
            Padding = new Padding(12, 8, 12, 8),
            Margin = new Padding(0, 0, 0, 10),
            Visible = false
        };
        _lblErrorBanner = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            MaximumSize = new Size(556, 0),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        _errorBanner.Controls.Add(_lblErrorBanner);

        var lblWarning = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(570, 0),
            Text = $"Permanently delete '{company.CompanyName}'? All payroll and attendance records for this company will be permanently deleted, employees will be marked INACTIVE, and supervisors with no remaining active companies will be inactivated and logged out.",
            Font = AppTheme.Typography.CreateFont(11f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextPrimary,
            Margin = new Padding(0, 0, 0, 20),
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };

        var lblPrompt = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(570, 0),
            Text = $"Type '{company.CompanyName}' to confirm permanent deletion:",
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            Margin = new Padding(0, 0, 0, 8),
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };

        _txtConfirmName = new AppTextBox
        {
            ShowLabel = false,
            PlaceholderText = company.CompanyName,
            BoxFillColor = AppTheme.Colors.SurfaceWhite,
            DefaultBorderColor = AppTheme.Colors.BorderInput,
            CornerRadius = AppTheme.Radii.InputLarge,
            Dock = DockStyle.Top,
            Height = 46,
            Margin = new Padding(0, 0, 0, 8)
        };
        _txtConfirmName.TextChanged += (_, _) =>
        {
            ClearBannerError();
            UpdateDeleteButtonState();
        };

        stack.Controls.Add(_errorBanner, 0, 0);
        stack.Controls.Add(lblWarning, 0, 1);
        stack.Controls.Add(lblPrompt, 0, 2);
        stack.Controls.Add(_txtConfirmName, 0, 3);

        body.Controls.Add(stack);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        CancelButton = _btnCancel;
    }

    private void UpdateDeleteButtonState()
    {
        if (_isSubmitting) return;
        _btnDelete.Enabled = string.Equals(_txtConfirmName.Text, _company.CompanyName, StringComparison.Ordinal);
    }

    private async Task ConfirmDeleteAsync()
    {
        if (_isSubmitting) return;
        if (!string.Equals(_txtConfirmName.Text, _company.CompanyName, StringComparison.Ordinal))
        {
            return;
        }

        ClearBannerError();
        SetBusy(true);
        try
        {
            ServiceResult<DeleteCompanyResult> result = await _onConfirmDeleteAsync();
            LastResult = result;

            if (result.IsSuccess)
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (result.ErrorCode == ServiceErrorCode.SessionInvalidated
                || result.ErrorCode == ServiceErrorCode.Forbidden
                || result.ErrorCode == ServiceErrorCode.CompanyRevoked)
            {
                DialogResult = DialogResult.Abort;
                Close();
                return;
            }

            ShowBannerError(string.IsNullOrWhiteSpace(result.Message)
                ? "Unable to delete company."
                : result.Message);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or DbUpdateException)
        {
            ShowBannerError("A temporary database error occurred. Please try again.");
        }
        catch (Exception)
        {
            ShowBannerError("Unable to delete company right now. Please try again.");
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }
    }

    private void SetBusy(bool busy)
    {
        _isSubmitting = busy;
        _txtConfirmName.Enabled = !busy;
        _btnCancel.Enabled = !busy;
        _btnDelete.Text = busy ? "Deleting..." : "Delete Permanently";
        _btnDelete.Enabled = !busy && string.Equals(_txtConfirmName.Text, _company.CompanyName, StringComparison.Ordinal);
    }

    private void ShowBannerError(string message)
    {
        _lblErrorBanner.Text = message;
        _errorBanner.Visible = true;
    }

    private void ClearBannerError()
    {
        _errorBanner.Visible = false;
        _lblErrorBanner.Text = string.Empty;
    }
}
