using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExcelDataReader;

namespace MCT.PayrollAttendance.Services.Attendance;

/// <summary>Normalized row extracted from a biometric Card Report or flat tabular CSV/Excel attendance file.</summary>
public sealed record ExtractedAttendanceRow(
    int RowNumber,
    string? SourceSheet,
    string? EmployeeCode,
    string? RawEmployeeName,
    DateOnly? AttendanceDate,
    TimeOnly? AmIn,
    TimeOnly? AmOut,
    TimeOnly? PmIn,
    TimeOnly? PmOut,
    TimeOnly? OtIn,
    TimeOnly? OtOut,
    string? Remarks,
    decimal? DaysWorked = null,
    decimal? OvertimeHours = null,
    decimal? UndertimeHours = null,
    int? LateMinutes = null,
    string? RawStatus = null,
    string? ParseError = null,
    bool HasBadTime = false);

public interface IAttendanceFileParser
{
    bool CanParse(string fileName, ReadOnlyMemory<byte> rawBytes);
    IReadOnlyList<ExtractedAttendanceRow> Parse(string fileName, ReadOnlyMemory<byte> rawBytes);
}

/// <summary>
/// Streams biometric device Card Report workbooks (.xls and .xlsx) via ExcelDataReader,
/// reading only Card Report sheets and skipping unused summary sheets, empty card slots, and empty days.
/// </summary>
public sealed partial class CardReportExcelParser : IAttendanceFileParser
{
    private static readonly int[] CardOffsets = [0, 15, 30];

    static CardReportExcelParser()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [GeneratedRegex(@"^\d+(\.\d+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex NumericCardSheetRegex();

    [GeneratedRegex(@"^(\d{1,2})\b", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingDayNumberRegex();

    [GeneratedRegex(@"(\d{4}-\d{2}-\d{2})\s*~\s*(\d{4}-\d{2}-\d{2})", RegexOptions.CultureInvariant)]
    private static partial Regex CardDateRangeRegex();

    public bool CanParse(string fileName, ReadOnlyMemory<byte> rawBytes)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not ".xls" and not ".xlsx")
        {
            return false;
        }

        using var stream = new MemoryStream(rawBytes.ToArray(), writable: false);
        using IExcelDataReader reader = ExcelReaderFactory.CreateReader(stream);

        do
        {
            string sheetName = (reader.Name ?? string.Empty).Trim();
            if (NumericCardSheetRegex().IsMatch(sheetName))
            {
                return true;
            }

            if (reader.Read() && reader.FieldCount > 0)
            {
                string a1 = ReadCellText(reader, 0).Trim();
                if (a1.Equals("Card Report", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        while (reader.NextResult());

        return false;
    }

    public IReadOnlyList<ExtractedAttendanceRow> Parse(string fileName, ReadOnlyMemory<byte> rawBytes)
    {
        var results = new List<ExtractedAttendanceRow>();
        int nextRowNumber = 1;
        var seenSheetIndices = new HashSet<int>();

        using var stream = new MemoryStream(rawBytes.ToArray(), writable: false);
        using IExcelDataReader reader = ExcelReaderFactory.CreateReader(stream);

        int sheetIndex = 0;
        do
        {
            if (!seenSheetIndices.Add(sheetIndex))
            {
                sheetIndex++;
                continue;
            }

            string sheetName = (reader.Name ?? string.Empty).Trim();
            bool nameMatches = NumericCardSheetRegex().IsMatch(sheetName);

            // Stream at most the 42 rows needed for a Card Report sheet (rows 1..42, 0-based 0..41).
            var sheetRows = new List<object?[]>(42);
            bool a1Matches = false;
            int rowIdx = 0;

            while (rowIdx < 42 && reader.Read())
            {
                if (rowIdx == 0)
                {
                    string a1 = reader.FieldCount > 0 ? ReadCellText(reader, 0).Trim() : string.Empty;
                    a1Matches = a1.Equals("Card Report", StringComparison.OrdinalIgnoreCase);
                    if (!nameMatches && !a1Matches)
                    {
                        break;
                    }
                }

                int cols = Math.Min(reader.FieldCount, 45);
                var values = new object?[cols];
                for (int c = 0; c < cols; c++)
                {
                    values[c] = reader.GetValue(c);
                }
                sheetRows.Add(values);
                rowIdx++;
            }

            if ((nameMatches || a1Matches) && sheetRows.Count >= 4)
            {
                string trimmedSheet = sheetName.Length <= 40 ? sheetName : sheetName[..40];
                ExtractSheetCards(sheetRows, trimmedSheet, results, ref nextRowNumber);
            }

            sheetIndex++;
        }
        while (reader.NextResult());

        return results;
    }

    private static void ExtractSheetCards(
        List<object?[]> rows,
        string sheetName,
        List<ExtractedAttendanceRow> output,
        ref int nextRowNumber)
    {
        foreach (int offset in CardOffsets)
        {
            // Row 3 (0-based index 2): Name at c+9; Row 4 (0-based index 3): Date range at c+1, ID at c+9.
            string rawName = TrimOrEmpty(GetCellString(rows, 2, offset + 9));
            string rawId = TrimOrEmpty(GetCellString(rows, 3, offset + 9));

            if (string.IsNullOrEmpty(rawName) && string.IsNullOrEmpty(rawId))
            {
                continue;
            }

            if (rawId.Length > 50) rawId = rawId[..50];
            if (rawName.Length > 150) rawName = rawName[..150];

            string dateRangeText = TrimOrEmpty(GetCellString(rows, 3, offset + 1));
            bool hasValidRange = TryParseCardDateRange(dateRangeText, out DateOnly rangeStart, out DateOnly rangeEnd, out string? rangeError);

            // Daily punch rows: Rows 12..42 (0-based indices 11..41).
            int maxRow = Math.Min(rows.Count, 42);
            for (int r = 11; r < maxRow; r++)
            {
                object? weekDateRaw = GetCellValue(rows, r, offset);
                object? amInRaw = GetCellValue(rows, r, offset + 1);
                object? amOutRaw = GetCellValue(rows, r, offset + 3);
                object? pmInRaw = GetCellValue(rows, r, offset + 6);
                object? pmOutRaw = GetCellValue(rows, r, offset + 8);
                object? otInRaw = GetCellValue(rows, r, offset + 10);
                object? otOutRaw = GetCellValue(rows, r, offset + 12);

                string weekDateText = FormatRawValue(weekDateRaw).Trim();
                bool hasAnyPunch = !IsBlankCell(amInRaw) || !IsBlankCell(amOutRaw)
                    || !IsBlankCell(pmInRaw) || !IsBlankCell(pmOutRaw)
                    || !IsBlankCell(otInRaw) || !IsBlankCell(otOutRaw);

                // Skip blank template day rows completely.
                if (string.IsNullOrEmpty(weekDateText) && !hasAnyPunch)
                {
                    continue;
                }

                // Also skip rows that carry only a day label with zero punches so empty days stay clean.
                if (!hasAnyPunch)
                {
                    continue;
                }

                string? parseError = null;
                DateOnly? resolvedDate = null;

                if (!hasValidRange)
                {
                    parseError = rangeError ?? $"Invalid card Date header '{dateRangeText}'.";
                }
                else if (!TryParseLeadingDayOfMonth(weekDateRaw, weekDateText, out int dayOfMonth))
                {
                    parseError = $"Invalid WeekDate '{weekDateText}'.";
                }
                else if (!TryResolveUniqueDateInRange(rangeStart, rangeEnd, dayOfMonth, out DateOnly date))
                {
                    parseError = $"Day {dayOfMonth} is outside card range {rangeStart:yyyy-MM-dd} ~ {rangeEnd:yyyy-MM-dd}.";
                }
                else
                {
                    resolvedDate = date;
                }

                bool badTime = false;
                TimeOnly? amIn = ParsePunchCell(amInRaw, ref badTime);
                TimeOnly? amOut = ParsePunchCell(amOutRaw, ref badTime);
                TimeOnly? pmIn = ParsePunchCell(pmInRaw, ref badTime);
                TimeOnly? pmOut = ParsePunchCell(pmOutRaw, ref badTime);
                TimeOnly? otIn = ParsePunchCell(otInRaw, ref badTime);
                TimeOnly? otOut = ParsePunchCell(otOutRaw, ref badTime);

                output.Add(new ExtractedAttendanceRow(
                    RowNumber: nextRowNumber++,
                    SourceSheet: sheetName,
                    EmployeeCode: string.IsNullOrEmpty(rawId) ? null : rawId,
                    RawEmployeeName: string.IsNullOrEmpty(rawName) ? null : rawName,
                    AttendanceDate: resolvedDate,
                    AmIn: amIn,
                    AmOut: amOut,
                    PmIn: pmIn,
                    PmOut: pmOut,
                    OtIn: otIn,
                    OtOut: otOut,
                    Remarks: null,
                    ParseError: parseError,
                    HasBadTime: badTime));
            }
        }
    }

    internal static bool TryParseCardDateRange(string text, out DateOnly start, out DateOnly end, out string? error)
    {
        start = default;
        end = default;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Missing card Date header.";
            return false;
        }

        Match match = CardDateRangeRegex().Match(text);
        if (!match.Success
            || !DateOnly.TryParseExact(match.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start)
            || !DateOnly.TryParseExact(match.Groups[2].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end))
        {
            error = $"Unparseable card Date header '{text}'. Expected YYYY-MM-DD ~ YYYY-MM-DD.";
            return false;
        }

        if (end < start)
        {
            error = $"Card Date header end {end:yyyy-MM-dd} is before start {start:yyyy-MM-dd}.";
            return false;
        }

        if (end.DayNumber - start.DayNumber + 1 > 31)
        {
            error = "Card Date header span exceeds 31 days.";
            return false;
        }

        return true;
    }

    private static bool TryParseLeadingDayOfMonth(object? raw, string text, out int day)
    {
        day = 0;
        if (raw is double d && d >= 1 && d <= 31 && Math.Abs(d - Math.Round(d)) < 0.0001)
        {
            day = (int)Math.Round(d);
            return true;
        }

        if (raw is int i && i >= 1 && i <= 31)
        {
            day = i;
            return true;
        }

        Match m = LeadingDayNumberRegex().Match(text.Trim());
        if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed is >= 1 and <= 31)
        {
            day = parsed;
            return true;
        }

        return false;
    }

    private static bool TryResolveUniqueDateInRange(DateOnly start, DateOnly end, int dayOfMonth, out DateOnly resolved)
    {
        resolved = default;
        int matches = 0;
        for (DateOnly d = start; d <= end; d = d.AddDays(1))
        {
            if (d.Day == dayOfMonth)
            {
                resolved = d;
                matches++;
            }
        }
        return matches == 1;
    }

    private static object? GetCellValue(List<object?[]> rows, int rowIndex, int colIndex)
    {
        if (rowIndex < 0 || rowIndex >= rows.Count)
        {
            return null;
        }
        object?[] row = rows[rowIndex];
        return colIndex >= 0 && colIndex < row.Length ? row[colIndex] : null;
    }

    private static string GetCellString(List<object?[]> rows, int rowIndex, int colIndex) =>
        FormatRawValue(GetCellValue(rows, rowIndex, colIndex));

    private static string ReadCellText(IExcelDataReader reader, int col)
    {
        if (col < 0 || col >= reader.FieldCount)
        {
            return string.Empty;
        }
        return FormatRawValue(reader.GetValue(col));
    }

    internal static string FormatRawValue(object? val) => val switch
    {
        null or DBNull => string.Empty,
        DateTime dt => dt.Year <= 1900
            ? dt.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : dt.TimeOfDay == TimeSpan.Zero
                ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        TimeSpan ts => ts.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture),
        double d when Math.Abs(d - Math.Truncate(d)) < 0.0000001 => ((long)Math.Truncate(d)).ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => val.ToString() ?? string.Empty
    };

    private static bool IsBlankCell(object? val)
    {
        if (val is null or DBNull)
        {
            return true;
        }
        if (val is string s)
        {
            string t = s.Trim();
            return t is "" or "-" or "--";
        }
        return false;
    }

    internal static TimeOnly? ParsePunchCell(object? raw, ref bool badTime)
    {
        if (IsBlankCell(raw))
        {
            return null;
        }

        if (raw is DateTime dt)
        {
            return TimeOnly.FromDateTime(dt);
        }

        if (raw is TimeSpan ts)
        {
            if (ts < TimeSpan.Zero || ts >= TimeSpan.FromDays(1))
            {
                ts = TimeSpan.FromMinutes(((int)Math.Round(ts.TotalMinutes) % 1440 + 1440) % 1440);
            }
            return TimeOnly.FromTimeSpan(ts);
        }

        if (raw is double excelSerial and >= 0 and < 1)
        {
            return TimeOnly.FromTimeSpan(TimeSpan.FromDays(excelSerial));
        }

        string text = FormatRawValue(raw).Trim();
        if (text is "" or "-" or "--")
        {
            return null;
        }

        if (TimeOnly.TryParseExact(text, ["HH:mm", "H:mm", "HH:mm:ss", "H:mm:ss", "h:mm tt", "hh:mm tt"], CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly exact))
        {
            return exact;
        }

        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out DateTime parsed))
        {
            return TimeOnly.FromDateTime(parsed);
        }

        badTime = true;
        return null;
    }

    private static string TrimOrEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
}

/// <summary>
/// Parses flat tabular CSV, .xlsx, and .xls attendance files and provides CSV line parsing and template generation.
/// </summary>
public sealed class TabularAttendanceFileParser : IAttendanceFileParser
{
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "MM/dd/yyyy", "M/d/yyyy", "dd/MM/yyyy", "d/M/yyyy",
        "yyyy/MM/dd", "MMM d, yyyy", "MMMM d, yyyy", "dd-MMM-yyyy"
    ];

    static TabularAttendanceFileParser()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static string GenerateSampleCsvTemplate()
    {
        var sb = new StringBuilder();
        sb.AppendLine("EmployeeCode,Name,Date,AmIn,AmOut,PmIn,PmOut,OtIn,OtOut,Remarks");
        sb.AppendLine("EMP-2026-001,Bernadette Balagot,2026-05-01,07:55 AM,12:00 PM,01:00 PM,05:00 PM,05:30 PM,07:00 PM,\"Withston Street, Warehouse\"");
        sb.AppendLine("EMP-2026-002,John Doe,2026-05-01,08:18 AM,12:00 PM,01:00 PM,05:00 PM,,,\"Withston Street, Warehouse\"");
        sb.AppendLine("EMP-2026-003,Maria Santos,2026-05-01,07:50 AM,12:00 PM,01:00 PM,05:00 PM,,,\"HQ Building, Floor 3\"");
        sb.AppendLine("EMP-2026-004,Angelo Reyes,2026-05-01,08:12 AM,12:00 PM,01:00 PM,05:45 PM,,,\"Server Wing, HQ\"");
        sb.AppendLine("EMP-2026-005,Liza Cruz,2026-05-01,,,,,,,\"Finance Office, HQ\"");
        return sb.ToString();
    }

    public static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        result.Add(current.ToString());
        return result;
    }

    public bool CanParse(string fileName, ReadOnlyMemory<byte> rawBytes)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext is ".csv" or ".xlsx" or ".xls";
    }

    public IReadOnlyList<ExtractedAttendanceRow> Parse(string fileName, ReadOnlyMemory<byte> rawBytes)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext == ".csv"
            ? ParseCsv(rawBytes)
            : ParseExcelTabular(rawBytes);
    }

    private static List<ExtractedAttendanceRow> ParseCsv(ReadOnlyMemory<byte> rawBytes)
    {
        using var stream = new MemoryStream(rawBytes.ToArray(), writable: false);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        string? headerLine = reader.ReadLine();
        if (string.IsNullOrWhiteSpace(headerLine))
        {
            return [];
        }

        Dictionary<string, int> colMap = BuildColumnMap(ParseCsvLine(headerLine));
        var rows = new List<ExtractedAttendanceRow>();
        int lineNumber = 1;

        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            List<string> fields = ParseCsvLine(line);
            rows.Add(BuildRow(lineNumber, null, fields.Cast<object?>().ToList(), colMap));
        }

        return rows;
    }

    private static List<ExtractedAttendanceRow> ParseExcelTabular(ReadOnlyMemory<byte> rawBytes)
    {
        using var stream = new MemoryStream(rawBytes.ToArray(), writable: false);
        using IExcelDataReader reader = ExcelReaderFactory.CreateReader(stream);

        string sheetName = (reader.Name ?? "Sheet1").Trim();
        if (sheetName.Length > 40) sheetName = sheetName[..40];

        if (!reader.Read())
        {
            return [];
        }

        var headers = new List<string>(reader.FieldCount);
        for (int c = 0; c < reader.FieldCount; c++)
        {
            headers.Add(CardReportExcelParser.FormatRawValue(reader.GetValue(c)).Trim());
        }

        Dictionary<string, int> colMap = BuildColumnMap(headers);
        var rows = new List<ExtractedAttendanceRow>();
        int rowNumber = 1;

        while (reader.Read())
        {
            rowNumber++;
            var cells = new List<object?>(reader.FieldCount);
            bool anyNonEmpty = false;
            for (int c = 0; c < reader.FieldCount; c++)
            {
                object? val = reader.GetValue(c);
                if (val is not null && val is not DBNull && !string.IsNullOrWhiteSpace(CardReportExcelParser.FormatRawValue(val)))
                {
                    anyNonEmpty = true;
                }
                cells.Add(val);
            }

            if (!anyNonEmpty)
            {
                continue;
            }

            rows.Add(BuildRow(rowNumber, sheetName, cells, colMap));
        }

        return rows;
    }

    private static ExtractedAttendanceRow BuildRow(
        int rowNumber,
        string? sourceSheet,
        IReadOnlyList<object?> cells,
        Dictionary<string, int> colMap)
    {
        string code = GetString(cells, colMap, "empcode");
        string name = GetString(cells, colMap, "name");
        object? rawDateObj = GetObject(cells, colMap, "date");
        DateOnly? date = ParseDateCell(rawDateObj);

        bool badTime = false;
        TimeOnly? amIn = CardReportExcelParser.ParsePunchCell(GetObject(cells, colMap, "amin"), ref badTime);
        TimeOnly? amOut = CardReportExcelParser.ParsePunchCell(GetObject(cells, colMap, "amout"), ref badTime);
        TimeOnly? pmIn = CardReportExcelParser.ParsePunchCell(GetObject(cells, colMap, "pmin"), ref badTime);
        TimeOnly? pmOut = CardReportExcelParser.ParsePunchCell(GetObject(cells, colMap, "pmout"), ref badTime);
        TimeOnly? otIn = CardReportExcelParser.ParsePunchCell(GetObject(cells, colMap, "otin"), ref badTime);
        TimeOnly? otOut = CardReportExcelParser.ParsePunchCell(GetObject(cells, colMap, "otout"), ref badTime);

        string rawStatus = GetString(cells, colMap, "status").Replace(' ', '_');
        decimal? daysWorked = TryParseDecimal(GetString(cells, colMap, "daysworked"));
        decimal? otHours = TryParseDecimal(GetString(cells, colMap, "overtimehours"));
        decimal? utHours = TryParseDecimal(GetString(cells, colMap, "undertimehours"));
        decimal? lateRaw = TryParseDecimal(GetString(cells, colMap, "lateminutes"));
        int? lateMinutes = lateRaw.HasValue ? (int)Math.Round(lateRaw.Value) : null;
        string remarks = GetString(cells, colMap, "remarks");

        if (code.Length > 50) code = code[..50];
        if (name.Length > 150) name = name[..150];
        if (remarks.Length > 250) remarks = remarks[..250];

        return new ExtractedAttendanceRow(
            RowNumber: rowNumber,
            SourceSheet: sourceSheet,
            EmployeeCode: string.IsNullOrWhiteSpace(code) ? null : code,
            RawEmployeeName: string.IsNullOrWhiteSpace(name) ? null : name,
            AttendanceDate: date,
            AmIn: amIn,
            AmOut: amOut,
            PmIn: pmIn,
            PmOut: pmOut,
            OtIn: otIn,
            OtOut: otOut,
            Remarks: string.IsNullOrWhiteSpace(remarks) ? null : remarks,
            DaysWorked: daysWorked,
            OvertimeHours: otHours,
            UndertimeHours: utHours,
            LateMinutes: lateMinutes,
            RawStatus: string.IsNullOrWhiteSpace(rawStatus) ? null : rawStatus,
            ParseError: null,
            HasBadTime: badTime);
    }

    private static Dictionary<string, int> BuildColumnMap(IReadOnlyList<string> headers)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < headers.Count; i++)
        {
            string norm = new string(headers[i].Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
            string? key = norm switch
            {
                "employeecode" or "employeeid" or "empid" or "code" or "bioid" or "id" => "empcode",
                "name" or "employeename" or "fullname" => "name",
                "attendancedate" or "date" or "workdate" => "date",
                "daysworked" or "days" => "daysworked",
                "overtimehours" or "overtime" or "ot" or "othours" => "overtimehours",
                "undertimehours" or "undertime" or "ut" => "undertimehours",
                "lateminutes" or "late" => "lateminutes",
                "amin" or "clockinam" or "morningin" or "in1" or "timein" or "clockin" or "checkin" => "amin",
                "amout" or "clockoutam" or "morningout" or "out1" => "amout",
                "pmin" or "clockinpm" or "afternoonin" or "in2" => "pmin",
                "pmout" or "clockoutpm" or "afternoonout" or "out2" or "timeout" or "clockout" or "checkout" => "pmout",
                "otin" or "overtimein" or "overtimecheckin" => "otin",
                "otout" or "overtimeout" or "overtimecheckout" => "otout",
                "status" or "attendancestatus" => "status",
                "remarks" or "location" or "notes" => "remarks",
                _ => null
            };

            if (key is not null && !map.ContainsKey(key))
            {
                map[key] = i;
            }
        }
        return map;
    }

    private static object? GetObject(IReadOnlyList<object?> cells, Dictionary<string, int> colMap, string key)
    {
        if (!colMap.TryGetValue(key, out int idx) || idx < 0 || idx >= cells.Count)
        {
            return null;
        }
        return cells[idx];
    }

    private static string GetString(IReadOnlyList<object?> cells, Dictionary<string, int> colMap, string key) =>
        CardReportExcelParser.FormatRawValue(GetObject(cells, colMap, key)).Trim();

    private static DateOnly? ParseDateCell(object? raw)
    {
        if (raw is null or DBNull)
        {
            return null;
        }
        if (raw is DateTime dt && dt.Year > 1900)
        {
            return DateOnly.FromDateTime(dt);
        }

        string text = CardReportExcelParser.FormatRawValue(raw).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        if (DateOnly.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d))
        {
            return d;
        }
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed) && parsed.Year > 1900)
        {
            return DateOnly.FromDateTime(parsed);
        }
        return null;
    }

    private static decimal? TryParseDecimal(string raw) =>
        !string.IsNullOrWhiteSpace(raw) && decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)
            ? value
            : null;
}

/// <summary>Selects CardReportExcelParser for biometric Card Report workbooks, otherwise TabularAttendanceFileParser.</summary>
public sealed class AttendanceFileParserDispatcher
{
    private readonly IReadOnlyList<IAttendanceFileParser> _parsers;

    public AttendanceFileParserDispatcher(IEnumerable<IAttendanceFileParser>? parsers = null)
    {
        _parsers = parsers?.ToList() ?? [new CardReportExcelParser(), new TabularAttendanceFileParser()];
    }

    public IReadOnlyList<ExtractedAttendanceRow> Parse(string fileName, ReadOnlyMemory<byte> rawBytes)
    {
        foreach (IAttendanceFileParser parser in _parsers)
        {
            if (parser.CanParse(fileName, rawBytes))
            {
                return parser.Parse(fileName, rawBytes);
            }
        }

        throw new InvalidOperationException("Unsupported file format. Please upload an Excel (.xls, .xlsx) or CSV (.csv) attendance file.");
    }
}
