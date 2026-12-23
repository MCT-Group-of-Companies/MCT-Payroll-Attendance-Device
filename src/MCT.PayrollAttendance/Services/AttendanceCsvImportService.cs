using System.Globalization;
using System.Text;
using MCT.PayrollAttendance.Models;

namespace MCT.PayrollAttendance.Services;

public sealed record AttendanceImportResult(
    IReadOnlyList<AttendanceRecord> Records,
    int ImportedCount,
    int SkippedCount,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Parses daily summary CSV exports from biometrics attendance hardware and computes
/// Late, Early, Overtime, and WorkedHours against the configured shift schedule.
/// </summary>
public static class AttendanceCsvImportService
{
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd",
        "MM/dd/yyyy",
        "M/d/yyyy",
        "dd/MM/yyyy",
        "d/M/yyyy",
        "yyyy/MM/dd",
        "MMM d, yyyy",
        "MMMM d, yyyy",
        "dd-MMM-yyyy"
    ];

    private static readonly string[] TimeFormats =
    [
        "h:mm tt",
        "hh:mm tt",
        "H:mm",
        "HH:mm",
        "H:mm:ss",
        "HH:mm:ss",
        "h:mm:ss tt"
    ];

    public static AttendanceImportResult ImportFromFile(
        string filePath,
        ShiftScheduleConfig? schedule = null,
        IEnumerable<EmployeeRecord>? employees = null)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Attendance CSV file not found.", filePath);
        }

        using var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return ImportFromReader(reader, schedule, employees);
    }

    public static AttendanceImportResult ImportFromCsvContent(
        string csvContent,
        ShiftScheduleConfig? schedule = null,
        IEnumerable<EmployeeRecord>? employees = null)
    {
        using var reader = new StringReader(csvContent);
        return ImportFromReader(reader, schedule, employees);
    }

    public static AttendanceImportResult ImportFromReader(
        TextReader reader,
        ShiftScheduleConfig? schedule = null,
        IEnumerable<EmployeeRecord>? employees = null)
    {
        schedule ??= ShiftScheduleConfig.Standard;
        var directory = (employees ?? EmployeeDirectoryService.CreateDefaultEmployees()).ToList();

        var records = new List<AttendanceRecord>();
        var warnings = new List<string>();
        int skipped = 0;

        string? headerLine = reader.ReadLine();
        if (string.IsNullOrWhiteSpace(headerLine))
        {
            return new AttendanceImportResult(records, 0, 0, ["CSV file is empty."]);
        }

        var headers = ParseCsvLine(headerLine);
        var colMap = BuildColumnMap(headers);

        if (!colMap.ContainsKey("name") && !colMap.ContainsKey("empid"))
        {
            return new AttendanceImportResult(
                records,
                0,
                0,
                ["CSV header must include an Employee ID or Employee Name column (e.g., EmployeeId, Name, Date, AmIn, AmOut, PmIn, PmOut)."]);
        }

        int lineNumber = 1;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var fields = ParseCsvLine(line);
            try
            {
                var record = ParseRow(fields, colMap, schedule, directory, lineNumber, warnings);
                if (record is not null)
                {
                    records.Add(record);
                }
                else
                {
                    skipped++;
                }
            }
            catch (Exception ex)
            {
                skipped++;
                warnings.Add($"Row {lineNumber}: {ex.Message}");
            }
        }

        return new AttendanceImportResult(records, records.Count, skipped, warnings);
    }

    public static string GenerateSampleCsvTemplate()
    {
        var sb = new StringBuilder();
        sb.AppendLine("EmployeeId,Name,Company,Role,Date,AmIn,AmOut,PmIn,PmOut,Location,Status");
        sb.AppendLine("EMP-2026-001,Bernadette Balagot,MCT Hotel,Supervisor,2026-05-01,07:55 AM,12:00 PM,01:00 PM,06:30 PM,\"Withston Street, Warehouse\",");
        sb.AppendLine("EMP-2026-002,John Doe,MCT Hotel,Front Desk Lead,2026-05-01,08:18 AM,12:00 PM,01:00 PM,05:00 PM,\"Withston Street, Warehouse\",");
        sb.AppendLine("EMP-2026-003,Maria Santos,MCT Corp,HR Specialist,2026-05-01,07:50 AM,12:00 PM,01:00 PM,05:00 PM,\"HQ Building, Floor 3\",");
        sb.AppendLine("EMP-2026-004,Angelo Reyes,MCT Tech,IT Administrator,2026-05-01,08:12 AM,12:00 PM,01:00 PM,05:45 PM,\"Server Wing, HQ\",");
        sb.AppendLine("EMP-2026-005,Liza Cruz,MCT Corp,Payroll Officer,2026-05-01,,,,,\"Finance Office, HQ\",Absent");
        return sb.ToString();
    }

    private static AttendanceRecord? ParseRow(
        IReadOnlyList<string> fields,
        Dictionary<string, int> colMap,
        ShiftScheduleConfig schedule,
        IReadOnlyList<EmployeeRecord> directory,
        int lineNumber,
        List<string> warnings)
    {
        string rawEmpId = GetField(fields, colMap, "empid");
        string rawName = GetField(fields, colMap, "name");

        if (string.IsNullOrWhiteSpace(rawEmpId) && string.IsNullOrWhiteSpace(rawName))
        {
            warnings.Add($"Row {lineNumber}: Missing both EmployeeId and Name; row skipped.");
            return null;
        }

        EmployeeRecord? matchedEmployee = null;
        if (!string.IsNullOrWhiteSpace(rawEmpId))
        {
            matchedEmployee = directory.FirstOrDefault(e =>
                e.EmployeeId.Equals(rawEmpId, StringComparison.OrdinalIgnoreCase));
        }
        if (matchedEmployee is null && !string.IsNullOrWhiteSpace(rawName))
        {
            matchedEmployee = directory.FirstOrDefault(e =>
                e.FullName.Equals(rawName, StringComparison.OrdinalIgnoreCase));
        }

        string empId = !string.IsNullOrWhiteSpace(rawEmpId)
            ? rawEmpId
            : matchedEmployee?.EmployeeId ?? $"BIO-{lineNumber:D3}";
        string name = !string.IsNullOrWhiteSpace(rawName)
            ? rawName
            : matchedEmployee?.FullName ?? empId;
        string company = GetFieldOrFallback(fields, colMap, "company", matchedEmployee?.Company ?? "MCT Corp");
        string role = GetFieldOrFallback(fields, colMap, "role", matchedEmployee?.Position ?? "Staff");
        string initials = matchedEmployee?.Initials ?? EmployeeDirectoryService.ComputeInitials(name);
        string location = GetFieldOrFallback(fields, colMap, "location", "Biometric Terminal");

        string rawDate = GetField(fields, colMap, "date");
        DateTime date = DateTime.Today;
        if (!string.IsNullOrWhiteSpace(rawDate))
        {
            if (!TryParseDate(rawDate, out date))
            {
                warnings.Add($"Row {lineNumber}: Unrecognized date '{rawDate}'; row skipped.");
                return null;
            }
        }

        TimeSpan? amIn = TryParseTimeOrNull(GetField(fields, colMap, "amin"));
        TimeSpan? amOut = TryParseTimeOrNull(GetField(fields, colMap, "amout"));
        TimeSpan? pmIn = TryParseTimeOrNull(GetField(fields, colMap, "pmin"));
        TimeSpan? pmOut = TryParseTimeOrNull(GetField(fields, colMap, "pmout"));

        // Support combined AM/PM window columns if individual columns weren't provided
        if (amIn is null && amOut is null && colMap.ContainsKey("clockam"))
        {
            (amIn, amOut) = ParseWindow(GetField(fields, colMap, "clockam"));
        }
        if (pmIn is null && pmOut is null && colMap.ContainsKey("clockpm"))
        {
            (pmIn, pmOut) = ParseWindow(GetField(fields, colMap, "clockpm"));
        }

        string rawStatus = GetField(fields, colMap, "status");
        bool isExplicitAbsentOrLeave = rawStatus.Equals("Absent", StringComparison.OrdinalIgnoreCase)
            || rawStatus.Equals("Leave", StringComparison.OrdinalIgnoreCase)
            || rawStatus.Equals("On Leave", StringComparison.OrdinalIgnoreCase);

        int lateMinutes = 0;
        int undertimeMinutes = 0;
        int overtimeMinutes = 0;
        double workedHours = 0;
        string status;

        if (isExplicitAbsentOrLeave)
        {
            status = rawStatus.Equals("Leave", StringComparison.OrdinalIgnoreCase) ? "On Leave" :
                     rawStatus.Equals("On Leave", StringComparison.OrdinalIgnoreCase) ? "On Leave" : "Absent";
        }
        else if (amIn is null && amOut is null && pmIn is null && pmOut is null)
        {
            status = "Absent";
        }
        else
        {
            (workedHours, lateMinutes, undertimeMinutes, overtimeMinutes, status) =
                ComputeMetricsForTimes(amIn, amOut, pmIn, pmOut, schedule);

            if (overtimeMinutes == 0 && colMap.ContainsKey("overtime"))
            {
                overtimeMinutes = ParseOvertimeMinutes(GetField(fields, colMap, "overtime"));
            }
        }

        return new AttendanceRecord(
            EmployeeId: empId,
            Initials: initials,
            EmployeeName: name,
            Role: role,
            Company: company,
            Date: date.Date,
            AmIn: amIn,
            AmOut: amOut,
            PmIn: pmIn,
            PmOut: pmOut,
            OvertimeMinutes: overtimeMinutes,
            LateMinutes: lateMinutes,
            WorkedHours: Math.Round(workedHours, 2),
            Location: location,
            Status: status,
            Source: "Biometrics CSV",
            UndertimeMinutes: undertimeMinutes);
    }

    public static (double WorkedHours, int LateMinutes, int UndertimeMinutes, int OvertimeMinutes, string SuggestedStatus)
        ComputeMetricsForTimes(
            TimeSpan? amIn,
            TimeSpan? amOut,
            TimeSpan? pmIn,
            TimeSpan? pmOut,
            ShiftScheduleConfig schedule)
    {
        double workedHours = ComputeWorkedHours(amIn, amOut, pmIn, pmOut);
        int lateMinutes = 0;
        int undertimeMinutes = 0;
        int overtimeMinutes = 0;

        var amGraceCutoff = schedule.AmStart.Add(TimeSpan.FromMinutes(schedule.GracePeriodMinutes));
        var pmGraceCutoff = schedule.PmStart.Add(TimeSpan.FromMinutes(schedule.GracePeriodMinutes));

        if (amIn is not null && amIn.Value > amGraceCutoff)
        {
            lateMinutes = (int)Math.Round((amIn.Value - schedule.AmStart).TotalMinutes);
        }
        else if (amIn is null && pmIn is not null && pmIn.Value > pmGraceCutoff)
        {
            lateMinutes = (int)Math.Round((pmIn.Value - schedule.PmStart).TotalMinutes);
        }

        if (amOut is not null && amOut.Value < schedule.AmEnd)
        {
            undertimeMinutes += (int)Math.Round((schedule.AmEnd - amOut.Value).TotalMinutes);
        }
        if (pmOut is not null && pmOut.Value < schedule.PmEnd)
        {
            undertimeMinutes += (int)Math.Round((schedule.PmEnd - pmOut.Value).TotalMinutes);
        }

        if (pmOut is not null && pmOut.Value > schedule.PmEnd)
        {
            overtimeMinutes = (int)Math.Round((pmOut.Value - schedule.PmEnd).TotalMinutes);
        }

        string status = lateMinutes > 0 ? "Late" : "Early";
        return (Math.Round(workedHours, 2), lateMinutes, undertimeMinutes, overtimeMinutes, status);
    }

    private static double ComputeWorkedHours(TimeSpan? amIn, TimeSpan? amOut, TimeSpan? pmIn, TimeSpan? pmOut)
    {
        double total = 0;
        if (amIn is not null && amOut is not null && amOut > amIn)
        {
            total += (amOut.Value - amIn.Value).TotalHours;
        }
        if (pmIn is not null && pmOut is not null && pmOut > pmIn)
        {
            total += (pmOut.Value - pmIn.Value).TotalHours;
        }

        // Fallback if hardware only recorded first-in (AmIn) and last-out (PmOut) without lunch punches
        if (total <= 0 && amIn is not null && pmOut is not null && pmOut > amIn)
        {
            double span = (pmOut.Value - amIn.Value).TotalHours;
            total = span > 5.0 ? span - 1.0 : span;
        }

        return Math.Max(0, total);
    }

    private static Dictionary<string, int> BuildColumnMap(IReadOnlyList<string> headers)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < headers.Count; i++)
        {
            string norm = NormalizeHeader(headers[i]);
            string? canonical = norm switch
            {
                "employeeid" or "empid" or "bioid" or "biometricid" or "id" => "empid",
                "name" or "employeename" or "fullname" or "employee" => "name",
                "company" or "branch" or "organization" => "company",
                "role" or "position" or "department" => "role",
                "date" or "startdate" or "workdate" or "attendancedate" => "date",
                "amin" or "clockinam" or "morningin" or "in1" or "timein" => "amin",
                "amout" or "clockoutam" or "morningout" or "out1" => "amout",
                "pmin" or "clockinpm" or "afternoonin" or "in2" => "pmin",
                "pmout" or "clockoutpm" or "afternoonout" or "out2" or "timeout" => "pmout",
                "clockwindowam" or "clockinclockoutam" => "clockam",
                "clockwindowpm" or "clockinclockoutpm" => "clockpm",
                "location" or "device" or "terminal" or "site" => "location",
                "overtime" or "ot" => "overtime",
                "status" => "status",
                _ => null
            };

            if (canonical is not null && !map.ContainsKey(canonical))
            {
                map[canonical] = i;
            }
        }
        return map;
    }

    private static string NormalizeHeader(string header)
    {
        var sb = new StringBuilder(header.Length);
        foreach (char c in header)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        return sb.ToString();
    }

    private static string GetField(IReadOnlyList<string> fields, Dictionary<string, int> colMap, string key)
    {
        if (!colMap.TryGetValue(key, out int idx) || idx < 0 || idx >= fields.Count)
        {
            return string.Empty;
        }
        return fields[idx].Trim();
    }

    private static string GetFieldOrFallback(IReadOnlyList<string> fields, Dictionary<string, int> colMap, string key, string fallback)
    {
        string value = GetField(fields, colMap, key);
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static bool TryParseDate(string raw, out DateTime date)
    {
        if (DateTime.TryParseExact(raw.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }
        return DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static TimeSpan? TryParseTimeOrNull(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "-" || raw == "--")
        {
            return null;
        }

        string trimmed = raw.Trim();
        if (DateTime.TryParseExact(trimmed, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out var dt))
        {
            return dt.TimeOfDay;
        }
        if (TimeSpan.TryParse(trimmed, CultureInfo.InvariantCulture, out var ts))
        {
            return ts;
        }
        if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out var dtAny))
        {
            return dtAny.TimeOfDay;
        }
        return null;
    }

    private static (TimeSpan? Start, TimeSpan? End) ParseWindow(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "-")
        {
            return (null, null);
        }

        string[] parts = raw.Split('-', 2, StringSplitOptions.TrimEntries);
        if (parts.Length == 2)
        {
            return (TryParseTimeOrNull(parts[0]), TryParseTimeOrNull(parts[1]));
        }
        return (TryParseTimeOrNull(raw), null);
    }

    private static int ParseOvertimeMinutes(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "-")
        {
            return 0;
        }
        if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mins))
        {
            return Math.Max(0, mins);
        }
        return 0;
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
}
