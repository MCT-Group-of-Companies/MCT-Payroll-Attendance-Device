using Microsoft.EntityFrameworkCore;
using Npgsql;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Forms.Validation;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Admin;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Modal for creating or renaming a Company in PostgreSQL with inline validation and async submit feedback.
/// </summary>
public sealed class CompanyEditorModal : BaseModalForm
{
    private readonly Func<string, bool, Task<ServiceResult<CompanyDto>>>? _onSubmitAsync;
    private readonly TextBox _txtName;
    private readonly CheckBox _chkActive;
    private readonly Panel _errorBanner;
    private readonly Label _lblErrorBanner;
    private readonly Label _lblFieldError;
    private readonly AppButton _btnCancel;
    private readonly AppButton _btnPrimary;
    private readonly string _primaryText;
    private bool _isSubmitting;

    public string CompanyNameValue => _txtName.Text.Trim();
    public bool IsActiveValue => _chkActive.Checked;
    public ServiceResult<CompanyDto>? LastResult { get; private set; }

    public CompanyEditorModal(
        CompanyDto? existing = null,
        Func<string, bool, Task<ServiceResult<CompanyDto>>>? onSubmitAsync = null)
    {
        _onSubmitAsync = onSubmitAsync;
        bool isEdit = existing is not null;
        _primaryText = isEdit ? "Save Changes" : "Create Company";

        Size = new Size(490, isEdit ? 330 : 364);
        MinimumSize = new Size(460, isEdit ? 310 : 340);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader(isEdit ? "Edit Company" : "Create Company", asBadge: false);

        _btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = "Cancel",
            Size = new Size(104, 40),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold)
        };
        _btnCancel.Click += (_, _) =>
        {
            if (_isSubmitting) return;
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _btnPrimary = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = AppTheme.Radii.InputLarge,
            Text = _primaryText,
            Size = new Size(156, 40),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(10, 0, 0, 0)
        };
        _btnPrimary.Click += async (_, _) => await SubmitAsync();

        var footer = BuildUnifiedFooter(_btnCancel, _btnPrimary);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Colors.SurfaceModal,
            Padding = new Padding(24, 14, 24, 12)
        };

        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 5,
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
            MaximumSize = new Size(416, 0),
            Font = AppTheme.Typography.CreateFont(9.2f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.ErrorText,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };
        _errorBanner.Controls.Add(_lblErrorBanner);

        var lblName = new Label
        {
            Text = "Company Name *",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextDark,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 6)
        };

        _txtName = new TextBox
        {
            Dock = DockStyle.Top,
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Regular),
            Text = existing?.CompanyName ?? string.Empty
        };
        _txtName.TextChanged += (_, _) => ClearErrors();

        _lblFieldError = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(430, 0),
            Font = AppTheme.Typography.CreateFont(8.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.ErrorText,
            Margin = new Padding(0, 4, 0, 0),
            Visible = false,
            UseCompatibleTextRendering = true,
            UseMnemonic = false
        };

        _chkActive = new CheckBox
        {
            Text = "Company is active",
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextDark,
            AutoSize = true,
            Checked = existing?.IsActive ?? true,
            Visible = !isEdit,
            Margin = new Padding(0, 12, 0, 0)
        };

        stack.Controls.Add(_errorBanner, 0, 0);
        stack.Controls.Add(lblName, 0, 1);
        stack.Controls.Add(_txtName, 0, 2);
        stack.Controls.Add(_lblFieldError, 0, 3);
        stack.Controls.Add(_chkActive, 0, 4);

        body.Controls.Add(stack);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = _btnPrimary;
        CancelButton = _btnCancel;
    }

    private async Task SubmitAsync()
    {
        if (_isSubmitting) return;

        ClearErrors();
        string rawInput = _txtName.Text;
        string? validationError = CompanyFormValidator.ValidateCompanyName(rawInput);
        if (validationError is not null)
        {
            ShowFieldError(validationError);
            _txtName.Focus();
            return;
        }

        if (_onSubmitAsync is null)
        {
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        SetBusy(true);
        try
        {
            ServiceResult<CompanyDto> result = await _onSubmitAsync(rawInput, _chkActive.Checked);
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
                ? "Unable to save company changes."
                : result.Message);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or DbUpdateException)
        {
            ShowBannerError("A temporary database error occurred. Please try again.");
        }
        catch (Exception)
        {
            ShowBannerError("Unable to save company changes right now. Please try again.");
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
        _txtName.Enabled = !busy;
        _chkActive.Enabled = !busy;
        _btnCancel.Enabled = !busy;
        _btnPrimary.Enabled = !busy;
        _btnPrimary.Text = busy ? "Saving..." : _primaryText;
    }

    private void ShowFieldError(string message)
    {
        _lblFieldError.Text = message;
        _lblFieldError.Visible = true;
    }

    private void ShowBannerError(string message)
    {
        _lblErrorBanner.Text = message;
        _errorBanner.Visible = true;
    }

    private void ClearErrors()
    {
        _lblFieldError.Visible = false;
        _lblFieldError.Text = string.Empty;
        _errorBanner.Visible = false;
        _lblErrorBanner.Text = string.Empty;
    }
}
