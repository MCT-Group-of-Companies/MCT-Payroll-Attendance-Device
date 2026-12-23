using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Text;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services;

/// <summary>One employee's pay in an approved or released payroll.</summary>
public sealed record Payslip(EmployeeRecord Employee, string Id, PayrollPeriod Period, string Status, PayrollResult Pay)
{
    public static Payslip From(PayrollSheet sheet, PayrollRow row) => new(
        row.Employee,
        sheet.PayslipId(row),
        sheet.Period,
        sheet.State == PayrollState.Released ? "Released" : "Pending",
        row.Pay);
}

/// <summary>
/// GDI+ print/PDF rendering and HTML/Word/CSV export of payslips. Amounts always come from an approved payroll.
/// </summary>
public static class PayslipDocumentService
{
    private static IEnumerable<PayLine> Lines(Payslip slip, PayLineKind kind) => slip.Pay.Lines.Where(l => l.Kind == kind);

    /// <summary>Asks where to save one payslip, records the download in the audit log, then writes the file.</summary>
    public static async Task DownloadAsync(Control owner, Payslip slip)
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "PDF Document (*.pdf)|*.pdf|Word Document (*.doc)|*.doc|CSV Spreadsheet (*.csv)|*.csv|Printable HTML (*.html)|*.html",
            FileName = slip.Id
        };
        if (dialog.ShowDialog(owner.FindForm()) != DialogResult.OK)
        {
            return;
        }

        string path = dialog.FileName;
        string extension = Path.GetExtension(path).ToLowerInvariant();
        var audit = await AppServices.ForActiveCompanyAsync((token, company) => AppServices.Operations.RecordPayslipDownloadedAsync(
            token, company, slip.Employee.EmployeeId, slip.Id, extension.TrimStart('.').ToUpperInvariant()));
        if (AppServices.HandleAuthorizationFailure(audit, owner.FindForm()))
        {
            return;
        }

        try
        {
            if (extension == ".pdf")
            {
                if (!ExportPayslipPdf(owner.FindForm(), slip, path))
                {
                    return;
                }
            }
            else
            {
                string content = extension == ".csv" ? BuildPayslipCsv(slip) : BuildPayslipHtml(slip, forWord: extension == ".doc");
                File.WriteAllText(path, content, Encoding.UTF8);
            }
            UiKit.Info(owner, "The payslip was saved.", "Export Complete");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidPrinterException)
        {
            UiKit.Warn(owner, $"The payslip could not be saved.\n\n{ex.Message}", "Export");
        }
    }

    public static bool ExportPayslipPdf(Form? owner, Payslip slip, string filePath)
    {
        const string pdfPrinter = "Microsoft Print to PDF";
        if (!PrinterSettings.InstalledPrinters.Cast<string>().Any(p => string.Equals(p, pdfPrinter, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(
                owner,
                "Microsoft Print to PDF is not available on this system. Please export as Word (.doc), CSV (.csv), or HTML (.html).",
                "PDF Printer Unavailable",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }

        using var doc = new PrintDocument();
        doc.DocumentName = slip.Id;
        doc.PrinterSettings.PrinterName = pdfPrinter;
        doc.PrinterSettings.PrintToFile = true;
        doc.PrinterSettings.PrintFileName = filePath;
        doc.PrintController = new StandardPrintController();
        doc.PrintPage += (_, args) =>
        {
            if (args.Graphics is not null)
            {
                DrawPayslipDocument(args.Graphics, args.MarginBounds, slip);
            }
        };
        doc.Print();
        return true;
    }

    public static void ShowPrintPreview(Form? owner, Payslip slip)
    {
        using var doc = new PrintDocument();
        doc.DocumentName = slip.Id;
        doc.PrintPage += (_, args) =>
        {
            if (args.Graphics is not null)
            {
                DrawPayslipDocument(args.Graphics, args.MarginBounds, slip);
            }
        };
        using var preview = new PrintPreviewDialog { Document = doc, Width = 840, Height = 640 };
        preview.ShowDialog(owner);
    }

    public static void DrawPayslipDocument(Graphics g, RectangleF bounds, Payslip slip)
    {
        EmployeeRecord employee = slip.Employee;
        var (payslipId, period, payDate, status) = (slip.Id, slip.Period.Label, slip.Period.PayDateLabel, slip.Status);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float x = bounds.Left;
        float y = bounds.Top;
        float w = bounds.Width;

        var headerRect = new RectangleF(x, y, w, 72);
        using (var headerBrush = new SolidBrush(AppTheme.Colors.PrimarySolid))
        using (var headerPath = AppTheme.CreateRoundedRectPath(Rectangle.Round(headerRect), 10))
        {
            g.FillPath(headerBrush, headerPath);
        }

        using var titleFont = AppTheme.Typography.CreateFont(16f, FontStyle.Bold);
        using var subFont = AppTheme.Typography.CreateFont(9.5f, FontStyle.Regular);
        using var sectionFont = AppTheme.Typography.CreateFont(11f, FontStyle.Bold);
        using var bodyFont = AppTheme.Typography.CreateFont(10f, FontStyle.Regular);
        using var boldFont = AppTheme.Typography.CreateFont(10f, FontStyle.Bold);
        using var netFont = AppTheme.Typography.CreateFont(14f, FontStyle.Bold);

        using var darkBrush = new SolidBrush(AppTheme.Colors.TextDark);
        using var secBrush = new SolidBrush(AppTheme.Colors.TextSecondary);
        using var mutedBrush = new SolidBrush(AppTheme.Colors.SurfaceMuted);
        using var statusBrush = new SolidBrush(status == "Released" ? AppTheme.Colors.StatusActiveFg : AppTheme.Colors.PrimaryDeep);
        using var borderPen = new Pen(AppTheme.Colors.BorderDefault, 1f);

        g.DrawString("MCT Payroll Management System", titleFont, Brushes.White, x + 20, y + 14);
        g.DrawString("OFFICIAL EMPLOYEE PAYSLIP", subFont, Brushes.White, x + 20, y + 42);
        using var sfRight = new StringFormat { Alignment = StringAlignment.Far };
        g.DrawString($"Payslip ID: {payslipId}", boldFont, Brushes.White, new RectangleF(x, y + 18, w - 20, 22), sfRight);
        g.DrawString($"Pay Date: {payDate}", subFont, Brushes.White, new RectangleF(x, y + 40, w - 20, 20), sfRight);

        y += 90;

        var infoRect = new RectangleF(x, y, w, 86);
        using (var infoPath = AppTheme.CreateRoundedRectPath(Rectangle.Round(infoRect), 8))
        {
            g.FillPath(mutedBrush, infoPath);
            g.DrawPath(borderPen, infoPath);
        }

        g.DrawString("Employee Name", subFont, secBrush, x + 16, y + 12);
        g.DrawString($"{employee.FullName} ({employee.EmployeeId})", boldFont, darkBrush, x + 16, y + 28);
        g.DrawString("Company / Department", subFont, secBrush, x + 16, y + 50);
        g.DrawString($"{employee.Company} — {employee.Department} ({employee.Position})", bodyFont, darkBrush, x + 16, y + 65);

        float midX = x + w * 0.58f;
        g.DrawString("Pay Period", subFont, secBrush, midX, y + 12);
        g.DrawString(period, boldFont, darkBrush, midX, y + 28);
        g.DrawString("Status", subFont, secBrush, midX, y + 50);
        g.DrawString(status, boldFont, statusBrush, midX, y + 65);

        y += 106;

        var tableHeader = new RectangleF(x, y, w, 34);
        using (var thBrush = new SolidBrush(AppTheme.Colors.PrimarySolid))
        {
            g.FillRectangle(thBrush, tableHeader);
        }
        g.DrawString("DESCRIPTION", boldFont, Brushes.White, x + 14, y + 9);
        g.DrawString("AMOUNT (PHP)", boldFont, Brushes.White, new RectangleF(x, y + 9, w - 14, 20), sfRight);
        y += 34;

        var lineItems = new List<(string Label, string Amount, bool Bold)>();
        lineItems.AddRange(Lines(slip, PayLineKind.Earning).Select(l => (l.Label, $"₱{l.Amount:N2}", false)));
        lineItems.Add(("Gross Pay", $"₱{slip.Pay.GrossPay:N2}", true));
        lineItems.AddRange(Lines(slip, PayLineKind.Deduction).Select(l => (l.Label, $"-₱{l.Amount:N2}", false)));
        lineItems.Add(("Total Deductions", $"-₱{slip.Pay.TotalDeductions:N2}", true));

        // Shrink the rows when needed so every line and the net pay stay on one page.
        float rowHeight = Math.Min(36f, Math.Max(16f, (bounds.Bottom - y - 84f) / lineItems.Count));
        float textTop = Math.Max(1f, (rowHeight - 16f) / 2f);

        using var dividerPen = new Pen(AppTheme.Colors.Divider, 1f);
        foreach (var item in lineItems)
        {
            g.DrawString(item.Label, item.Bold ? boldFont : bodyFont, darkBrush, x + 14, y + textTop);
            g.DrawString(item.Amount, item.Bold ? boldFont : bodyFont, darkBrush, new RectangleF(x, y + textTop, w - 14, 22), sfRight);
            y += rowHeight;
            g.DrawLine(dividerPen, x, y, x + w, y);
        }

        y += 18;

        var netRect = new RectangleF(x, y, w, 58);
        using (var netBg = new SolidBrush(AppTheme.Colors.StatusActiveBg))
        using (var netPath = AppTheme.CreateRoundedRectPath(Rectangle.Round(netRect), 8))
        using (var netFg = new SolidBrush(AppTheme.Colors.StatusActiveFg))
        {
            g.FillPath(netBg, netPath);
            g.DrawString("NET TAKE-HOME PAY", sectionFont, netFg, x + 18, y + 19);
            g.DrawString($"₱{slip.Pay.NetPay:N2}", netFont, netFg, new RectangleF(x, y + 16, w - 18, 30), sfRight);
        }
    }

    public static string BuildPayslipHtml(Payslip slip, bool forWord)
    {
        EmployeeRecord employee = slip.Employee;
        var (payslipId, period, payDate, status) = (slip.Id, slip.Period.Label, slip.Period.PayDateLabel, slip.Status);
        string E(string s) => System.Net.WebUtility.HtmlEncode(s);
        string Row(string label, decimal amount) =>
            $"          <tr><td>{E(label)}</td><td class=\"amt\">{(amount < 0m ? "-" : string.Empty)}&#8369;{Math.Abs(amount):N2}</td></tr>\n";
        string wordNs = forWord ? " xmlns:w=\"urn:schemas-microsoft-com:office:word\"" : string.Empty;
        string statusColor = status == "Released" ? "#438E77" : "#247BA4";

        return $@"<!DOCTYPE html>
<html{wordNs}>
<head>
<meta charset=""utf-8"" />
<title>Payslip {E(payslipId)} - {E(employee.FullName)}</title>
<style>
  body {{ font-family: 'Segoe UI', Arial, sans-serif; background: #F1F2F5; color: #0B0F2B; margin: 0; padding: 32px; }}
  .sheet {{ max-width: 760px; margin: 0 auto; background: #FFFFFF; border: 1px solid #E3E5EA; border-radius: 12px; overflow: hidden; }}
  .header {{ background: #4DA2FF; color: #FFFFFF; padding: 24px 28px; display: flex; justify-content: space-between; align-items: center; }}
  .header h1 {{ margin: 0; font-size: 20px; }}
  .header .sub {{ font-size: 12px; opacity: 0.9; margin-top: 4px; }}
  .header .meta {{ text-align: right; font-size: 13px; }}
  .content {{ padding: 24px 28px; }}
  .info-box {{ background: #F7F8FA; border: 1px solid #E3E5EA; border-radius: 10px; padding: 16px 20px; margin-bottom: 22px; }}
  .info-table {{ width: 100%; border-collapse: collapse; }}
  .info-table td {{ padding: 4px 8px; font-size: 13px; vertical-align: top; }}
  .lbl {{ color: #737E95; font-size: 11px; text-transform: uppercase; font-weight: 600; }}
  .val {{ color: #0B0F2B; font-weight: 600; margin-top: 2px; }}
  .items {{ width: 100%; border-collapse: collapse; margin-bottom: 20px; }}
  .items th {{ background: #4DA2FF; color: #FFFFFF; text-align: left; padding: 10px 14px; font-size: 12px; letter-spacing: 0.5px; }}
  .items th.amt, .items td.amt {{ text-align: right; }}
  .items td {{ padding: 11px 14px; border-bottom: 1px solid #EDF0F5; font-size: 13.5px; }}
  .items tr.total td {{ font-weight: 700; background: #F8FBFD; }}
  .net-box {{ background: #EFF8F4; border: 1px solid #CBE7DC; border-radius: 10px; padding: 16px 20px; display: flex; justify-content: space-between; align-items: center; color: #438E77; font-weight: 700; }}
  .net-box .amount {{ font-size: 22px; }}
  .footer {{ padding: 14px 28px 20px; font-size: 11.5px; color: #939DAF; text-align: center; }}
</style>
</head>
<body>
  <div class=""sheet"">
    <div class=""header"">
      <div>
        <h1>MCT Payroll Management System</h1>
        <div class=""sub"">OFFICIAL EMPLOYEE PAYSLIP</div>
      </div>
      <div class=""meta"">
        <div><strong>{E(payslipId)}</strong></div>
        <div>Pay Date: {E(payDate)}</div>
      </div>
    </div>
    <div class=""content"">
      <div class=""info-box"">
        <table class=""info-table"">
          <tr>
            <td style=""width:58%""><div class=""lbl"">Employee</div><div class=""val"">{E(employee.FullName)} ({E(employee.EmployeeId)})</div></td>
            <td><div class=""lbl"">Pay Period</div><div class=""val"">{E(period)}</div></td>
          </tr>
          <tr>
            <td><div class=""lbl"">Company &amp; Role</div><div class=""val"">{E(employee.Company)} — {E(employee.Department)} ({E(employee.Position)})</div></td>
            <td><div class=""lbl"">Status</div><div class=""val"" style=""color:{statusColor}"">{E(status)}</div></td>
          </tr>
        </table>
      </div>
      <table class=""items"">
        <thead>
          <tr><th>DESCRIPTION</th><th class=""amt"">AMOUNT (PHP)</th></tr>
        </thead>
        <tbody>
{string.Concat(Lines(slip, PayLineKind.Earning).Select(l => Row(l.Label, l.Amount)))}
          <tr class=""total""><td>Gross Pay</td><td class=""amt"">&#8369;{slip.Pay.GrossPay:N2}</td></tr>
{string.Concat(Lines(slip, PayLineKind.Deduction).Select(l => Row(l.Label, -l.Amount)))}
          <tr class=""total""><td>Total Deductions</td><td class=""amt"">-&#8369;{slip.Pay.TotalDeductions:N2}</td></tr>
        </tbody>
      </table>
      <div class=""net-box"">
        <span>NET TAKE-HOME PAY</span>
        <span class=""amount"">&#8369;{slip.Pay.NetPay:N2}</span>
      </div>
    </div>
    <div class=""footer"">Generated by MCT Payroll Management System</div>
  </div>
</body>
</html>";
    }

    public static string BuildPayslipCsv(Payslip slip)
    {
        EmployeeRecord employee = slip.Employee;
        var sb = new StringBuilder();
        void Text(string label, string value) => sb.AppendLine($"{label},{UiKit.Csv(value)}");
        void Money(string label, decimal amount) => sb.AppendLine($"{UiKit.Csv(label)},{UiKit.Csv(amount)}");

        sb.AppendLine("MCT Payroll Management System - Employee Payslip");
        Text("Payslip ID", slip.Id);
        Text("Status", slip.Status);
        Text("Employee ID", employee.EmployeeId);
        Text("Employee Name", employee.FullName);
        Text("Company", employee.Company);
        Text("Department", employee.Department);
        Text("Position", employee.Position);
        Text("Pay Period", slip.Period.Label);
        Text("Pay Date", slip.Period.PayDateLabel);
        sb.AppendLine();
        sb.AppendLine("Description,Amount (PHP)");
        foreach (PayLine line in Lines(slip, PayLineKind.Earning))
        {
            Money(line.Label, line.Amount);
        }
        Money("Gross Pay", slip.Pay.GrossPay);
        foreach (PayLine line in Lines(slip, PayLineKind.Deduction))
        {
            Money(line.Label, -line.Amount);
        }
        Money("Total Deductions", -slip.Pay.TotalDeductions);
        Money("Net Take-Home Pay", slip.Pay.NetPay);
        return sb.ToString();
    }
}
