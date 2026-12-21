using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services;

namespace MCT.PayrollAttendance.Forms.Modals;

/// <summary>
/// Modal dialog for selecting, previewing, and confirming biometrics attendance CSV imports.
/// </summary>
public class ImportAttendanceModal : BaseModalForm
{
    private readonly Label _lblFilePath;
    private readonly Label _lblPreviewTitle;
    private readonly Label _lblPreviewDetails;
    private readonly RadioButton _rbReplace;
    private readonly RadioButton _rbMerge;
    private readonly AppButton _btnImport;

    public AttendanceImportResult? ImportResult { get; private set; }
    public bool ReplaceExisting => _rbReplace.Checked;

    public ImportAttendanceModal()
    {
        Size = new Size(620, 480);
        BackColor = AppTheme.Colors.SurfaceModal;

        var header = BuildUnifiedHeader("Import Biometrics CSV", asBadge: true);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(28, 18, 28, 12),
            BackColor = AppTheme.Colors.SurfaceModal
        };

        var lblSubtitle = new Label
        {
            Text = "Import daily summary CSV exported from your biometrics attendance device.\nShift rule: 8:00 AM – 12:00 PM / 1:00 PM – 5:00 PM (5 min grace period).",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            Location = new Point(28, 16),
            Size = new Size(564, 42)
        };

        // File picker card
        var fileCard = new RoundedPanel
        {
            Location = new Point(28, 66),
            Size = new Size(564, 72),
            CornerRadius = 10,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderSubtle
        };

        _lblFilePath = new Label
        {
            Text = "No CSV file selected yet...",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextMuted,
            UseCompatibleTextRendering = true,
            AutoEllipsis = true,
            Location = new Point(14, 24),
            Size = new Size(276, 24)
        };

        var btnBrowse = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = 8,
            Text = "Browse CSV File...",
            Size = new Size(138, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Location = new Point(296, 18)
        };
        btnBrowse.Click += (_, _) => BrowseCsv();

        var btnTemplate = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            CornerRadius = 8,
            Text = "Template",
            Size = new Size(104, 36),
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Bold),
            Location = new Point(444, 18)
        };
        btnTemplate.Click += (_, _) => SaveTemplate();

        fileCard.Controls.Add(_lblFilePath);
        fileCard.Controls.Add(btnBrowse);
        fileCard.Controls.Add(btnTemplate);

        // Preview summary card
        var previewCard = new RoundedPanel
        {
            Location = new Point(28, 152),
            Size = new Size(564, 108),
            CornerRadius = 10,
            BackColor = AppTheme.Colors.SurfaceWhite,
            BorderColor = AppTheme.Colors.BorderSubtle
        };

        _lblPreviewTitle = new Label
        {
            Text = "Import Preview",
            Font = AppTheme.Typography.CreateFont(10.5f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(16, 14)
        };

        _lblPreviewDetails = new Label
        {
            Text = "Select a biometrics CSV file above to validate and preview the attendance records before importing.",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextSecondary,
            UseCompatibleTextRendering = true,
            Location = new Point(16, 40),
            Size = new Size(532, 56)
        };

        previewCard.Controls.Add(_lblPreviewTitle);
        previewCard.Controls.Add(_lblPreviewDetails);

        // Import mode options
        var modeLabel = new Label
        {
            Text = "Import Mode",
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            ForeColor = AppTheme.Colors.TextPrimary,
            UseCompatibleTextRendering = true,
            AutoSize = true,
            Location = new Point(28, 274)
        };

        _rbReplace = new RadioButton
        {
            Text = "Replace existing attendance records",
            Checked = true,
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextPrimary,
            AutoSize = true,
            Location = new Point(30, 300)
        };

        _rbMerge = new RadioButton
        {
            Text = "Merge / update with existing records",
            Font = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular),
            ForeColor = AppTheme.Colors.TextPrimary,
            AutoSize = true,
            Location = new Point(310, 300)
        };

        body.Controls.Add(lblSubtitle);
        body.Controls.Add(fileCard);
        body.Controls.Add(previewCard);
        body.Controls.Add(modeLabel);
        body.Controls.Add(_rbReplace);
        body.Controls.Add(_rbMerge);

        var btnCancel = new AppButton
        {
            Variant = AppButtonVariant.SecondaryOutline,
            CornerRadius = 8,
            Text = "Cancel",
            Size = new Size(124, 42),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Margin = new Padding(0, 0, 12, 0)
        };
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _btnImport = new AppButton
        {
            Variant = AppButtonVariant.CompactAction,
            CornerRadius = 8,
            Text = "Import Attendance",
            LeadingIcon = AppButtonIcon.Import,
            Size = new Size(204, 42),
            Font = AppTheme.Typography.CreateFont(10f, FontStyle.Bold),
            Enabled = false
        };
        _btnImport.Click += (_, _) =>
        {
            if (ImportResult is null || ImportResult.ImportedCount == 0)
            {
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };

        var footer = BuildUnifiedFooter(btnCancel, _btnImport);

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);
    }

    private void BrowseCsv()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select Biometrics Attendance CSV",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            var result = AttendanceCsvImportService.ImportFromFile(dialog.FileName, ShiftScheduleConfig.Standard);
            ImportResult = result;

            _lblFilePath.Text = Path.GetFileName(dialog.FileName);
            _lblFilePath.ForeColor = AppTheme.Colors.TextPrimary;

            if (result.ImportedCount == 0)
            {
                _lblPreviewTitle.Text = "No Valid Records Found";
                _lblPreviewTitle.ForeColor = AppTheme.Colors.ErrorText;
                _lblPreviewDetails.Text = result.Warnings.Count > 0
                    ? string.Join(Environment.NewLine, result.Warnings.Take(3))
                    : "The selected CSV file did not contain any valid attendance rows.";
                _btnImport.Enabled = false;
                _btnImport.Text = "Import Attendance";
                return;
            }

            int earlyCount = result.Records.Count(r => r.Status.Equals("Early", StringComparison.OrdinalIgnoreCase));
            int lateCount = result.Records.Count(r => r.Status.Equals("Late", StringComparison.OrdinalIgnoreCase));
            int absentCount = result.Records.Count(r => r.Status.Equals("Absent", StringComparison.OrdinalIgnoreCase));
            int otCount = result.Records.Count(r => r.OvertimeMinutes > 0);

            _lblPreviewTitle.Text = $"Ready to Import {result.ImportedCount} Record(s)";
            _lblPreviewTitle.ForeColor = AppTheme.Colors.StatusActiveFg;
            _lblPreviewDetails.Text =
                $"Early: {earlyCount}   ·   Late: {lateCount}   ·   Absent: {absentCount}   ·   With Overtime: {otCount}" +
                (result.SkippedCount > 0 ? $"\nSkipped {result.SkippedCount} invalid row(s)." : "\nClick \"Import Attendance\" below to apply these records.");

            _btnImport.Enabled = true;
            _btnImport.Text = $"Import {result.ImportedCount} Record{(result.ImportedCount == 1 ? "" : "s")}";
        }
        catch (Exception ex)
        {
            ImportResult = null;
            _lblPreviewTitle.Text = "Could Not Read CSV";
            _lblPreviewTitle.ForeColor = AppTheme.Colors.ErrorText;
            _lblPreviewDetails.Text = ex.Message;
            _btnImport.Enabled = false;
            _btnImport.Text = "Import Attendance";
        }
    }

    private void SaveTemplate()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Save Biometrics Attendance CSV Template",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"biometrics_attendance_template_{DateTime.Today:yyyyMMdd}.csv"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, AttendanceCsvImportService.GenerateSampleCsvTemplate());
        MessageBox.Show(this, $"Sample template saved to:\n{dialog.FileName}", "Template Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
