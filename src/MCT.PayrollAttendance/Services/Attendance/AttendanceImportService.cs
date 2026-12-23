using System.Globalization;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services.Attendance;

public sealed record AttendanceImportRowError(
    int RowNumber,
    string EmployeeCode,
    string Reason);

public sealed record AttendanceImportSummary(
    long AttendanceFileId,
    string FileName,
    int ImportedCount,
    int FailedCount,
    IReadOnlyList<AttendanceImportRowError> RowErrors);

public interface IAttendanceImportService
{
    Task<ServiceResult<AttendanceImportSummary>> ImportAsync(
        string? sessionToken,
        long companyId,
        long? payrollPeriodId,
        string filePath,
        CancellationToken ct = default);

    Task<ServiceResult<IReadOnlyList<AttendanceRecord>>> ListByCompanyAsync(
        string? sessionToken,
        long companyId,
        bool isActiveCompanyContext = false,
        CancellationToken ct = default);
}

/// <summary>
/// PostgreSQL-backed attendance import and query service supporting .xlsx (ClosedXML) and .csv
/// with strict per-row ActiveCompanyId and ACTIVE EMPLOYEE isolation.
/// </summary>
public sealed class AttendanceImportService : IAttendanceImportService
{
    public const string AuditModuleAttendance = "ATTENDANCE";

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "MM/dd/yyyy", "M/d/yyyy", "dd/MM/yyyy", "d/M/yyyy",
        "yyyy/MM/dd", "MMM d, yyyy", "MMMM d, yyyy", "dd-MMM-yyyy"
    ];

    private readonly IAuthorizationService _authorizationService;
    private readonly Func<PayrollDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;

    public AttendanceImportService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null,
        TimeProvider? timeProvider = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ServiceResult<AttendanceImportSummary>> ImportAsync(
        string? sessionToken,
        long companyId,
        long? payrollPeriodId,
        string filePath,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AttendanceImportSummary>.FromAuthorizationFailure(auth);
        }

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return ServiceResult<AttendanceImportSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "The selected attendance file could not be found.");
        }

        string extension = Path.GetExtension(filePath).ToLowerInvariant();
        if (extension is not ".xlsx" and not ".csv")
        {
            return ServiceResult<AttendanceImportSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "Unsupported file format. Please upload an Excel (.xlsx) or CSV (.csv) attendance file.");
        }

        List<ParsedRow> parsedRows;
        try
        {
            parsedRows = extension == ".xlsx"
                ? ParseXlsxRows(filePath)
                : ParseCsvRows(filePath);
        }
        catch (Exception ex)
        {
            return ServiceResult<AttendanceImportSummary>.Fail(
                ServiceErrorCode.ValidationError,
                $"Unable to parse attendance file: {ex.Message}");
        }

        if (parsedRows.Count == 0)
        {
            return ServiceResult<AttendanceImportSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "The attendance file contains no data rows.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        long resolvedPeriodId = await ResolveOrCreatePayrollPeriodAsync(
            db,
            companyId,
            payrollPeriodId,
            parsedRows.FirstOrDefault(r => r.AttendanceDate.HasValue)?.AttendanceDate ?? DateOnly.FromDateTime(now.UtcDateTime),
            now,
            ct);

        var fileEntity = new AttendanceFileEntity
        {
            CompanyId = companyId,
            PayrollPeriodId = resolvedPeriodId,
            FileName = Path.GetFileName(filePath),
            Status = "COMMITTED",
            UploadedBy = auth.Actor.EmployeeId,
            UploadedAt = now
        };
        db.AttendanceFiles.Add(fileEntity);
        await db.SaveChangesAsync(ct);

        // Load all employees referenced by code in a single query.
        var distinctCodes = parsedRows
            .Where(r => !string.IsNullOrWhiteSpace(r.EmployeeCode))
            .Select(r => r.EmployeeCode!.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();

        var employeesByCode = await db.Employees
            .AsNoTracking()
            .Where(e => distinctCodes.Contains(e.EmployeeCode.ToLower()))
            .ToDictionaryAsync(e => e.EmployeeCode.Trim().ToLowerInvariant(), ct);

        int importedCount = 0;
        var rowErrors = new List<AttendanceImportRowError>();

        foreach (var row in parsedRows)
        {
            string codeRaw = (row.EmployeeCode ?? string.Empty).Trim();
            string codeKey = codeRaw.ToLowerInvariant();

            string? errorReason = null;
            EmployeeEntity? matched = null;

            if (string.IsNullOrWhiteSpace(codeRaw))
            {
                errorReason = "Missing employee_code.";
            }
            else if (!row.AttendanceDate.HasValue)
            {
                errorReason = "Missing or invalid attendance_date.";
            }
            else if (!employeesByCode.TryGetValue(codeKey, out matched))
            {
                errorReason = $"Unknown employee code '{codeRaw}'.";
            }
            else if (!string.Equals(matched.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
            {
                errorReason = $"Employee '{codeRaw}' is not a regular EMPLOYEE record.";
            }
            else if (matched.CompanyId != companyId)
            {
                errorReason = $"Employee '{codeRaw}' belongs to a different company.";
            }
            else if (!string.Equals(matched.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                errorReason = $"Employee '{codeRaw}' is {matched.Status} and cannot be imported.";
            }

            if (errorReason is not null)
            {
                db.AttendanceImports.Add(new AttendanceImportEntity
                {
                    AttendanceFileId = fileEntity.AttendanceFileId,
                    RowNumber = row.RowNumber,
                    EmployeeCode = string.IsNullOrWhiteSpace(codeRaw) ? null : codeRaw,
                    AttendanceDate = row.AttendanceDate,
                    DaysWorked = row.DaysWorked,
                    OvertimeHours = row.OvertimeHours,
                    UndertimeHours = row.UndertimeHours,
                    MatchedEmployeeId = matched?.EmployeeId,
                    Status = "ERROR",
                    ErrorMessage = errorReason.Length <= 250 ? errorReason : errorReason[..250]
                });

                rowErrors.Add(new AttendanceImportRowError(row.RowNumber, codeRaw, errorReason));
                continue;
            }

            var importEntity = new AttendanceImportEntity
            {
                AttendanceFileId = fileEntity.AttendanceFileId,
                RowNumber = row.RowNumber,
                EmployeeCode = matched!.EmployeeCode,
                AttendanceDate = row.AttendanceDate,
                DaysWorked = row.DaysWorked,
                OvertimeHours = row.OvertimeHours,
                UndertimeHours = row.UndertimeHours,
                MatchedEmployeeId = matched.EmployeeId,
                Status = "COMMITTED",
                ErrorMessage = null
            };
            db.AttendanceImports.Add(importEntity);
            await db.SaveChangesAsync(ct);

            DateOnly attDate = row.AttendanceDate!.Value;
            AttendanceEntity? existing = await db.AttendanceRecords
                .FirstOrDefaultAsync(a => a.EmployeeId == matched.EmployeeId && a.AttendanceDate == attDate, ct);

            string dbStatus = NormalizeAttendanceStatus(row.Status, row.DaysWorked);

            if (existing is null)
            {
                db.AttendanceRecords.Add(new AttendanceEntity
                {
                    EmployeeId = matched.EmployeeId,
                    CompanyId = companyId,
                    AttendanceDate = attDate,
                    AttendanceStatus = dbStatus,
                    IsProjected = false,
                    DaysWorked = Math.Clamp(row.DaysWorked, 0m, 1m),
                    OvertimeHours = Math.Max(0m, row.OvertimeHours),
                    UndertimeHours = Math.Max(0m, row.UndertimeHours),
                    LateMinutes = Math.Max(0, row.LateMinutes),
                    ImportId = importEntity.ImportId,
                    Remarks = row.Remarks,
                    RecordedBy = auth.Actor.EmployeeId,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
            else
            {
                existing.CompanyId = companyId;
                existing.AttendanceStatus = dbStatus;
                existing.DaysWorked = Math.Clamp(row.DaysWorked, 0m, 1m);
                existing.OvertimeHours = Math.Max(0m, row.OvertimeHours);
                existing.UndertimeHours = Math.Max(0m, row.UndertimeHours);
                existing.LateMinutes = Math.Max(0, row.LateMinutes);
                existing.ImportId = importEntity.ImportId;
                existing.Remarks = row.Remarks;
                existing.RecordedBy = auth.Actor.EmployeeId;
                existing.UpdatedAt = now;
            }

            importedCount++;
        }

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = "IMPORT",
            TableName = "attendance_files",
            RecordId = fileEntity.AttendanceFileId,
            OldValues = null,
            NewValues = JsonSerializer.Serialize(new
            {
                file_name = fileEntity.FileName,
                imported_count = importedCount,
                failed_count = rowErrors.Count
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<AttendanceImportSummary>.Ok(
            new AttendanceImportSummary(
                fileEntity.AttendanceFileId,
                fileEntity.FileName,
                importedCount,
                rowErrors.Count,
                rowErrors),
            auth);
    }

    public async Task<ServiceResult<IReadOnlyList<AttendanceRecord>>> ListByCompanyAsync(
        string? sessionToken,
        long companyId,
        bool isActiveCompanyContext = false,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            isActiveCompanyContext: isActiveCompanyContext,
            ct: ct);

        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<IReadOnlyList<AttendanceRecord>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        var entities = await db.AttendanceRecords
            .AsNoTracking()
            .Include(a => a.Employee)
            .Include(a => a.Company)
            .Where(a => a.CompanyId == companyId && a.Employee.Role == AuthRepository.RoleEmployee)
            .OrderByDescending(a => a.AttendanceDate)
            .ThenBy(a => a.Employee.EmployeeName)
            .ToListAsync(ct);

        IReadOnlyList<AttendanceRecord> records = entities.Select(a =>
        {
            string uiStatus = a.AttendanceStatus switch
            {
                "ABSENT" => "Absent",
                "HALF_DAY" => "Late",
                "UNCONFIRMED" => "Late",
                _ => a.LateMinutes > 0 ? "Late" : "Early"
            };

            return new AttendanceRecord(
                EmployeeId: a.Employee.EmployeeCode,
                Initials: EmployeeDirectoryService.ComputeInitials(a.Employee.EmployeeName),
                EmployeeName: a.Employee.EmployeeName,
                Role: a.Employee.Department ?? "Staff",
                Company: a.Company.CompanyName,
                Date: a.AttendanceDate.ToDateTime(TimeOnly.MinValue),
                AmIn: a.DaysWorked > 0 ? new TimeSpan(8, a.LateMinutes, 0) : null,
                AmOut: a.DaysWorked > 0 ? new TimeSpan(12, 0, 0) : null,
                PmIn: a.DaysWorked > 0.5m ? new TimeSpan(13, 0, 0) : null,
                PmOut: a.DaysWorked > 0.5m ? new TimeSpan(17, 0, 0).Add(TimeSpan.FromHours((double)a.OvertimeHours)) : null,
                OvertimeMinutes: (int)Math.Round(a.OvertimeHours * 60m),
                LateMinutes: a.LateMinutes,
                WorkedHours: Math.Round((double)(a.DaysWorked * 8m + a.OvertimeHours), 2),
                Location: a.Remarks ?? "Imported Attendance",
                Status: uiStatus,
                Source: a.ImportId.HasValue ? "Excel / CSV Import" : "Manual",
                DaysWorked: a.DaysWorked,
                UndertimeMinutes: (int)Math.Round(a.UndertimeHours * 60m));
        }).ToList();

        return ServiceResult<IReadOnlyList<AttendanceRecord>>.Ok(records, auth);
    }

    private sealed record ParsedRow(
        int RowNumber,
        string? EmployeeCode,
        DateOnly? AttendanceDate,
        decimal DaysWorked,
        decimal OvertimeHours,
        decimal UndertimeHours,
        int LateMinutes,
        string? Status,
        string? Remarks);

    private static List<ParsedRow> ParseXlsxRows(string filePath)
    {
        using var workbook = new XLWorkbook(filePath);
        IXLWorksheet sheet = workbook.Worksheets.First();
        IXLRange? range = sheet.RangeUsed();
        if (range is null)
        {
            return [];
        }

        int firstRow = range.FirstRow().RowNumber();
        int lastRow = range.LastRow().RowNumber();
        int firstCol = range.FirstColumn().ColumnNumber();
        int lastCol = range.LastColumn().ColumnNumber();

        var headers = new List<string>();
        for (int col = firstCol; col <= lastCol; col++)
        {
            headers.Add(sheet.Cell(firstRow, col).GetFormattedString().Trim());
        }

        var colMap = BuildColumnMap(headers);
        var rows = new List<ParsedRow>();

        for (int r = firstRow + 1; r <= lastRow; r++)
        {
            var values = new List<string>();
            bool anyNonEmpty = false;
            for (int col = firstCol; col <= lastCol; col++)
            {
                IXLCell cell = sheet.Cell(r, col);
                string text = cell.DataType == XLDataType.DateTime
                    ? cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : cell.GetFormattedString().Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    anyNonEmpty = true;
                }
                values.Add(text);
            }

            if (!anyNonEmpty)
            {
                continue;
            }

            rows.Add(BuildParsedRow(r, values, colMap));
        }

        return rows;
    }

    private static List<ParsedRow> ParseCsvRows(string filePath)
    {
        using var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string? headerLine = reader.ReadLine();
        if (string.IsNullOrWhiteSpace(headerLine))
        {
            return [];
        }

        var colMap = BuildColumnMap(AttendanceCsvImportService.ParseCsvLine(headerLine));
        var rows = new List<ParsedRow>();
        int lineNumber = 1;

        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var fields = AttendanceCsvImportService.ParseCsvLine(line);
            rows.Add(BuildParsedRow(lineNumber, fields, colMap));
        }

        return rows;
    }

    private static ParsedRow BuildParsedRow(int rowNumber, IReadOnlyList<string> fields, Dictionary<string, int> colMap)
    {
        string code = GetField(fields, colMap, "empcode");
        string rawDate = GetField(fields, colMap, "date");
        DateOnly? date = TryParseDateOnly(rawDate);

        string rawStatus = GetField(fields, colMap, "status");
        decimal daysWorked = ParseDecimal(GetField(fields, colMap, "daysworked"), defaultValue: -1m);
        if (daysWorked < 0m)
        {
            daysWorked = rawStatus.Equals("ABSENT", StringComparison.OrdinalIgnoreCase) ? 0m
                : rawStatus.Equals("HALF_DAY", StringComparison.OrdinalIgnoreCase) ? 0.5m
                : 1m;
        }

        decimal otHours = ParseDecimal(GetField(fields, colMap, "overtimehours"), 0m);
        decimal utHours = ParseDecimal(GetField(fields, colMap, "undertimehours"), 0m);
        int lateMinutes = (int)Math.Round(ParseDecimal(GetField(fields, colMap, "lateminutes"), 0m));
        string? remarks = GetField(fields, colMap, "remarks");

        return new ParsedRow(
            rowNumber,
            code,
            date,
            daysWorked,
            otHours,
            utHours,
            lateMinutes,
            string.IsNullOrWhiteSpace(rawStatus) ? null : rawStatus,
            string.IsNullOrWhiteSpace(remarks) ? null : remarks);
    }

    private static Dictionary<string, int> BuildColumnMap(IReadOnlyList<string> headers)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < headers.Count; i++)
        {
            string norm = new string(headers[i].Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
            string? key = norm switch
            {
                "employeecode" or "employeeid" or "empid" or "code" or "bioid" => "empcode",
                "attendancedate" or "date" or "workdate" => "date",
                "daysworked" or "days" => "daysworked",
                "overtimehours" or "overtime" or "ot" or "othours" => "overtimehours",
                "undertimehours" or "undertime" or "ut" => "undertimehours",
                "lateminutes" or "late" => "lateminutes",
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

    private static string GetField(IReadOnlyList<string> fields, Dictionary<string, int> colMap, string key)
    {
        if (!colMap.TryGetValue(key, out int idx) || idx < 0 || idx >= fields.Count)
        {
            return string.Empty;
        }
        return fields[idx].Trim();
    }

    private static DateOnly? TryParseDateOnly(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (DateOnly.TryParseExact(raw.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            return d;
        }

        if (DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            return DateOnly.FromDateTime(dt);
        }

        return null;
    }

    private static decimal ParseDecimal(string raw, decimal defaultValue)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return defaultValue;
        }

        return decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)
            ? value
            : defaultValue;
    }

    private static string NormalizeAttendanceStatus(string? rawStatus, decimal daysWorked)
    {
        string upper = (rawStatus ?? string.Empty).Trim().ToUpperInvariant();
        if (upper is "PRESENT" or "ABSENT" or "HALF_DAY" or "UNCONFIRMED")
        {
            return upper;
        }

        if (daysWorked <= 0m) return "ABSENT";
        if (daysWorked < 1m) return "HALF_DAY";
        return "PRESENT";
    }

    private static async Task<long> ResolveOrCreatePayrollPeriodAsync(
        PayrollDbContext db,
        long companyId,
        long? requestedPeriodId,
        DateOnly referenceDate,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (requestedPeriodId.HasValue && requestedPeriodId.Value > 0)
        {
            bool exists = await db.PayrollPeriods
                .AsNoTracking()
                .AnyAsync(p => p.PayrollPeriodId == requestedPeriodId.Value
                    && (p.CompanyId == null || p.CompanyId == companyId), ct);
            if (exists)
            {
                return requestedPeriodId.Value;
            }
        }

        SettingHistory settings = await SettingHistory.LoadAsync(db, companyId, ct);
        PayrollPeriod period = PaySchedule.ForDate(referenceDate, settings);
        short year = (short)period.Start.Year;
        short month = (short)period.Start.Month;
        short cutoff = (short)period.Cutoff;

        // Prefer the company's own period; reuse an older shared one only when its dates still match.
        PayrollPeriodEntity? existing = await db.PayrollPeriods
            .Where(p => p.PeriodYear == year && p.PeriodMonth == month && p.Cutoff == cutoff
                && p.StartDate == period.Start && p.EndDate == period.End
                && (p.CompanyId == companyId || p.CompanyId == null))
            .OrderBy(p => p.CompanyId == null)
            .FirstOrDefaultAsync(ct);

        if (existing is not null)
        {
            return existing.PayrollPeriodId;
        }

        var created = new PayrollPeriodEntity
        {
            CompanyId = companyId,
            PeriodName = $"{period.Start.ToString("MMM yyyy", CultureInfo.InvariantCulture)} - {(cutoff == 1 ? "1st Half" : "2nd Half")}",
            PeriodYear = year,
            PeriodMonth = month,
            Cutoff = cutoff,
            StartDate = period.Start,
            EndDate = period.End,
            PayDate = period.PayDate,
            CreatedAt = now
        };

        db.PayrollPeriods.Add(created);
        await db.SaveChangesAsync(ct);
        return created.PayrollPeriodId;
    }
}
