using System.Drawing.Printing;
using System.Text;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services.Payroll;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace MCT.PayrollAttendance.Services;

/// <summary>Turns payslips into files and print jobs. Amounts always come from an approved or released payroll.</summary>
public static class PayslipDocumentService
{
    /// <summary>
    /// Reads the payslips again and saves the audit entry, then runs <paramref name="produce"/> with them. When that fails, a
    /// second audit entry says so. <paramref name="shown"/> is what the page loaded.
    /// </summary>
    public static async Task<ServiceResult<bool>> ProduceAsync(
        IPayslipService payslips,
        string? sessionToken,
        long companyId,
        IReadOnlyList<Payslip> shown,
        PayslipOutputKind kind,
        string format,
        Func<IReadOnlyList<Payslip>, Task> produce)
    {
        var begun = await payslips.BeginOutputAsync(
            sessionToken, companyId, shown.Select(s => s.DetailId).ToList(), shown.FirstOrDefault()?.ApprovedAt, kind, format);
        if (!begun.IsSuccess || begun.Data is null)
        {
            return ServiceResult<bool>.Fail(begun.ErrorCode, begun.Message, begun.Authorization);
        }

        try
        {
            await produce(begun.Data.Slips);
            return ServiceResult<bool>.Ok(true, begun.Authorization);
        }
        catch (Exception ex)
        {
            string message = (kind, ex) switch
            {
                (_, OperationCanceledException) => "The print job was cancelled.",
                (PayslipOutputKind.Print, _) => $"The payslips could not be printed.\n\n{ex.Message}",
                _ => $"The file could not be saved. Close it if it is open, then try again.\n\n{ex.Message}"
            };
            if (!await TryRecordFailureAsync(payslips, sessionToken, companyId, begun.Data.AuditId, ex))
            {
                message += "\n\nThis failure could not be added to the audit log.";
            }
            return ServiceResult<bool>.Fail(ServiceErrorCode.Conflict, message, begun.Authorization);
        }
    }

    /// <summary>Only the kind of error is kept, because its text can hold a file path.</summary>
    private static async Task<bool> TryRecordFailureAsync(
        IPayslipService payslips, string? sessionToken, long companyId, long auditId, Exception error)
    {
        try
        {
            return (await payslips.RecordOutputFailedAsync(sessionToken, companyId, auditId, error.GetType().Name)).IsSuccess;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Saves all payslips as one PDF, each starting on a new page. Works without any printer. Runs off the UI thread.</summary>
    public static Task SavePdfAsync(IReadOnlyList<Payslip> slips, string path) => Task.Run(() => WriteFile(path, stream =>
    {
        using var document = new PdfDocument();
        document.Info.Title = slips.Count == 1 ? slips[0].Id : BatchName(slips);
        foreach (PayslipLayout.Page page in PayslipLayout.Paginate(slips))
        {
            PdfPage pdfPage = document.AddPage();
            pdfPage.Width = XUnitPt.FromPoint(PayslipLayout.PageSize.Width);
            pdfPage.Height = XUnitPt.FromPoint(PayslipLayout.PageSize.Height);
            using XGraphics g = XGraphics.FromPdfPage(pdfPage);
            PayslipLayout.Draw(g, page);
        }
        document.Save(stream, closeStream: false);
    }));

    public static Task SaveTextAsync(string content, string path) => Task.Run(() => WriteFile(path, stream =>
    {
        // Excel needs the byte order mark to read names with accents.
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true);
        writer.Write(content);
    }));

    /// <summary>Writes beside the target first, so a failure leaves neither half a file nor a damaged old one.</summary>
    internal static void WriteFile(string path, Action<Stream> write)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"~{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The first error is the one worth reporting.
            }
            throw;
        }
    }

    /// <summary>Sends everything as one job to the printer chosen in <paramref name="printer"/>.</summary>
    public static async Task PrintAsync(IReadOnlyList<Payslip> slips, PrinterSettings printer)
    {
        IReadOnlyList<PayslipLayout.Page> pages = await Task.Run(() => PayslipLayout.Paginate(slips));
        bool cancelled = false;
        int next = 0;
        using var document = new PrintDocument
        {
            DocumentName = slips.Count == 1 ? slips[0].Id : BatchName(slips),
            PrinterSettings = printer,
            PrintController = new StandardPrintController()
        };
        // Sideways paper would shrink the text too much to read.
        document.QueryPageSettings += (_, e) => e.PageSettings.Landscape = false;
        document.PrintPage += (_, e) =>
        {
            if (e.Graphics is { } graphics)
            {
                DrawScaled(graphics, e.PageSettings.PrintableArea.Size, pages[next]);
            }
            e.HasMorePages = ++next < pages.Count;
        };
        // Closing the "save as" window of a PDF printer cancels the job without an error.
        document.EndPrint += (_, e) => cancelled = e.Cancel;
        document.Print();
        if (cancelled)
        {
            throw new OperationCanceledException();
        }
    }

    /// <summary>Shrinks or grows an A4 page evenly to fill the area the printer can reach, given in hundredths of an inch.</summary>
    internal static void DrawScaled(Graphics graphics, SizeF printable, PayslipLayout.Page page)
    {
        double width = printable.Width * 0.72;
        double height = printable.Height * 0.72;
        double scale = Math.Min(width / PayslipLayout.PageSize.Width, height / PayslipLayout.PageSize.Height);
        graphics.PageUnit = GraphicsUnit.Point;
        using XGraphics g = XGraphics.FromGraphics(graphics, PayslipLayout.PageSize);
        g.TranslateTransform(
            (width - PayslipLayout.PageSize.Width * scale) / 2,
            (height - PayslipLayout.PageSize.Height * scale) / 2);
        g.ScaleTransform(scale);
        PayslipLayout.Draw(g, page);
    }

    /// <summary>File name for several payslips of one cutoff, without its extension.</summary>
    public static string BatchName(IReadOnlyList<Payslip> slips)
    {
        string name = $"Payslips_{slips[0].Details.CompanyName}_{slips[0].Period.Code}{(slips[0].IsReleased ? string.Empty : "_DRAFT")}";
        return SafeFileName(name);
    }

    public static string SafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    public static string BuildPayslipCsv(Payslip slip)
    {
        var sb = new StringBuilder();
        void Text(string label, string value) => sb.AppendLine($"{label},{UiKit.Csv(value)}");
        void Money(string label, decimal amount) => sb.AppendLine($"{UiKit.Csv(label)},{UiKit.Csv(amount)}");

        sb.AppendLine(UiKit.Csv($"{slip.Details.CompanyName} - {(slip.IsReleased ? "OFFICIAL EMPLOYEE PAYSLIP" : "EMPLOYEE PAYSLIP")}"));
        Text("Payslip ID", slip.Id);
        Text("Status", CsvStatus(slip));
        Text("Employee ID", slip.Details.EmployeeCode);
        Text("Employee Name", slip.Details.EmployeeName);
        Text("Company", slip.Details.CompanyName);
        Text("Shift", slip.Details.Shift);
        Text("Pay Period", slip.Period.Label);
        Text("Pay Date", slip.Period.PayDateLabel);
        sb.AppendLine();
        sb.AppendLine("Description,Amount (PHP)");
        foreach (PayLine line in slip.Pay.Lines.Where(l => l.Kind == PayLineKind.Earning))
        {
            Money(line.Label, line.Amount);
        }
        Money("Gross Pay", slip.Pay.GrossPay);
        foreach (PayLine line in slip.Pay.Lines.Where(l => l.Kind == PayLineKind.Deduction))
        {
            Money(line.Label, -line.Amount);
        }
        Money("Total Deductions", -slip.Pay.TotalDeductions);
        Money("Net Take-Home Pay", slip.Pay.NetPay);
        return sb.ToString();
    }

    /// <summary>One line per payslip.</summary>
    public static string BuildSummaryCsv(IEnumerable<Payslip> slips)
    {
        var sb = new StringBuilder();
        sb.AppendLine("PayslipID,EmployeeID,EmployeeName,Company,Period,PayDate,BasicPay,GrossPay,Deductions,NetPay,Status");
        foreach (Payslip s in slips)
        {
            sb.AppendLine(string.Join(",",
                UiKit.Csv(s.Id), UiKit.Csv(s.Details.EmployeeCode), UiKit.Csv(s.Details.EmployeeName), UiKit.Csv(s.Details.CompanyName),
                UiKit.Csv(s.Period.Label), UiKit.Csv(s.Period.PayDateLabel), UiKit.Csv(s.Pay.BasicPay),
                UiKit.Csv(s.Pay.GrossPay), UiKit.Csv(s.Pay.TotalDeductions), UiKit.Csv(s.Pay.NetPay), UiKit.Csv(CsvStatus(s))));
        }
        return sb.ToString();
    }

    private static string CsvStatus(Payslip slip) => slip.IsReleased ? "Released" : "DRAFT";
}
