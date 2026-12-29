using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Forms.Pages;

/// <summary>Download and print for every payslip screen: asks where, then lets the payslip service check and record it. One at a time.</summary>
public sealed class PayslipActions(Control owner)
{
    public bool IsBusy { get; private set; }

    /// <summary>Buttons that start a download or print must be off while one is running.</summary>
    public event Action? BusyChanged;

    public Task DownloadAsync(Payslip slip) => RunAsync(() =>
    {
        string? path = AskPath("PDF Document (*.pdf)|*.pdf|CSV Spreadsheet (*.csv)|*.csv", PayslipDocumentService.SafeFileName(slip.Id));
        if (path is null)
        {
            return Task.CompletedTask;
        }
        return Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase)
            ? SaveAsync([slip], PayslipFormats.Csv, slips => PayslipDocumentService.SaveTextAsync(PayslipDocumentService.BuildPayslipCsv(slips[0]), path))
            : SaveAsync([slip], PayslipFormats.Pdf, slips => PayslipDocumentService.SavePdfAsync(slips, path));
    });

    /// <summary>Several payslips of one cutoff in one PDF.</summary>
    public Task DownloadAllAsync(IReadOnlyList<Payslip> shown) => RunAsync(() =>
        AskPath("PDF Document (*.pdf)|*.pdf", PayslipDocumentService.BatchName(shown)) is { } path
            ? SaveAsync(shown, PayslipFormats.Pdf, slips => PayslipDocumentService.SavePdfAsync(slips, path))
            : Task.CompletedTask);

    public Task ExportSummaryAsync(IReadOnlyList<Payslip> shown) => RunAsync(() =>
        AskPath("CSV files (*.csv)|*.csv", $"MCT_Payslips_{shown[0].Period.Code}.csv") is { } path
            ? SaveAsync(shown, PayslipFormats.SummaryCsv, slips => PayslipDocumentService.SaveTextAsync(PayslipDocumentService.BuildSummaryCsv(slips), path))
            : Task.CompletedTask);

    public Task PrintAsync(IReadOnlyList<Payslip> shown) => RunAsync(async () =>
    {
        using var dialog = new PrintDialog
        {
            AllowSomePages = false,
            AllowSelection = false,
            AllowCurrentPage = false,
            UseEXDialog = true
        };
        if (dialog.ShowDialog(owner.FindForm()) == DialogResult.OK)
        {
            await ProduceAsync(shown, PayslipOutputKind.Print, PayslipFormats.Printer, slips => PayslipDocumentService.PrintAsync(slips, dialog.PrinterSettings));
        }
    });

    private string? AskPath(string filter, string fileName)
    {
        using var dialog = new SaveFileDialog { Filter = filter, FileName = fileName };
        return dialog.ShowDialog(owner.FindForm()) == DialogResult.OK ? dialog.FileName : null;
    }

    private async Task SaveAsync(IReadOnlyList<Payslip> shown, string format, Func<IReadOnlyList<Payslip>, Task> save)
    {
        if (await ProduceAsync(shown, PayslipOutputKind.Download, format, save) && !owner.IsDisposed)
        {
            UiKit.Info(owner, "The file was saved.", "Export Complete");
        }
    }

    private async Task<bool> ProduceAsync(
        IReadOnlyList<Payslip> shown, PayslipOutputKind kind, string format, Func<IReadOnlyList<Payslip>, Task> produce)
    {
        var result = await AppServices.ForActiveCompanyAsync((token, company) =>
            PayslipDocumentService.ProduceAsync(AppServices.Payslips, token, company, shown, kind, format, produce));
        return !AppServices.HandleAuthorizationFailure(result, owner.FindForm());
    }

    private async Task RunAsync(Func<Task> work)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        BusyChanged?.Invoke();
        try
        {
            await work();
        }
        finally
        {
            IsBusy = false;
            if (!owner.IsDisposed)
            {
                BusyChanged?.Invoke();
            }
        }
    }
}
