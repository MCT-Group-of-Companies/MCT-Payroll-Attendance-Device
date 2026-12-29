using System.Globalization;
using MCT.PayrollAttendance.Configuration;
using MCT.PayrollAttendance.Services.Payroll;
using PdfSharp.Drawing;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Splits payslips into A4 pages and draws them. PDF files and the printer both use this, so they always look the same.
/// Sizes are in points.
/// </summary>
public static class PayslipLayout
{
    /// <summary>A4.</summary>
    public static readonly XSize PageSize = new(595, 842);

    // Printing shrinks a page to about 0.9 of its size, and text must stay at 8 points or more on paper.
    private const double SmallSize = 9;
    private const double BodySize = 10;

    private const double Margin = 40;
    private const double Inset = 14;
    private const double RowPadding = 5;
    private const double AmountWidth = 130;
    private const double TableHeaderHeight = 26;
    private const double NetHeight = 46;
    private const double NetGap = 14;
    private const double FooterHeight = 24;
    private const double Left = Margin;
    private static readonly double Width = PageSize.Width - 2 * Margin;
    private static readonly double Bottom = PageSize.Height - Margin - FooterHeight;

    internal sealed record Row(IReadOnlyList<string> Label, string Amount, bool Bold, double Height);

    /// <summary>One sheet of paper. Numbers restart for each payslip.</summary>
    public sealed class Page
    {
        internal Page(Payslip slip, IReadOnlyList<Row> rows, int number, bool isLast) => (Slip, Rows, Number, IsLast) = (slip, rows, number, isLast);

        public Payslip Slip { get; }
        public int Number { get; }
        public int Count { get; internal set; }
        internal bool IsLast { get; }
        internal IReadOnlyList<Row> Rows { get; }
    }

    public static IReadOnlyList<Page> Paginate(IEnumerable<Payslip> slips)
    {
        using XGraphics measure = XGraphics.CreateMeasureContext(PageSize, XGraphicsUnit.Point, XPageDirection.Downwards);
        var fonts = new Fonts();
        return slips.SelectMany(slip => Paginate(measure, fonts, slip)).ToList();
    }

    private static List<Page> Paginate(XGraphics g, Fonts fonts, Payslip slip)
    {
        List<Row> rows = RowsOf(g, fonts, slip);
        double top = DrawHeader(g, fonts, slip, draw: false) + TableHeaderHeight;
        var pages = new List<Page>();
        var current = new List<Row>();
        double y = top;
        for (int i = 0; i < rows.Count; i++)
        {
            // The net pay never stands alone on a page: it stays with the last line.
            double needed = rows[i].Height + (i == rows.Count - 1 ? NetGap + NetHeight : 0);
            if (y + needed > Bottom && current.Count > 0)
            {
                pages.Add(new Page(slip, current, pages.Count + 1, isLast: false));
                current = [];
                y = top;
            }
            current.Add(rows[i]);
            y += rows[i].Height;
        }
        pages.Add(new Page(slip, current, pages.Count + 1, isLast: true));
        pages.ForEach(p => p.Count = pages.Count);
        return pages;
    }

    private static List<Row> RowsOf(XGraphics g, Fonts fonts, Payslip slip)
    {
        Row Line(string label, decimal amount, bool bold)
        {
            IReadOnlyList<string> wrapped = Wrap(g, label, bold ? fonts.Bold : fonts.Body, Width - AmountWidth - 2 * Inset);
            return new Row(wrapped, Money(amount), bold, wrapped.Count * fonts.LineHeight + 2 * RowPadding);
        }

        return
        [
            .. slip.Pay.Lines.Where(l => l.Kind == PayLineKind.Earning).Select(l => Line(l.Label, l.Amount, false)),
            Line("Gross Pay", slip.Pay.GrossPay, true),
            .. slip.Pay.Lines.Where(l => l.Kind == PayLineKind.Deduction).Select(l => Line(l.Label, -l.Amount, false)),
            Line("Total Deductions", -slip.Pay.TotalDeductions, true)
        ];
    }

    public static void Draw(XGraphics g, Page page)
    {
        var fonts = new Fonts();
        Payslip slip = page.Slip;
        double y = DrawHeader(g, fonts, slip, draw: true);

        g.DrawRectangle(Fill(AppTheme.Colors.PrimarySolid), Left, y, Width, TableHeaderHeight);
        Text(g, "DESCRIPTION", fonts.Bold, XBrushes.White, Left + Inset, y + 6);
        TextRight(g, "AMOUNT (PHP)", fonts.Bold, XBrushes.White, y + 6);
        y += TableHeaderHeight;

        XBrush dark = Fill(AppTheme.Colors.TextDark);
        var divider = new XPen(Color(AppTheme.Colors.Divider), 0.75);
        foreach (Row row in page.Rows)
        {
            if (row.Bold)
            {
                g.DrawRectangle(Fill(AppTheme.Colors.SurfaceMuted), Left, y, Width, row.Height);
            }
            XFont font = row.Bold ? fonts.Bold : fonts.Body;
            for (int i = 0; i < row.Label.Count; i++)
            {
                Text(g, row.Label[i], font, dark, Left + Inset, y + RowPadding + i * fonts.LineHeight);
            }
            TextRight(g, row.Amount, font, dark, y + RowPadding);
            y += row.Height;
            g.DrawLine(divider, Left, y, Left + Width, y);
        }

        if (page.IsLast)
        {
            y += NetGap;
            XBrush net = Fill(AppTheme.Colors.StatusActiveFg);
            g.DrawRoundedRectangle(Fill(AppTheme.Colors.StatusActiveBg), Left, y, Width, NetHeight, 12, 12);
            Text(g, "NET TAKE-HOME PAY", fonts.Section, net, Left + Inset, y + 15);
            TextRight(g, Money(slip.Pay.NetPay), fonts.Net, net, y + 13);
        }

        g.DrawString(
            string.Create(CultureInfo.InvariantCulture, $"Page {page.Number} of {page.Count}"),
            fonts.Small,
            Fill(AppTheme.Colors.TextSecondary),
            new XRect(Left, PageSize.Height - Margin - 12, Width, 12),
            XStringFormats.TopCenter);

        if (!slip.IsReleased)
        {
            DrawDraftMark(g);
        }
    }

    /// <summary>Company, then who and when. Repeated on every page. Returns where the table starts.</summary>
    private static double DrawHeader(XGraphics g, Fonts fonts, Payslip slip, bool draw)
    {
        double y = Margin;
        IReadOnlyList<string> company = Wrap(g, slip.Details.CompanyName, fonts.Title, Width - 2 * Inset);
        double height = 14 + company.Count * fonts.TitleLineHeight + 16 + 10;
        if (draw)
        {
            g.DrawRoundedRectangle(Fill(AppTheme.Colors.PrimarySolid), Left, y, Width, height, 14, 14);
            for (int i = 0; i < company.Count; i++)
            {
                Text(g, company[i], fonts.Title, XBrushes.White, Left + Inset, y + 12 + i * fonts.TitleLineHeight);
            }
            Text(g, slip.IsReleased ? "OFFICIAL EMPLOYEE PAYSLIP" : "EMPLOYEE PAYSLIP", fonts.Small, XBrushes.White,
                Left + Inset, y + 14 + company.Count * fonts.TitleLineHeight);
        }
        y += height + 12;

        (string Label, string Value)[][] cells =
        [
            [("Employee", $"{slip.Details.EmployeeName} ({slip.Details.EmployeeCode})"), ("Payslip ID", slip.Id)],
            [("Pay Period", slip.Period.Label), ("Payday", slip.Period.PayDateLabel)],
            [("Shift", slip.Details.Shift), ("Status", slip.Status)]
        ];
        double cellWidth = Width / 2 - 1.5 * Inset;
        var wrapped = cells.Select(row => row.Select(c => (c.Label, Lines: Wrap(g, c.Value, fonts.Bold, cellWidth))).ToList()).ToList();
        List<double> heights = wrapped.Select(row => 13 + row.Max(c => c.Lines.Count) * fonts.LineHeight + 6).ToList();
        double boxHeight = heights.Sum() + 14;
        if (draw)
        {
            g.DrawRoundedRectangle(
                new XPen(Color(AppTheme.Colors.BorderDefault), 0.75), Fill(AppTheme.Colors.SurfaceMuted), Left, y, Width, boxHeight, 12, 12);
            double cellTop = y + 9;
            for (int r = 0; r < wrapped.Count; r++)
            {
                for (int c = 0; c < 2; c++)
                {
                    double x = Left + Inset + c * Width / 2;
                    Text(g, wrapped[r][c].Label, fonts.Small, Fill(AppTheme.Colors.TextSecondary), x, cellTop);
                    for (int i = 0; i < wrapped[r][c].Lines.Count; i++)
                    {
                        Text(g, wrapped[r][c].Lines[i], fonts.Bold, Fill(AppTheme.Colors.TextDark), x, cellTop + 13 + i * fonts.LineHeight);
                    }
                }
                cellTop += heights[r];
            }
        }
        return y + boxHeight + 14;
    }

    /// <summary>Drawn last and see-through, so it covers the whole page but every amount can still be read.</summary>
    private static void DrawDraftMark(XGraphics g)
    {
        XGraphicsState state = g.Save();
        g.TranslateTransform(PageSize.Width / 2, PageSize.Height / 2);
        g.RotateTransform(-50);
        g.DrawString(
            "DRAFT",
            Fonts.Create(170, XFontStyleEx.Bold),
            new XSolidBrush(XColor.FromArgb(48, 200, 40, 40)),
            new XRect(-400, -130, 800, 260),
            XStringFormats.Center);
        g.Restore(state);
    }

    /// <summary>Breaks between words, or inside a word that is wider than the line.</summary>
    private static IReadOnlyList<string> Wrap(XGraphics g, string text, XFont font, double width)
    {
        bool Fits(string s) => g.MeasureString(s, font).Width <= width;

        var lines = new List<string>();
        string line = string.Empty;
        foreach (string word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string joined = line.Length == 0 ? word : $"{line} {word}";
            if (Fits(joined))
            {
                line = joined;
                continue;
            }
            if (line.Length > 0)
            {
                lines.Add(line);
            }
            line = word;
            while (!Fits(line))
            {
                int cut = line.Length - 1;
                while (cut > 1 && !Fits(line[..cut]))
                {
                    cut--;
                }
                // Both halves of an emoji stay together.
                if (cut > 1 && char.IsHighSurrogate(line[cut - 1]))
                {
                    cut--;
                }
                if (cut < 1)
                {
                    break;
                }
                lines.Add(line[..cut]);
                line = line[cut..];
            }
        }
        lines.Add(line);
        return lines;
    }

    private static string Money(decimal amount) => Controls.UiKit.Peso(amount);

    private static void Text(XGraphics g, string text, XFont font, XBrush brush, double x, double y) =>
        g.DrawString(text, font, brush, new XPoint(x, y), XStringFormats.TopLeft);

    private static void TextRight(XGraphics g, string text, XFont font, XBrush brush, double y) =>
        g.DrawString(text, font, brush, new XPoint(Left + Width - Inset, y), XStringFormats.TopRight);

    private static XColor Color(System.Drawing.Color c) => XColor.FromArgb(c.R, c.G, c.B);

    private static XSolidBrush Fill(System.Drawing.Color c) => new(Color(c));

    private sealed class Fonts
    {
        public XFont Title { get; } = Create(16, XFontStyleEx.Bold);
        public XFont Section { get; } = Create(11, XFontStyleEx.Bold);
        public XFont Net { get; } = Create(14, XFontStyleEx.Bold);
        public XFont Body { get; } = Create(BodySize, XFontStyleEx.Regular);
        public XFont Bold { get; } = Create(BodySize, XFontStyleEx.Bold);
        public XFont Small { get; } = Create(SmallSize, XFontStyleEx.Regular);
        public double LineHeight => 13.5;
        public double TitleLineHeight => 21;

        /// <summary>Segoe UI is on every supported Windows PC and has the peso sign, which needs Unicode text in the PDF.</summary>
        public static XFont Create(double size, XFontStyleEx style) =>
            new("Segoe UI", size, style, new XPdfFontOptions(PdfSharp.Pdf.PdfFontEncoding.Unicode));
    }
}
