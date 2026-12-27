using System.Data;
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

/// <summary>A supervisor's correction of one day. Metrics are always recomputed from the punches.</summary>
public sealed record AdjustAttendanceRequest(
    string EmployeeCode,
    DateOnly Date,
    TimeOnly? AmIn,
    TimeOnly? AmOut,
    TimeOnly? PmIn,
    TimeOnly? PmOut,
    string? Remarks);

public interface IAttendanceImportService
{
    Task<ServiceResult<bool>> AdjustAsync(
        string? sessionToken,
        long companyId,
        AdjustAttendanceRequest request,
        CancellationToken ct = default);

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
        DateOnly? from = null,
        DateOnly? to = null,
        string? employeeCode = null,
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

    public Task<ServiceResult<AttendanceImportSummary>> ImportAsync(
        string? sessionToken,
        long companyId,
        long? payrollPeriodId,
        string filePath,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => ImportCoreAsync(sessionToken, companyId, payrollPeriodId, filePath, ct));

    private async Task<ServiceResult<AttendanceImportSummary>> ImportCoreAsync(
        string? sessionToken,
        long companyId,
        long? payrollPeriodId,
        string filePath,
        CancellationToken ct)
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

        // Serializable, so a shift or payroll that changes during the import cannot leave days computed the old way.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        List<(DateOnly Start, DateOnly End)> locked = await PayrollPeriodStore.LockedRangesAsync(db, companyId, ct);

        long resolvedPeriodId = await ResolveOrCreatePayrollPeriodAsync(
            db,
            companyId,
            history,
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
            .Include(e => e.EmployeeCompanies)
            .Where(e => distinctCodes.Contains(e.EmployeeCode.ToLower()))
            .ToDictionaryAsync(e => e.EmployeeCode.Trim().ToLowerInvariant(), ct);

        int importedCount = 0;
        var rowErrors = new List<AttendanceImportRowError>();

        foreach (var parsed in parsedRows)
        {
            ParsedRow row = parsed;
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
            else if (!matched.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
            {
                errorReason = $"Employee '{codeRaw}' belongs to a different company.";
            }
            else if (!string.Equals(matched.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                errorReason = $"Employee '{codeRaw}' is {matched.Status} and cannot be imported.";
            }
            else if (LockedRange(locked, row.AttendanceDate.Value) is { } range)
            {
                errorReason = LockedMessage(range);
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

            ShiftTimes shift = ShiftTimes.Of(shifts.For(matched!.ShiftId));
            row = ApplyPunches(row, shift, history);

            var importEntity = new AttendanceImportEntity
            {
                AttendanceFileId = fileEntity.AttendanceFileId,
                RowNumber = row.RowNumber,
                EmployeeCode = matched.EmployeeCode,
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

            if (existing is null)
            {
                existing = new AttendanceEntity
                {
                    EmployeeId = matched.EmployeeId,
                    AttendanceDate = attDate,
                    CreatedAt = now
                };
                db.AttendanceRecords.Add(existing);
            }

            existing.CompanyId = companyId;
            existing.AttendanceStatus = NormalizeAttendanceStatus(row.Status, row.DaysWorked);
            existing.DaysWorked = Math.Clamp(row.DaysWorked, 0m, 1m);
            existing.OvertimeHours = Math.Max(0m, row.OvertimeHours);
            existing.UndertimeHours = Math.Max(0m, row.UndertimeHours);
            existing.LateMinutes = Math.Max(0, row.LateMinutes);
            existing.NightMinutes = row.NightMinutes;
            existing.ScheduledMinutes = shift.WorkingMinutes;
            (existing.AmIn, existing.AmOut, existing.PmIn, existing.PmOut) = (row.AmIn, row.AmOut, row.PmIn, row.PmOut);
            existing.ImportId = importEntity.ImportId;
            existing.Remarks = row.Remarks;
            existing.RecordedBy = auth.Actor.EmployeeId;
            existing.UpdatedAt = now;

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

    public Task<ServiceResult<bool>> AdjustAsync(
        string? sessionToken,
        long companyId,
        AdjustAttendanceRequest request,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => AdjustCoreAsync(sessionToken, companyId, request, ct));

    private async Task<ServiceResult<bool>> AdjustCoreAsync(
        string? sessionToken,
        long companyId,
        AdjustAttendanceRequest request,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<bool>.FromAuthorizationFailure(auth);
        }

        string? remarks = string.IsNullOrWhiteSpace(request.Remarks) ? null : request.Remarks.Trim();
        if (remarks?.Length > 250)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "The reason must be 250 characters or fewer.");
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        string code = request.EmployeeCode.Trim().ToLower();
        AttendanceEntity? row = await db.AttendanceRecords.Include(a => a.Employee).FirstOrDefaultAsync(
            a => a.CompanyId == companyId && a.AttendanceDate == request.Date && a.Employee.EmployeeCode.ToLower() == code,
            ct);
        if (row is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "This attendance record was not found in the active company.");
        }
        if (LockedRange(await PayrollPeriodStore.LockedRangesAsync(db, companyId, ct), request.Date) is { } range)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.Conflict, LockedMessage(range));
        }

        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        ShiftTimes shift = ShiftTimes.Of((await CompanyShifts.LoadAsync(db, companyId, ct)).For(row.Employee.ShiftId));
        PunchMetrics metrics = PunchMetrics.Compute(
            request.AmIn, request.AmOut, request.PmIn, request.PmOut, shift, PaySchedule.SettingsFor(request.Date, history));
        if (metrics == PunchMetrics.Unconfirmed)
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.ValidationError,
                "Each clock-in needs a clock-out after it. Enter AM In and PM Out for a full day, one pair for a half day, or leave all four blank for absent.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string before = Describe(row);
        metrics.ApplyTo(row);
        row.ScheduledMinutes = shift.WorkingMinutes;
        (row.AmIn, row.AmOut, row.PmIn, row.PmOut) = (request.AmIn, request.AmOut, request.PmIn, request.PmOut);
        row.Remarks = remarks ?? row.Remarks;
        row.RecordedBy = auth.Actor.EmployeeId;
        row.UpdatedAt = now;

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = "UPDATE",
            TableName = "attendance",
            RecordId = row.AttendanceId,
            OldValues = before,
            NewValues = Describe(row),
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
    }

    public async Task<ServiceResult<IReadOnlyList<AttendanceRecord>>> ListByCompanyAsync(
        string? sessionToken,
        long companyId,
        bool isActiveCompanyContext = false,
        DateOnly? from = null,
        DateOnly? to = null,
        string? employeeCode = null,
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
        return ServiceResult<IReadOnlyList<AttendanceRecord>>.Ok(await LoadRecordsAsync(db, companyId, from, to, employeeCode, ct), auth);
    }

    internal static async Task<IReadOnlyList<AttendanceRecord>> LoadRecordsAsync(
        PayrollDbContext db,
        long companyId,
        DateOnly? from,
        DateOnly? to,
        string? employeeCode,
        CancellationToken ct)
    {
        var query = db.AttendanceRecords
            .AsNoTracking()
            .Include(a => a.Employee)
            .Include(a => a.Company)
            .Where(a => a.CompanyId == companyId && a.Employee.Role == AuthRepository.RoleEmployee);
        if (from is { } first)
        {
            query = query.Where(a => a.AttendanceDate >= first);
        }
        if (to is { } last)
        {
            query = query.Where(a => a.AttendanceDate <= last);
        }
        if (employeeCode is not null)
        {
            query = query.Where(a => a.Employee.EmployeeCode == employeeCode);
        }

        var entities = await query
            .OrderByDescending(a => a.AttendanceDate)
            .ThenBy(a => a.Employee.EmployeeName)
            .ToListAsync(ct);

        return entities.Select(a =>
        {
            string uiStatus = a.AttendanceStatus switch
            {
                "ABSENT" => "Absent",
                "HALF_DAY" => "Half Day",
                "UNCONFIRMED" => "Unconfirmed",
                _ => a.LateMinutes > 0 ? "Late" : "Early"
            };

            return new AttendanceRecord(
                EmployeeId: a.Employee.EmployeeCode,
                Initials: EmployeeDirectoryService.ComputeInitials(a.Employee.EmployeeName),
                EmployeeName: a.Employee.EmployeeName,
                Role: "Staff",
                Company: a.Company.CompanyName,
                Date: a.AttendanceDate.ToDateTime(TimeOnly.MinValue),
                AmIn: a.AmIn?.ToTimeSpan(),
                AmOut: a.AmOut?.ToTimeSpan(),
                PmIn: a.PmIn?.ToTimeSpan(),
                PmOut: a.PmOut?.ToTimeSpan(),
                OvertimeMinutes: (int)Math.Round(a.OvertimeHours * 60m),
                LateMinutes: a.LateMinutes,
                WorkedHours: Math.Round((double)(a.DaysWorked * a.ScheduledMinutes / 60m + a.OvertimeHours), 2),
                Location: a.Remarks ?? "Imported Attendance",
                Status: uiStatus,
                Source: a.ImportId.HasValue ? "Excel / CSV Import" : "Manual",
                DaysWorked: a.DaysWorked,
                NightMinutes: a.NightMinutes,
                UndertimeMinutes: (int)Math.Round(a.UndertimeHours * 60m),
                ScheduledMinutes: a.ScheduledMinutes);
        }).ToList();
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
        string? Remarks,
        TimeOnly? AmIn = null,
        TimeOnly? AmOut = null,
        TimeOnly? PmIn = null,
        TimeOnly? PmOut = null,
        int NightMinutes = 0,
        bool BadTime = false);

    /// <summary>Clock times decide the day when the file has them; otherwise the file's own totals are used.</summary>
    private static ParsedRow ApplyPunches(ParsedRow row, ShiftTimes shift, SettingHistory history)
    {
        bool hasTimes = row.AmIn.HasValue || row.AmOut.HasValue || row.PmIn.HasValue || row.PmOut.HasValue;
        if (row.AttendanceDate is not { } date || (!hasTimes && !row.BadTime))
        {
            return row;
        }

        PunchMetrics m = row.BadTime
            ? PunchMetrics.Unconfirmed
            : PunchMetrics.Compute(row.AmIn, row.AmOut, row.PmIn, row.PmOut, shift, PaySchedule.SettingsFor(date, history));
        return row with
        {
            Status = m.Status,
            DaysWorked = m.DaysWorked,
            LateMinutes = m.LateMinutes,
            UndertimeHours = PunchMetrics.Hours(m.UndertimeMinutes),
            OvertimeHours = PunchMetrics.Hours(m.OvertimeMinutes),
            NightMinutes = m.NightMinutes
        };
    }

    private static (DateOnly Start, DateOnly End)? LockedRange(List<(DateOnly Start, DateOnly End)> locked, DateOnly date) =>
        locked.Where(l => l.Start <= date && l.End >= date).Select(l => ((DateOnly, DateOnly)?)l).FirstOrDefault();

    private static string LockedMessage((DateOnly Start, DateOnly End) range) =>
        string.Create(CultureInfo.InvariantCulture, $"Payroll for {range.Start:MMM d} – {range.End:MMM d, yyyy} is already approved. Reopen it to change attendance.");

    private static string Describe(AttendanceEntity a) => JsonSerializer.Serialize(new
    {
        date = a.AttendanceDate,
        status = a.AttendanceStatus,
        am_in = a.AmIn,
        am_out = a.AmOut,
        pm_in = a.PmIn,
        pm_out = a.PmOut,
        days_worked = a.DaysWorked,
        late_minutes = a.LateMinutes,
        undertime_hours = a.UndertimeHours,
        overtime_hours = a.OvertimeHours,
        night_minutes = a.NightMinutes,
        scheduled_minutes = a.ScheduledMinutes,
        remarks = a.Remarks
    });

    private static string CellText(IXLCell cell)
    {
        if (cell.DataType == XLDataType.TimeSpan)
        {
            return cell.GetTimeSpan().ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        }
        if (cell.DataType != XLDataType.DateTime)
        {
            return cell.GetFormattedString().Trim();
        }

        // Excel stores a time without a date as a date in 1899/1900.
        DateTime value = cell.GetDateTime();
        string format = value.Year <= 1900 ? "HH:mm:ss" : value.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss";
        return value.ToString(format, CultureInfo.InvariantCulture);
    }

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
                string text = CellText(sheet.Cell(r, col));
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

        string rawStatus = GetField(fields, colMap, "status").Replace(' ', '_');
        decimal daysWorked = ParseDecimal(GetField(fields, colMap, "daysworked"), defaultValue: -1m);
        string[] times = PunchColumns.Select(c => GetField(fields, colMap, c)).ToArray();
        TimeOnly?[] punches = times.Select(ParseTime).ToArray();
        bool badTime = Enumerable.Range(0, times.Length).Any(i => punches[i] is null && !IsBlankTime(times[i]));
        if (daysWorked < 0m)
        {
            // There is no leave: a day marked as leave is an absence. So is a day with clock columns but no clock times.
            bool absent = rawStatus.Equals("ABSENT", StringComparison.OrdinalIgnoreCase)
                || rawStatus.Contains("LEAVE", StringComparison.OrdinalIgnoreCase)
                || (rawStatus.Length == 0 && PunchColumns.Any(colMap.ContainsKey));
            daysWorked = absent ? 0m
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
            string.IsNullOrWhiteSpace(remarks) ? null : remarks,
            punches[0],
            punches[1],
            punches[2],
            punches[3],
            BadTime: badTime);
    }

    private static readonly string[] PunchColumns = ["amin", "amout", "pmin", "pmout"];

    private static bool IsBlankTime(string raw) => raw.Trim() is "" or "-" or "--";

    private static TimeOnly? ParseTime(string raw) =>
        !IsBlankTime(raw) && DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out DateTime value)
            ? TimeOnly.FromDateTime(value)
            : null;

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
                "amin" or "clockinam" or "morningin" or "in1" or "timein" or "clockin" or "checkin" => "amin",
                "amout" or "clockoutam" or "morningout" or "out1" => "amout",
                "pmin" or "clockinpm" or "afternoonin" or "in2" => "pmin",
                "pmout" or "clockoutpm" or "afternoonout" or "out2" or "timeout" or "clockout" or "checkout" => "pmout",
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
        SettingHistory settings,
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

        return (await PayrollPeriodStore.GetOrCreateAsync(db, companyId, PaySchedule.ForDate(referenceDate, settings), now, ct)).PayrollPeriodId;
    }
}
