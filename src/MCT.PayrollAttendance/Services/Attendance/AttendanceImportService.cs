using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MCT.PayrollAttendance.Data;
using MCT.PayrollAttendance.Data.Entities;
using MCT.PayrollAttendance.Data.Repositories;
using MCT.PayrollAttendance.Models;
using MCT.PayrollAttendance.Services.Auth;
using MCT.PayrollAttendance.Services.Employees;
using MCT.PayrollAttendance.Services.Payroll;

namespace MCT.PayrollAttendance.Services.Attendance;

public interface IAttendanceImportService
{
    // Legacy compatibility methods kept for existing callers and tests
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

    // Staged upload, cleaning, commit, and cancel
    Task<ServiceResult<AttendanceDraftBatchDto>> UploadAndExtractAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        string filePath,
        bool allowDuplicateOverride = false,
        CancellationToken ct = default);

    Task<ServiceResult<IReadOnlyList<AttendanceDraftBatchDto>>> ListDraftBatchesAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default);

    Task<ServiceResult<AttendanceDraftBatchDto>> GetDraftBatchAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        CancellationToken ct = default);

    Task<ServiceResult<AttendanceDraftBatchDto>> UpdateStagedRowAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        UpdateStagedRowRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<AttendanceDraftBatchDto>> ApplyBatchConflictResolutionAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        string conflictResolution,
        CancellationToken ct = default);

    Task<ServiceResult<AttendanceDraftBatchDto>> RemoveStagedEmployeeAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        long? matchedEmployeeId,
        string? employeeCode,
        string? rawEmployeeName,
        CancellationToken ct = default);

    Task<ServiceResult<CommitBatchSummary>> CommitDraftBatchAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        bool confirmReopenApproved = false,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> CancelDraftBatchAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        CancellationToken ct = default);

    // Period-scoped daily attendance, manual edits, projected days, and summary review
    Task<ServiceResult<IReadOnlyList<AttendanceRecord>>> ListDailyAttendanceAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        string? search = null,
        string? statusFilter = null,
        bool includeUnconfirmed = true,
        bool isActiveCompanyContext = false,
        CancellationToken ct = default);

    Task<ServiceResult<AdjustAttendanceResult>> AdjustDailyAttendanceAsync(
        string? sessionToken,
        long companyId,
        AdjustAttendanceRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<ProjectedUpdateSummary>> SetProjectedAttendanceAsync(
        string? sessionToken,
        long companyId,
        SetProjectedAttendanceRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<ProjectedUpdateSummary>> RemoveProjectedAttendanceAsync(
        string? sessionToken,
        long companyId,
        RemoveProjectedAttendanceRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<AttendancePeriodSummaryDto>> GetAttendanceSummaryAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        bool isActiveCompanyContext = false,
        CancellationToken ct = default);

    // Retained uploaded files
    Task<ServiceResult<IReadOnlyList<UploadedAttendanceFileDto>>> ListUploadedFilesAsync(
        string? sessionToken,
        long companyId,
        DateOnly? periodStart = null,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> DownloadOriginalFileAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        string destinationPath,
        CancellationToken ct = default);

    // Post-distribution attendance adjustments
    Task<ServiceResult<AttendanceAdjustmentPreviewDto>> PreviewPostDistributionAdjustmentAsync(
        string? sessionToken,
        long companyId,
        CreatePostDistributionAdjustmentRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<AttendanceAdjustmentDto>> CreatePostDistributionAdjustmentAsync(
        string? sessionToken,
        long companyId,
        CreatePostDistributionAdjustmentRequest request,
        CancellationToken ct = default);

    Task<ServiceResult<IReadOnlyList<AttendanceAdjustmentDto>>> ListAdjustmentsAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default);

    Task<ServiceResult<AttendanceAdjustmentDto>> VoidAdjustmentAsync(
        string? sessionToken,
        long companyId,
        long adjustmentId,
        string voidReason,
        CancellationToken ct = default);
}

/// <summary>
/// PostgreSQL-backed attendance and timekeeping service supporting biometric Card Report (.xls/.xlsx)
/// and flat CSV/Excel staged cleaning, adaptive GZip Supabase Storage retention, dynamic unconfirmed days,
/// projected attendance reconciliation, Approved cutoff reopen cleanup, and post-distribution adjustments.
/// </summary>
public sealed class AttendanceImportService : IAttendanceImportService
{
    public const string AuditModuleAttendance = "ATTENDANCE";

    public const string RowStatusValid = "VALID";
    public const string RowStatusWarningConflict = "WARNING_CONFLICT";
    public const string RowStatusWarningIncomplete = "WARNING_INCOMPLETE";
    public const string RowStatusWarningNameMatch = "WARNING_NAME_MATCH";
    public const string RowStatusError = "ERROR";
    public const string RowStatusExcluded = "EXCLUDED";

    public const string ConflictOverwrite = "OVERWRITE";
    public const string ConflictKeep = "KEEP";
    public const string ConflictReconcileProjected = "RECONCILE_PROJECTED";

    private readonly IAuthorizationService _authorizationService;
    private readonly Func<PayrollDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ISupabaseStorageClient _storageClient;
    private readonly AttendanceFileParserDispatcher _parserDispatcher;

    public AttendanceImportService(
        IAuthorizationService authorizationService,
        Func<PayrollDbContext>? contextFactory = null,
        TimeProvider? timeProvider = null,
        ISupabaseStorageClient? storageClient = null,
        AttendanceFileParserDispatcher? parserDispatcher = null)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _contextFactory = contextFactory ?? DbContextFactory.Create;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _storageClient = storageClient ?? new SupabaseStorageClient();
        _parserDispatcher = parserDispatcher ?? new AttendanceFileParserDispatcher();
    }

    // =========================================================================
    // 1. Staged Upload, Cleaning, Commit (with Pruning), and Cancel
    // =========================================================================

    public async Task<ServiceResult<AttendanceDraftBatchDto>> UploadAndExtractAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        string filePath,
        bool allowDuplicateOverride = false,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.FromAuthorizationFailure(auth);
        }

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.ValidationError,
                "The selected attendance file could not be found.",
                auth);
        }

        string fileName = Path.GetFileName(filePath);
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not ".xls" and not ".xlsx" and not ".csv")
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Unsupported file format. Please upload an Excel (.xls, .xlsx) or CSV (.csv) attendance file.",
                auth);
        }

        byte[] rawBytes;
        try
        {
            rawBytes = await File.ReadAllBytesAsync(filePath, ct);
        }
        catch (Exception ex)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.ValidationError,
                $"Unable to read attendance file: {ex.Message}",
                auth);
        }

        if (rawBytes.Length == 0)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.ValidationError,
                "The selected attendance file is empty.",
                auth);
        }

        if (rawBytes.Length > _storageClient.MaxAllowedBytes)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.ValidationError,
                $"The file exceeds the maximum allowed size of {_storageClient.MaxAllowedBytes / (1024 * 1024)} MB.",
                auth);
        }

        string fileHash = Convert.ToHexString(SHA256.HashData(rawBytes)).ToLowerInvariant();

        // Check for duplicate file hash in non-empty DRAFT or COMMITTED batches (ignoring CANCELLED and zero-row DRAFTs).
        AttendanceFileEntity? existingDuplicate;
        await using (var checkDb = _contextFactory())
        {
            existingDuplicate = (await checkDb.AttendanceFiles
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId
                    && f.FileHash == fileHash
                    && ((f.Status == "DRAFT" && f.ExtractedRowCount > 0) || f.Status == "COMMITTED"))
                .OrderByDescending(f => f.AttendanceFileId)
                .ToListAsync(ct))
                .OrderByDescending(f => f.UploadedAt)
                .FirstOrDefault();
        }

        if (existingDuplicate is not null && !allowDuplicateOverride)
        {
            var dupInfo = new DuplicateFileInfo(
                existingDuplicate.AttendanceFileId,
                existingDuplicate.FileName,
                existingDuplicate.Status,
                existingDuplicate.UploadedAt);

            var dupShell = new AttendanceDraftBatchDto(
                AttendanceFileId: existingDuplicate.AttendanceFileId,
                CompanyId: companyId,
                PayrollPeriodId: existingDuplicate.PayrollPeriodId,
                PeriodStart: periodStart,
                PeriodEnd: periodStart,
                PeriodLabel: string.Empty,
                FileName: fileName,
                Status: existingDuplicate.Status,
                DuplicateOverride: false,
                OriginalSizeBytes: rawBytes.Length,
                StoredSizeBytes: 0,
                Compression: string.Empty,
                UploadedAt: existingDuplicate.UploadedAt,
                ExtractedRowCount: 0,
                ValidCount: 0,
                ErrorCount: 0,
                WarningNameMatchCount: 0,
                WarningIncompleteCount: 0,
                WarningConflictCount: 0,
                UnresolvedConflictCount: 0,
                ExcludedCount: 0,
                CanCommit: false,
                Rows: [],
                AvailableEmployees: [],
                DuplicateInfo: dupInfo);

            return new ServiceResult<AttendanceDraftBatchDto>(
                false,
                dupShell,
                ServiceErrorCode.DuplicateFileDetected,
                $"This exact file was already uploaded as '{existingDuplicate.FileName}' ({existingDuplicate.Status}) on {existingDuplicate.UploadedAt.ToLocalTime():MMM d, yyyy h:mm tt}.",
                auth);
        }

        IReadOnlyList<ExtractedAttendanceRow> extracted;
        try
        {
            extracted = _parserDispatcher.Parse(fileName, rawBytes);
        }
        catch (Exception ex)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.ValidationError,
                $"Unable to parse attendance file: {ex.Message}",
                auth);
        }

        if (extracted.Count == 0)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.ValidationError,
                "The attendance file contains no extractable attendance rows.",
                auth);
        }

        // Filter strictly to active regular EMPLOYEE records assigned to the active company before Storage upload.
        HashSet<string> activeCompanyEmployeeCodes;
        await using (var empDb = _contextFactory())
        {
            List<string> codes = await empDb.Employees
                .AsNoTracking()
                .Where(e => e.Role == AuthRepository.RoleEmployee
                    && e.Status == "ACTIVE"
                    && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
                .Select(e => e.EmployeeCode)
                .ToListAsync(ct);

            activeCompanyEmployeeCodes = codes
                .Select(c => (c ?? string.Empty).Trim())
                .Where(c => !string.IsNullOrEmpty(c))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        var matchedExtracted = new List<ExtractedAttendanceRow>(extracted.Count);
        int skippedRowCount = 0;
        foreach (ExtractedAttendanceRow row in extracted)
        {
            string codeTrimmed = (row.EmployeeCode ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(codeTrimmed) || !activeCompanyEmployeeCodes.Contains(codeTrimmed))
            {
                skippedRowCount++;
                continue;
            }

            matchedExtracted.Add(row);
        }

        if (matchedExtracted.Count == 0)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.ValidationError,
                $"No rows in '{fileName}' matched an active employee in the selected company ({skippedRowCount} row(s) skipped). Verify that Employee Codes match the Card Report IDs.",
                auth);
        }

        // Upload original file to Supabase Storage before DB write; compensate with delete if DB transaction fails.
        ServiceResult<StorageUploadOutcome> uploadResult = await _storageClient.UploadAdaptiveAsync(
            companyId,
            fileName,
            rawBytes,
            ct);

        if (!uploadResult.IsSuccess || uploadResult.Data is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                uploadResult.ErrorCode,
                uploadResult.Message,
                auth);
        }

        StorageUploadOutcome stored = uploadResult.Data;
        DateTimeOffset now = _timeProvider.GetUtcNow();

        try
        {
            await using var db = _contextFactory();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
            CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
            PayrollPeriod period = PaySchedule.ForDate(periodStart, history);
            PayrollPeriodEntity periodRow = await PayrollPeriodStore.GetOrCreateAsync(db, companyId, period, now, ct);

            var fileEntity = new AttendanceFileEntity
            {
                CompanyId = companyId,
                PayrollPeriodId = periodRow.PayrollPeriodId,
                FileName = fileName.Length <= 250 ? fileName : fileName[..250],
                FileHash = fileHash,
                OriginalSizeBytes = stored.OriginalSizeBytes,
                StoredSizeBytes = stored.StoredSizeBytes,
                ContentType = stored.ContentType,
                Compression = stored.Compression,
                StorageBucket = stored.Bucket,
                StoragePath = stored.StoragePath,
                DuplicateOverride = allowDuplicateOverride && existingDuplicate is not null,
                ExtractedRowCount = matchedExtracted.Count,
                SkippedRowCount = skippedRowCount,
                CommittedRowCount = 0,
                Status = "DRAFT",
                UploadedBy = auth.Actor.EmployeeId,
                UploadedAt = now
            };
            db.AttendanceFiles.Add(fileEntity);
            await db.SaveChangesAsync(ct);

            var stagedEntities = new List<AttendanceImportEntity>(matchedExtracted.Count);
            var parseErrorsByRow = new Dictionary<int, string>();
            var badTimeRows = new HashSet<int>();

            foreach (ExtractedAttendanceRow row in matchedExtracted)
            {
                if (!string.IsNullOrWhiteSpace(row.ParseError))
                {
                    parseErrorsByRow[row.RowNumber] = row.ParseError!;
                }
                if (row.HasBadTime)
                {
                    badTimeRows.Add(row.RowNumber);
                }

                var entity = new AttendanceImportEntity
                {
                    AttendanceFileId = fileEntity.AttendanceFileId,
                    RowNumber = row.RowNumber,
                    SourceSheet = Truncate(row.SourceSheet, 40),
                    EmployeeCode = Truncate(row.EmployeeCode?.Trim(), 50),
                    RawEmployeeName = Truncate(row.RawEmployeeName, 150),
                    AttendanceDate = row.AttendanceDate,
                    AmIn = row.AmIn,
                    AmOut = row.AmOut,
                    PmIn = row.PmIn,
                    PmOut = row.PmOut,
                    OtIn = row.OtIn,
                    OtOut = row.OtOut,
                    Remarks = Truncate(row.Remarks, 250),
                    DaysWorked = row.DaysWorked,
                    LateMinutes = row.LateMinutes,
                    OvertimeHours = row.OvertimeHours,
                    UndertimeHours = row.UndertimeHours,
                    Status = RowStatusValid,
                    IsExcluded = false,
                    UpdatedBy = auth.Actor.EmployeeId,
                    UpdatedAt = now
                };
                stagedEntities.Add(entity);
            }

            db.AttendanceImports.AddRange(stagedEntities);

            var validationCtx = await LoadValidationContextAsync(db, companyId, period, ct);
            ValidateStagedRows(
                stagedEntities,
                validationCtx,
                shifts,
                history,
                now,
                auth.Actor.EmployeeId,
                parseErrorsByRow,
                badTimeRows);

            db.AuditLogs.Add(new AuditLogEntity
            {
                EmployeeId = auth.Actor.EmployeeId,
                CompanyId = companyId,
                Module = AuditModuleAttendance,
                Action = "UPLOAD_DRAFT",
                TableName = "attendance_files",
                RecordId = fileEntity.AttendanceFileId,
                NewValues = JsonSerializer.Serialize(new
                {
                    file_name = fileEntity.FileName,
                    file_hash = fileEntity.FileHash,
                    duplicate_override = fileEntity.DuplicateOverride,
                    extracted_row_count = fileEntity.ExtractedRowCount,
                    skipped_row_count = fileEntity.SkippedRowCount,
                    compression = fileEntity.Compression,
                    original_size_bytes = fileEntity.OriginalSizeBytes,
                    stored_size_bytes = fileEntity.StoredSizeBytes
                }),
                CreatedAt = now
            });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            AttendanceDraftBatchDto dto = BuildDraftBatchDto(fileEntity, period, stagedEntities, validationCtx);
            return ServiceResult<AttendanceDraftBatchDto>.Ok(dto, auth);
        }
        catch
        {
            // Compensating delete so failed DB persistence never leaves an orphaned storage object.
            try
            {
                await _storageClient.DeleteObjectAsync(stored.Bucket, stored.StoragePath, CancellationToken.None);
            }
            catch
            {
                // Best-effort cleanup.
            }
            throw;
        }
    }

    public async Task<ServiceResult<IReadOnlyList<AttendanceDraftBatchDto>>> ListDraftBatchesAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<IReadOnlyList<AttendanceDraftBatchDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        List<AttendanceFileEntity> drafts = (await db.AttendanceFiles
            .AsNoTracking()
            .Include(f => f.PayrollPeriod)
            .Include(f => f.Imports)
            .Where(f => f.CompanyId == companyId && f.Status == "DRAFT")
            .OrderByDescending(f => f.AttendanceFileId)
            .ToListAsync(ct))
            .OrderByDescending(f => f.UploadedAt)
            .ToList();

        if (drafts.Count == 0)
        {
            return ServiceResult<IReadOnlyList<AttendanceDraftBatchDto>>.Ok([], auth);
        }

        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        var result = new List<AttendanceDraftBatchDto>(drafts.Count);

        foreach (AttendanceFileEntity draft in drafts)
        {
            var period = new PayrollPeriod(
                draft.PayrollPeriod.StartDate,
                draft.PayrollPeriod.EndDate,
                draft.PayrollPeriod.PayDate,
                draft.PayrollPeriod.Cutoff);
            ValidationContext ctx = await LoadValidationContextAsync(db, companyId, period, ct);
            List<AttendanceImportEntity> ordered = draft.Imports.OrderBy(i => i.RowNumber).ToList();
            ValidateStagedRows(ordered, ctx, shifts, history, _timeProvider.GetUtcNow(), auth.Actor.EmployeeId);
            result.Add(BuildDraftBatchDto(draft, period, ordered, ctx));
        }

        return ServiceResult<IReadOnlyList<AttendanceDraftBatchDto>>.Ok(result, auth);
    }

    public async Task<ServiceResult<AttendanceDraftBatchDto>> GetDraftBatchAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        AttendanceFileEntity? draft = await db.AttendanceFiles
            .AsNoTracking()
            .Include(f => f.PayrollPeriod)
            .Include(f => f.Imports)
            .FirstOrDefaultAsync(f => f.AttendanceFileId == attendanceFileId && f.CompanyId == companyId, ct);

        if (draft is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.NotFound, "Draft attendance batch not found.", auth);
        }

        var period = new PayrollPeriod(
            draft.PayrollPeriod.StartDate,
            draft.PayrollPeriod.EndDate,
            draft.PayrollPeriod.PayDate,
            draft.PayrollPeriod.Cutoff);
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        ValidationContext ctx = await LoadValidationContextAsync(db, companyId, period, ct);
        List<AttendanceImportEntity> ordered = draft.Imports.OrderBy(i => i.RowNumber).ToList();
        ValidateStagedRows(ordered, ctx, shifts, history, _timeProvider.GetUtcNow(), auth.Actor.EmployeeId);

        return ServiceResult<AttendanceDraftBatchDto>.Ok(BuildDraftBatchDto(draft, period, ordered, ctx), auth);
    }

    public Task<ServiceResult<AttendanceDraftBatchDto>> UpdateStagedRowAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        UpdateStagedRowRequest request,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => UpdateStagedRowCoreAsync(sessionToken, companyId, attendanceFileId, request, ct));

    private async Task<ServiceResult<AttendanceDraftBatchDto>> UpdateStagedRowCoreAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        UpdateStagedRowRequest request,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.FromAuthorizationFailure(auth);
        }

        if (!string.IsNullOrWhiteSpace(request.Remarks) && request.Remarks.Trim().Length > 250)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.ValidationError, "Remarks must be 250 characters or fewer.", auth);
        }

        if (request.ConflictResolution is not null
            && request.ConflictResolution is not (ConflictOverwrite or ConflictKeep or ConflictReconcileProjected))
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.ValidationError, "Invalid conflict resolution.", auth);
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        AttendanceFileEntity? draft = await db.AttendanceFiles
            .Include(f => f.PayrollPeriod)
            .Include(f => f.Imports)
            .FirstOrDefaultAsync(f => f.AttendanceFileId == attendanceFileId && f.CompanyId == companyId, ct);

        if (draft is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.NotFound, "Draft attendance batch not found.", auth);
        }

        if (draft.Status != "DRAFT")
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.Conflict, "This attendance batch is no longer in DRAFT status.", auth);
        }

        AttendanceImportEntity? row = draft.Imports.FirstOrDefault(i => i.ImportId == request.ImportId);
        if (row is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.NotFound, "Staged attendance row not found.", auth);
        }

        var period = new PayrollPeriod(
            draft.PayrollPeriod.StartDate,
            draft.PayrollPeriod.EndDate,
            draft.PayrollPeriod.PayDate,
            draft.PayrollPeriod.Cutoff);
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        ValidationContext ctx = await LoadValidationContextAsync(db, companyId, period, ct);

        long? prevEmpId = row.MatchedEmployeeId;
        DateOnly? prevDate = row.AttendanceDate;
        string? prevCode = row.EmployeeCode;
        bool hadPunches = row.AmIn.HasValue || row.AmOut.HasValue || row.PmIn.HasValue || row.PmOut.HasValue
            || row.OtIn.HasValue || row.OtOut.HasValue;

        // Validate employee selection before mutating the row so unauthorized IDs are rejected cleanly.
        if (request.MatchedEmployeeId.HasValue)
        {
            if (!ctx.ActiveCompanyEmployeesById.TryGetValue(request.MatchedEmployeeId.Value, out EmployeeEntity? chosen))
            {
                return ServiceResult<AttendanceDraftBatchDto>.Fail(
                    ServiceErrorCode.ValidationError,
                    "Selected employee is not an active regular employee in the active company.",
                    auth);
            }

            row.MatchedEmployeeId = chosen.EmployeeId;
            row.EmployeeCode = chosen.EmployeeCode;
        }
        else
        {
            row.MatchedEmployeeId = null;
            row.EmployeeCode = Truncate(request.EmployeeCode?.Trim(), 50);
        }

        row.IsExcluded = request.IsExcluded;
        row.AttendanceDate = request.AttendanceDate;
        row.AmIn = request.AmIn;
        row.AmOut = request.AmOut;
        row.PmIn = request.PmIn;
        row.PmOut = request.PmOut;
        row.OtIn = request.OtIn;
        row.OtOut = request.OtOut;
        row.Remarks = string.IsNullOrWhiteSpace(request.Remarks) ? null : request.Remarks.Trim();

        bool nowHasPunches = row.AmIn.HasValue || row.AmOut.HasValue || row.PmIn.HasValue || row.PmOut.HasValue
            || row.OtIn.HasValue || row.OtOut.HasValue;
        if (hadPunches && !nowHasPunches)
        {
            // Clearing all punches resets stale preview metrics so the row re-evaluates cleanly as ABSENT.
            ClearPreviewMetrics(row);
        }

        // Editing employee or date resets conflict resolution so conflicts re-evaluate cleanly.
        bool identityChanged = prevEmpId != row.MatchedEmployeeId
            || prevDate != row.AttendanceDate
            || !string.Equals(prevCode, row.EmployeeCode, StringComparison.OrdinalIgnoreCase);

        row.ConflictResolution = identityChanged ? null : request.ConflictResolution;

        DateTimeOffset now = _timeProvider.GetUtcNow();
        row.UpdatedBy = auth.Actor.EmployeeId;
        row.UpdatedAt = now;

        List<AttendanceImportEntity> ordered = draft.Imports.OrderBy(i => i.RowNumber).ToList();
        ValidateStagedRows(ordered, ctx, shifts, history, now, auth.Actor.EmployeeId);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<AttendanceDraftBatchDto>.Ok(BuildDraftBatchDto(draft, period, ordered, ctx), auth);
    }

    public Task<ServiceResult<AttendanceDraftBatchDto>> ApplyBatchConflictResolutionAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        string conflictResolution,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => ApplyBatchConflictResolutionCoreAsync(sessionToken, companyId, attendanceFileId, conflictResolution, ct));

    private async Task<ServiceResult<AttendanceDraftBatchDto>> ApplyBatchConflictResolutionCoreAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        string conflictResolution,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.FromAuthorizationFailure(auth);
        }

        string normalized = (conflictResolution ?? string.Empty).Trim().ToUpperInvariant();
        if (normalized is not (ConflictOverwrite or ConflictKeep))
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Bulk conflict resolution must be OVERWRITE or KEEP.",
                auth);
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        AttendanceFileEntity? draft = await db.AttendanceFiles
            .Include(f => f.PayrollPeriod)
            .Include(f => f.Imports)
            .FirstOrDefaultAsync(f => f.AttendanceFileId == attendanceFileId && f.CompanyId == companyId, ct);

        if (draft is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.NotFound, "Draft attendance batch not found.", auth);
        }

        if (draft.Status != "DRAFT")
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.Conflict, "This attendance batch is no longer in DRAFT status.", auth);
        }

        var period = new PayrollPeriod(
            draft.PayrollPeriod.StartDate,
            draft.PayrollPeriod.EndDate,
            draft.PayrollPeriod.PayDate,
            draft.PayrollPeriod.Cutoff);
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        ValidationContext ctx = await LoadValidationContextAsync(db, companyId, period, ct);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<AttendanceImportEntity> ordered = draft.Imports.OrderBy(i => i.RowNumber).ToList();
        ValidateStagedRows(ordered, ctx, shifts, history, now, auth.Actor.EmployeeId);

        foreach (AttendanceImportEntity row in ordered)
        {
            if (row.IsExcluded || row.Status != RowStatusWarningConflict)
            {
                continue;
            }

            // Projected conflicts stay RECONCILE_PROJECTED and are untouched by bulk Keep All / Overwrite All.
            if (string.Equals(row.ConflictResolution, ConflictReconcileProjected, StringComparison.Ordinal))
            {
                continue;
            }

            row.ConflictResolution = normalized;
            row.UpdatedBy = auth.Actor.EmployeeId;
            row.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<AttendanceDraftBatchDto>.Ok(BuildDraftBatchDto(draft, period, ordered, ctx), auth);
    }

    public Task<ServiceResult<AttendanceDraftBatchDto>> RemoveStagedEmployeeAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        long? matchedEmployeeId,
        string? employeeCode,
        string? rawEmployeeName,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => RemoveStagedEmployeeCoreAsync(
            sessionToken,
            companyId,
            attendanceFileId,
            matchedEmployeeId,
            employeeCode,
            rawEmployeeName,
            ct));

    private async Task<ServiceResult<AttendanceDraftBatchDto>> RemoveStagedEmployeeCoreAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        long? matchedEmployeeId,
        string? employeeCode,
        string? rawEmployeeName,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM attendance_files WHERE attendance_file_id = {attendanceFileId} AND company_id = {companyId} FOR UPDATE",
                ct);
        }

        AttendanceFileEntity? draft = await db.AttendanceFiles
            .Include(f => f.PayrollPeriod)
            .Include(f => f.Imports)
            .FirstOrDefaultAsync(f => f.AttendanceFileId == attendanceFileId && f.CompanyId == companyId, ct);

        if (draft is null)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.NotFound, "Draft attendance batch not found.", auth);
        }

        if (draft.Status != "DRAFT")
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(ServiceErrorCode.Conflict, $"This attendance batch is already {draft.Status}.", auth);
        }

        List<AttendanceImportEntity> toDelete;
        if (matchedEmployeeId.HasValue)
        {
            toDelete = draft.Imports
                .Where(r => r.MatchedEmployeeId == matchedEmployeeId.Value)
                .ToList();
        }
        else
        {
            string targetCode = (employeeCode ?? string.Empty).Trim();
            string targetName = (rawEmployeeName ?? string.Empty).Trim();
            toDelete = draft.Imports
                .Where(r => r.MatchedEmployeeId == null
                    && string.Equals((r.EmployeeCode ?? string.Empty).Trim(), targetCode, StringComparison.OrdinalIgnoreCase)
                    && string.Equals((r.RawEmployeeName ?? string.Empty).Trim(), targetName, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (toDelete.Count == 0)
        {
            return ServiceResult<AttendanceDraftBatchDto>.Fail(
                ServiceErrorCode.NotFound,
                "No staged rows found for the selected employee in this draft batch.",
                auth);
        }

        var period = new PayrollPeriod(
            draft.PayrollPeriod.StartDate,
            draft.PayrollPeriod.EndDate,
            draft.PayrollPeriod.PayDate,
            draft.PayrollPeriod.Cutoff);
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        ValidationContext ctx = await LoadValidationContextAsync(db, companyId, period, ct);

        EmployeeEntity? matchedEmp = matchedEmployeeId.HasValue
            && ctx.ActiveCompanyEmployeesById.TryGetValue(matchedEmployeeId.Value, out EmployeeEntity? foundEmp)
                ? foundEmp
                : null;

        string? auditCode = !string.IsNullOrWhiteSpace(employeeCode)
            ? employeeCode.Trim()
            : matchedEmp?.EmployeeCode ?? toDelete.Select(r => r.EmployeeCode).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
        string? auditName = !string.IsNullOrWhiteSpace(rawEmployeeName)
            ? rawEmployeeName.Trim()
            : matchedEmp?.EmployeeName ?? toDelete.Select(r => r.RawEmployeeName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

        db.AttendanceImports.RemoveRange(toDelete);
        foreach (AttendanceImportEntity removed in toDelete)
        {
            draft.Imports.Remove(removed);
        }

        List<AttendanceImportEntity> remaining = draft.Imports
            .OrderBy(i => i.RowNumber)
            .ToList();
        draft.ExtractedRowCount = remaining.Count;

        DateTimeOffset now = _timeProvider.GetUtcNow();
        ValidateStagedRows(remaining, ctx, shifts, history, now, auth.Actor.EmployeeId);

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = "REMOVE_STAGED_EMPLOYEE",
            TableName = "attendance_files",
            RecordId = attendanceFileId,
            NewValues = JsonSerializer.Serialize(new
            {
                employee_id = matchedEmployeeId,
                employee_code = auditCode,
                raw_employee_name = auditName,
                deleted_row_count = toDelete.Count
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<AttendanceDraftBatchDto>.Ok(BuildDraftBatchDto(draft, period, remaining, ctx), auth);
    }

    public Task<ServiceResult<CommitBatchSummary>> CommitDraftBatchAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        bool confirmReopenApproved = false,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => CommitDraftBatchCoreAsync(sessionToken, companyId, attendanceFileId, confirmReopenApproved, ct));

    private async Task<ServiceResult<CommitBatchSummary>> CommitDraftBatchCoreAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        bool confirmReopenApproved,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<CommitBatchSummary>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM attendance_files WHERE attendance_file_id = {attendanceFileId} AND company_id = {companyId} FOR UPDATE",
                ct);
        }

        AttendanceFileEntity? draft = await db.AttendanceFiles
            .Include(f => f.PayrollPeriod)
            .Include(f => f.Imports)
            .FirstOrDefaultAsync(f => f.AttendanceFileId == attendanceFileId && f.CompanyId == companyId, ct);

        if (draft is null)
        {
            return ServiceResult<CommitBatchSummary>.Fail(ServiceErrorCode.NotFound, "Draft attendance batch not found.", auth);
        }

        if (draft.Status != "DRAFT")
        {
            return ServiceResult<CommitBatchSummary>.Fail(ServiceErrorCode.Conflict, $"This attendance batch is already {draft.Status}.", auth);
        }

        var period = new PayrollPeriod(
            draft.PayrollPeriod.StartDate,
            draft.PayrollPeriod.EndDate,
            draft.PayrollPeriod.PayDate,
            draft.PayrollPeriod.Cutoff);
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        ValidationContext ctx = await LoadValidationContextAsync(db, companyId, period, ct);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<AttendanceImportEntity> ordered = draft.Imports.OrderBy(i => i.RowNumber).ToList();
        ValidateStagedRows(ordered, ctx, shifts, history, now, auth.Actor.EmployeeId);

        List<AttendanceImportEntity> activeRows = ordered.Where(r => !r.IsExcluded).ToList();
        if (activeRows.Count == 0)
        {
            return ServiceResult<CommitBatchSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "All rows are excluded. Use Cancel Draft instead of committing an empty batch.",
                auth);
        }

        bool hasUnresolved = activeRows.Any(r =>
            r.Status is RowStatusError or RowStatusWarningIncomplete
            || (r.Status == RowStatusWarningConflict && string.IsNullOrWhiteSpace(r.ConflictResolution)));
        if (hasUnresolved)
        {
            return ServiceResult<CommitBatchSummary>.Fail(
                ServiceErrorCode.UnresolvedRowsExist,
                "Resolve all errors, incomplete punches, and conflict choices before committing.",
                auth);
        }

        List<AttendanceImportEntity> rowsToWrite = activeRows
            .Where(r => !string.Equals(r.ConflictResolution, ConflictKeep, StringComparison.Ordinal))
            .ToList();
        int keptCount = activeRows.Count - rowsToWrite.Count;

        // Check payroll locks ONLY on dates that will actually be written (KEEP rows perform no write).
        List<DateOnly> writtenDates = rowsToWrite
            .Where(r => r.AttendanceDate.HasValue)
            .Select(r => r.AttendanceDate!.Value)
            .Distinct()
            .ToList();

        var lockCheck = await CheckAndHandlePayrollLocksAsync(
            db, companyId, writtenDates, confirmReopenApproved, auth.Actor.EmployeeId, now,
            $"Attendance batch '{draft.FileName}' committed", ct);
        if (!lockCheck.IsSuccess)
        {
            return ServiceResult<CommitBatchSummary>.Fail(lockCheck.ErrorCode, lockCheck.Message, auth);
        }

        int committedCount = 0;
        int reconciledCount = 0;
        var diffs = new List<object>();

        foreach (AttendanceImportEntity row in rowsToWrite)
        {
            long empId = row.MatchedEmployeeId!.Value;
            DateOnly attDate = row.AttendanceDate!.Value;
            EmployeeEntity emp = ctx.ActiveCompanyEmployeesById[empId];
            ShiftTimes shift = ShiftTimes.Of(shifts.For(emp.ShiftId));
            SettingsSnapshot settings = PaySchedule.SettingsFor(attDate, history);

            bool hasPunches = row.AmIn.HasValue || row.AmOut.HasValue || row.PmIn.HasValue || row.PmOut.HasValue
                || row.OtIn.HasValue || row.OtOut.HasValue;

            PunchMetrics metrics = hasPunches
                ? PunchMetrics.Compute(row.AmIn, row.AmOut, row.PmIn, row.PmOut, row.OtIn, row.OtOut, shift, settings)
                : row.DaysWorked.HasValue
                    ? new PunchMetrics(
                        NormalizeAttendanceStatus(null, row.DaysWorked.Value),
                        Math.Clamp(row.DaysWorked.Value, 0m, 1m),
                        Math.Max(0, row.LateMinutes ?? 0),
                        (int)Math.Round(Math.Max(0m, row.UndertimeHours ?? 0m) * 60m),
                        (int)Math.Round(Math.Max(0m, row.OvertimeHours ?? 0m) * 60m),
                        0)
                    : PunchMetrics.Absent;

            AttendanceEntity? existing = await db.AttendanceRecords
                .FirstOrDefaultAsync(a => a.EmployeeId == empId && a.CompanyId == companyId && a.AttendanceDate == attDate, ct);

            string? beforeSnapshot = existing is null ? null : Describe(existing);
            bool wasProjected = existing?.IsProjected == true;

            if (existing is null)
            {
                existing = new AttendanceEntity
                {
                    EmployeeId = empId,
                    CompanyId = companyId,
                    AttendanceDate = attDate,
                    CreatedAt = now
                };
                db.AttendanceRecords.Add(existing);
            }

            metrics.ApplyTo(existing);
            existing.ScheduledMinutes = shift.WorkingMinutes;
            existing.AmIn = row.AmIn;
            existing.AmOut = row.AmOut;
            existing.PmIn = row.PmIn;
            existing.PmOut = row.PmOut;
            existing.OtIn = row.OtIn;
            existing.OtOut = row.OtOut;
            existing.IsProjected = false;
            if (wasProjected)
            {
                existing.ReconciledFromProjected = true;
                reconciledCount++;
            }
            existing.AttendanceFileId = draft.AttendanceFileId;
            existing.ImportId = null; // Staging rows are pruned below.
            existing.Remarks = row.Remarks ?? existing.Remarks;
            existing.RecordedBy = auth.Actor.EmployeeId;
            existing.UpdatedAt = now;

            if (beforeSnapshot is not null)
            {
                diffs.Add(new
                {
                    employee_code = emp.EmployeeCode,
                    date = attDate,
                    reconciled_from_projected = wasProjected,
                    before = beforeSnapshot,
                    after = Describe(existing)
                });
            }

            committedCount++;
        }

        draft.Status = "COMMITTED";
        draft.CommittedBy = auth.Actor.EmployeeId;
        draft.CommittedAt = now;
        draft.CommittedRowCount = committedCount;

        // Prune temporary staging rows on commit to reclaim PostgreSQL storage.
        db.AttendanceImports.RemoveRange(draft.Imports);

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = "COMMIT_DRAFT",
            TableName = "attendance_files",
            RecordId = draft.AttendanceFileId,
            NewValues = JsonSerializer.Serialize(new
            {
                file_name = draft.FileName,
                committed_count = committedCount,
                kept_count = keptCount,
                excluded_count = ordered.Count - activeRows.Count,
                reconciled_count = reconciledCount,
                reopened_periods = lockCheck.Data,
                overwritten_or_reconciled = diffs
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ServiceResult<CommitBatchSummary>.Ok(
            new CommitBatchSummary(
                draft.AttendanceFileId,
                committedCount,
                keptCount,
                reconciledCount,
                lockCheck.Data ?? []),
            auth);
    }

    public Task<ServiceResult<bool>> CancelDraftBatchAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => CancelDraftBatchCoreAsync(sessionToken, companyId, attendanceFileId, ct));

    private async Task<ServiceResult<bool>> CancelDraftBatchCoreAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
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

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        AttendanceFileEntity? draft = await db.AttendanceFiles
            .Include(f => f.Imports)
            .FirstOrDefaultAsync(f => f.AttendanceFileId == attendanceFileId && f.CompanyId == companyId, ct);

        if (draft is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "Draft attendance batch not found.", auth);
        }

        if (draft.Status != "DRAFT")
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.Conflict, $"Cannot cancel a batch in {draft.Status} status.", auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        int prunedCount = draft.Imports.Count;
        draft.Status = "CANCELLED";
        db.AttendanceImports.RemoveRange(draft.Imports);

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = "CANCEL_DRAFT",
            TableName = "attendance_files",
            RecordId = draft.AttendanceFileId,
            NewValues = JsonSerializer.Serialize(new
            {
                file_name = draft.FileName,
                pruned_staging_rows = prunedCount
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ServiceResult<bool>.Ok(true, auth);
    }

    // =========================================================================
    // 2. Daily Attendance (with Dynamic Virtual UNCONFIRMED), Manual Edit,
    //    Projected Attendance, and Summary Review
    // =========================================================================

    public async Task<ServiceResult<IReadOnlyList<AttendanceRecord>>> ListDailyAttendanceAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
        string? search = null,
        string? statusFilter = null,
        bool includeUnconfirmed = true,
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
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        PayrollPeriod period = PaySchedule.ForDate(periodStart, history);

        string companyName = await db.Companies
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => c.CompanyName)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        List<AttendanceEntity> storedEntities = await db.AttendanceRecords
            .AsNoTracking()
            .Include(a => a.Employee)
            .Include(a => a.Company)
            .Where(a => a.CompanyId == companyId
                && a.Employee.Role == AuthRepository.RoleEmployee
                && a.AttendanceDate >= period.Start
                && a.AttendanceDate <= period.End)
            .ToListAsync(ct);

        var combined = new List<AttendanceRecord>(storedEntities.Select(MapAttendanceRecord));

        if (includeUnconfirmed)
        {
            HashSet<DateOnly> holidays = (await db.Holidays
                .AsNoTracking()
                .Where(h => h.CompanyId == companyId && h.HolidayDate >= period.Start && h.HolidayDate <= period.End)
                .Select(h => h.HolidayDate)
                .ToListAsync(ct))
                .ToHashSet();

            var activeEmployees = await db.Employees
                .AsNoTracking()
                .Where(e => e.Role == AuthRepository.RoleEmployee
                    && e.Status == "ACTIVE"
                    && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
                .Select(e => new { e.EmployeeId, e.EmployeeCode, e.EmployeeName, e.WorkingDays, e.DateHired, e.ShiftId })
                .ToListAsync(ct);

            var recordedKeys = storedEntities
                .Select(a => (a.EmployeeId, a.AttendanceDate))
                .ToHashSet();

            foreach (var emp in activeEmployees)
            {
                ShiftEntity? shift = shifts.ForOrNull(emp.ShiftId);
                int scheduledMinutes = shift is not null ? ShiftTimes.Of(shift).WorkingMinutes : 480;

                foreach (DateOnly day in AttendanceUnconfirmedHelper.GetScheduledWorkingDays(
                    period.Start, period.End, emp.WorkingDays, emp.DateHired, holidays))
                {
                    if (recordedKeys.Contains((emp.EmployeeId, day)))
                    {
                        continue;
                    }

                    combined.Add(new AttendanceRecord(
                        EmployeeId: emp.EmployeeCode,
                        Initials: EmployeeDirectoryService.ComputeInitials(emp.EmployeeName),
                        EmployeeName: emp.EmployeeName,
                        Role: "Staff",
                        Company: companyName,
                        Date: day.ToDateTime(TimeOnly.MinValue),
                        AmIn: null,
                        AmOut: null,
                        PmIn: null,
                        PmOut: null,
                        OvertimeMinutes: 0,
                        LateMinutes: 0,
                        WorkedHours: 0,
                        Location: "Unconfirmed working day",
                        Status: "Unconfirmed",
                        Source: "Unconfirmed",
                        UndertimeMinutes: 0,
                        Remarks: string.Empty,
                        DaysWorked: 0m,
                        NightMinutes: 0,
                        ScheduledMinutes: scheduledMinutes,
                        OtIn: null,
                        OtOut: null,
                        IsProjected: false,
                        IsVirtualUnconfirmed: true,
                        ReconciledFromProjected: false,
                        AttendanceId: null,
                        DbEmployeeId: emp.EmployeeId));
                }
            }
        }

        string q = (search ?? string.Empty).Trim();
        string sf = (statusFilter ?? string.Empty).Trim();

        IEnumerable<AttendanceRecord> filtered = combined;
        if (!string.IsNullOrEmpty(q))
        {
            filtered = filtered.Where(r =>
                r.EmployeeName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeId.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Location.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Status.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(sf) && !sf.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            filtered = sf.ToLowerInvariant() switch
            {
                "projected" => filtered.Where(r => r.IsProjected),
                "actual" => filtered.Where(r => !r.IsProjected && !r.IsVirtualUnconfirmed),
                "unconfirmed" => filtered.Where(r => r.IsUnconfirmed),
                _ => filtered.Where(r => r.Status.Equals(sf, StringComparison.OrdinalIgnoreCase))
            };
        }

        List<AttendanceRecord> ordered = filtered
            .OrderByDescending(r => r.Date)
            .ThenBy(r => r.EmployeeName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return ServiceResult<IReadOnlyList<AttendanceRecord>>.Ok(ordered, auth);
    }

    public Task<ServiceResult<AdjustAttendanceResult>> AdjustDailyAttendanceAsync(
        string? sessionToken,
        long companyId,
        AdjustAttendanceRequest request,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => AdjustDailyAttendanceCoreAsync(sessionToken, companyId, request, requireRemarks: true, ct));

    public async Task<ServiceResult<bool>> AdjustAsync(
        string? sessionToken,
        long companyId,
        AdjustAttendanceRequest request,
        CancellationToken ct = default)
    {
        var result = await ConcurrentWrite.RunAsync(() =>
            AdjustDailyAttendanceCoreAsync(sessionToken, companyId, request, requireRemarks: false, ct));
        if (result.IsSuccess)
        {
            return ServiceResult<bool>.Ok(true, result.Authorization);
        }

        // Preserve Conflict error code for legacy callers when an APPROVED cutoff was not confirmed.
        ServiceErrorCode code = result.ErrorCode == ServiceErrorCode.ApprovedCutoffConfirmationRequired && !request.ConfirmReopenApproved
            ? ServiceErrorCode.Conflict
            : result.ErrorCode;
        return ServiceResult<bool>.Fail(code, result.Message, result.Authorization);
    }

    private async Task<ServiceResult<AdjustAttendanceResult>> AdjustDailyAttendanceCoreAsync(
        string? sessionToken,
        long companyId,
        AdjustAttendanceRequest request,
        bool requireRemarks,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AdjustAttendanceResult>.FromAuthorizationFailure(auth);
        }

        string? remarks = string.IsNullOrWhiteSpace(request.Remarks) ? null : request.Remarks.Trim();
        if (requireRemarks && string.IsNullOrWhiteSpace(remarks))
        {
            return ServiceResult<AdjustAttendanceResult>.Fail(
                ServiceErrorCode.ValidationError,
                "Remarks / reason for the adjustment is required.",
                auth);
        }

        if (remarks?.Length > 250)
        {
            return ServiceResult<AdjustAttendanceResult>.Fail(
                ServiceErrorCode.ValidationError,
                "The reason must be 250 characters or fewer.",
                auth);
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        string code = (request.EmployeeCode ?? string.Empty).Trim().ToLowerInvariant();
        EmployeeEntity? employee = await db.Employees
            .Include(e => e.EmployeeCompanies)
            .FirstOrDefaultAsync(e => e.EmployeeCode.ToLower() == code
                && e.Role == AuthRepository.RoleEmployee
                && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId), ct);

        if (employee is null)
        {
            return ServiceResult<AdjustAttendanceResult>.Fail(
                ServiceErrorCode.NotFound,
                "Employee was not found in the active company.",
                auth);
        }

        AttendanceEntity? row = await db.AttendanceRecords
            .Include(a => a.Employee)
            .Include(a => a.Company)
            .FirstOrDefaultAsync(
                a => a.CompanyId == companyId && a.EmployeeId == employee.EmployeeId && a.AttendanceDate == request.Date,
                ct);

        bool isNew = row is null;
        if (isNew && !string.Equals(employee.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<AdjustAttendanceResult>.Fail(
                ServiceErrorCode.ValidationError,
                $"Cannot record new attendance for {employee.Status} employee '{employee.EmployeeCode}'.",
                auth);
        }

        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        ShiftTimes shift = ShiftTimes.Of((await CompanyShifts.LoadAsync(db, companyId, ct)).For(employee.ShiftId));
        PunchMetrics metrics = PunchMetrics.Compute(
            request.AmIn, request.AmOut, request.PmIn, request.PmOut, request.OtIn, request.OtOut,
            shift, PaySchedule.SettingsFor(request.Date, history));

        if (metrics == PunchMetrics.Unconfirmed)
        {
            return ServiceResult<AdjustAttendanceResult>.Fail(
                ServiceErrorCode.ValidationError,
                "Each clock-in needs a clock-out after it. Enter valid 1st Timezone, 2nd Timezone, or OT punch pairs, or leave all blank for absent.",
                auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        var lockCheck = await CheckAndHandlePayrollLocksAsync(
            db, companyId, [request.Date], request.ConfirmReopenApproved, auth.Actor.EmployeeId, now,
            $"Manual attendance adjustment for {employee.EmployeeCode} on {request.Date:yyyy-MM-dd}", ct);
        if (!lockCheck.IsSuccess)
        {
            return ServiceResult<AdjustAttendanceResult>.Fail(lockCheck.ErrorCode, lockCheck.Message, auth);
        }
        string? before = row is null ? null : Describe(row);
        bool wasProjected = row?.IsProjected == true;

        if (row is null)
        {
            row = new AttendanceEntity
            {
                EmployeeId = employee.EmployeeId,
                CompanyId = companyId,
                AttendanceDate = request.Date,
                CreatedAt = now
            };
            db.AttendanceRecords.Add(row);
        }

        metrics.ApplyTo(row);
        row.ScheduledMinutes = shift.WorkingMinutes;
        row.AmIn = request.AmIn;
        row.AmOut = request.AmOut;
        row.PmIn = request.PmIn;
        row.PmOut = request.PmOut;
        row.OtIn = request.OtIn;
        row.OtOut = request.OtOut;
        row.IsProjected = false;
        if (wasProjected)
        {
            row.ReconciledFromProjected = true;
        }
        row.Remarks = remarks ?? row.Remarks;
        row.RecordedBy = auth.Actor.EmployeeId;
        row.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = isNew ? "CREATE" : "UPDATE",
            TableName = "attendance",
            RecordId = row.AttendanceId,
            OldValues = before,
            NewValues = Describe(row),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (row.Company is null)
        {
            row.Company = await db.Companies.AsNoTracking().FirstAsync(c => c.CompanyId == companyId, ct);
        }
        row.Employee = employee;

        return ServiceResult<AdjustAttendanceResult>.Ok(
            new AdjustAttendanceResult(MapAttendanceRecord(row), lockCheck.Data ?? []),
            auth);
    }

    public Task<ServiceResult<ProjectedUpdateSummary>> SetProjectedAttendanceAsync(
        string? sessionToken,
        long companyId,
        SetProjectedAttendanceRequest request,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => SetProjectedAttendanceCoreAsync(sessionToken, companyId, request, ct));

    private async Task<ServiceResult<ProjectedUpdateSummary>> SetProjectedAttendanceCoreAsync(
        string? sessionToken,
        long companyId,
        SetProjectedAttendanceRequest request,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<ProjectedUpdateSummary>.FromAuthorizationFailure(auth);
        }

        string status = (request.ProjectedStatus ?? string.Empty).Trim().ToUpperInvariant();
        if (status is not ("PRESENT" or "HALF_DAY" or "ABSENT"))
        {
            return ServiceResult<ProjectedUpdateSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "Projected attendance status must be PRESENT, HALF_DAY, or ABSENT.",
                auth);
        }

        if (request.EmployeeIds.Count == 0 || request.Dates.Count == 0)
        {
            return ServiceResult<ProjectedUpdateSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "Select at least one employee and one date for projected attendance.",
                auth);
        }

        string? remarks = string.IsNullOrWhiteSpace(request.Remarks) ? null : request.Remarks.Trim();
        if (remarks?.Length > 250)
        {
            return ServiceResult<ProjectedUpdateSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "Remarks must be 250 characters or fewer.",
                auth);
        }

        DateOnly todayLocal = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        List<DateOnly> distinctDates = request.Dates.Distinct().Order().ToList();
        if (distinctDates.Any(d => d < todayLocal))
        {
            return ServiceResult<ProjectedUpdateSummary>.Fail(
                ServiceErrorCode.ValidationError,
                $"Projected attendance can only be declared for today ({todayLocal:yyyy-MM-dd}) or future working days.",
                auth);
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        PayrollPeriod period = PaySchedule.ForDate(request.PeriodStart, history);

        if (distinctDates.Any(d => d < period.Start || d > period.End))
        {
            return ServiceResult<ProjectedUpdateSummary>.Fail(
                ServiceErrorCode.ValidationError,
                $"All projected dates must fall within the selected cutoff ({period.Label}).",
                auth);
        }

        List<long> distinctEmpIds = request.EmployeeIds.Distinct().ToList();
        List<EmployeeEntity> employees = await db.Employees
            .AsNoTracking()
            .Where(e => distinctEmpIds.Contains(e.EmployeeId)
                && e.Role == AuthRepository.RoleEmployee
                && e.Status == "ACTIVE"
                && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
            .ToListAsync(ct);

        if (employees.Count == 0)
        {
            return ServiceResult<ProjectedUpdateSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "No active regular employees in the active company matched the selection.",
                auth);
        }

        HashSet<DateOnly> holidays = (await db.Holidays
            .AsNoTracking()
            .Where(h => h.CompanyId == companyId && distinctDates.Contains(h.HolidayDate))
            .Select(h => h.HolidayDate)
            .ToListAsync(ct))
            .ToHashSet();

        List<AttendanceEntity> existingRows = await db.AttendanceRecords
            .Where(a => a.CompanyId == companyId
                && distinctEmpIds.Contains(a.EmployeeId)
                && distinctDates.Contains(a.AttendanceDate))
            .ToListAsync(ct);
        var existingByKey = existingRows.ToDictionary(a => (a.EmployeeId, a.AttendanceDate));

        decimal daysWorked = status switch
        {
            "PRESENT" => 1.0m,
            "HALF_DAY" => 0.5m,
            _ => 0.0m
        };

        DateTimeOffset now = _timeProvider.GetUtcNow();
        int updatedCount = 0;
        int skippedNonWorking = 0;
        int skippedActual = 0;
        var datesToWrite = new HashSet<DateOnly>();
        var pendingOps = new List<(EmployeeEntity Emp, DateOnly Date, AttendanceEntity? Existing)>();

        foreach (EmployeeEntity emp in employees)
        {
            foreach (DateOnly date in distinctDates)
            {
                if (date < emp.DateHired
                    || AttendanceUnconfirmedHelper.IsRestDay(emp.WorkingDays, date)
                    || holidays.Contains(date))
                {
                    skippedNonWorking++;
                    continue;
                }

                existingByKey.TryGetValue((emp.EmployeeId, date), out AttendanceEntity? existing);
                if (existing is not null && !existing.IsProjected)
                {
                    skippedActual++;
                    continue;
                }

                pendingOps.Add((emp, date, existing));
                datesToWrite.Add(date);
            }
        }

        IReadOnlyList<string> reopenedPeriods = [];
        if (pendingOps.Count > 0)
        {
            var lockCheck = await CheckAndHandlePayrollLocksAsync(
                db, companyId, datesToWrite.ToList(), request.ConfirmReopenApproved, auth.Actor.EmployeeId, now,
                $"Projected attendance ({status}) declared", ct);
            if (!lockCheck.IsSuccess)
            {
                return ServiceResult<ProjectedUpdateSummary>.Fail(lockCheck.ErrorCode, lockCheck.Message, auth);
            }
            reopenedPeriods = lockCheck.Data ?? [];

            foreach (var (emp, date, existing) in pendingOps)
            {
                ShiftTimes shift = ShiftTimes.Of(shifts.For(emp.ShiftId));
                AttendanceEntity target = existing ?? new AttendanceEntity
                {
                    EmployeeId = emp.EmployeeId,
                    CompanyId = companyId,
                    AttendanceDate = date,
                    CreatedAt = now
                };
                if (existing is null)
                {
                    db.AttendanceRecords.Add(target);
                }

                target.AttendanceStatus = status;
                target.IsProjected = true;
                target.ReconciledFromProjected = false;
                target.DaysWorked = daysWorked;
                target.ScheduledMinutes = shift.WorkingMinutes;
                target.LateMinutes = 0;
                target.OvertimeHours = 0m;
                target.UndertimeHours = 0m;
                target.NightMinutes = 0;
                target.AmIn = null;
                target.AmOut = null;
                target.PmIn = null;
                target.PmOut = null;
                target.OtIn = null;
                target.OtOut = null;
                target.Remarks = remarks ?? "Projected Attendance";
                target.RecordedBy = auth.Actor.EmployeeId;
                target.UpdatedAt = now;
                updatedCount++;
            }

            db.AuditLogs.Add(new AuditLogEntity
            {
                EmployeeId = auth.Actor.EmployeeId,
                CompanyId = companyId,
                Module = AuditModuleAttendance,
                Action = "SET_PROJECTED",
                TableName = "attendance",
                RecordId = null,
                NewValues = JsonSerializer.Serialize(new
                {
                    period = period.Label,
                    status,
                    updated_count = updatedCount,
                    skipped_non_working = skippedNonWorking,
                    skipped_actual = skippedActual,
                    reopened_periods = reopenedPeriods
                }),
                CreatedAt = now
            });

            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return ServiceResult<ProjectedUpdateSummary>.Ok(
            new ProjectedUpdateSummary(updatedCount, skippedNonWorking, skippedActual, reopenedPeriods),
            auth);
    }

    public Task<ServiceResult<ProjectedUpdateSummary>> RemoveProjectedAttendanceAsync(
        string? sessionToken,
        long companyId,
        RemoveProjectedAttendanceRequest request,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => RemoveProjectedAttendanceCoreAsync(sessionToken, companyId, request, ct));

    private async Task<ServiceResult<ProjectedUpdateSummary>> RemoveProjectedAttendanceCoreAsync(
        string? sessionToken,
        long companyId,
        RemoveProjectedAttendanceRequest request,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<ProjectedUpdateSummary>.FromAuthorizationFailure(auth);
        }

        if (request.EmployeeIds.Count == 0 || request.Dates.Count == 0)
        {
            return ServiceResult<ProjectedUpdateSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "Select at least one employee and one date to remove projected attendance.",
                auth);
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        List<long> empIds = request.EmployeeIds.Distinct().ToList();
        List<DateOnly> dates = request.Dates.Distinct().ToList();

        List<AttendanceEntity> existing = await db.AttendanceRecords
            .Where(a => a.CompanyId == companyId && empIds.Contains(a.EmployeeId) && dates.Contains(a.AttendanceDate))
            .ToListAsync(ct);

        List<AttendanceEntity> projectedRows = existing.Where(a => a.IsProjected).ToList();
        int skippedActual = existing.Count - projectedRows.Count;

        IReadOnlyList<string> reopenedPeriods = [];
        if (projectedRows.Count > 0)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            var lockCheck = await CheckAndHandlePayrollLocksAsync(
                db, companyId, projectedRows.Select(p => p.AttendanceDate).Distinct().ToList(),
                request.ConfirmReopenApproved, auth.Actor.EmployeeId, now,
                "Projected attendance removed", ct);
            if (!lockCheck.IsSuccess)
            {
                return ServiceResult<ProjectedUpdateSummary>.Fail(lockCheck.ErrorCode, lockCheck.Message, auth);
            }
            reopenedPeriods = lockCheck.Data ?? [];

            db.AttendanceRecords.RemoveRange(projectedRows);
            db.AuditLogs.Add(new AuditLogEntity
            {
                EmployeeId = auth.Actor.EmployeeId,
                CompanyId = companyId,
                Module = AuditModuleAttendance,
                Action = "REMOVE_PROJECTED",
                TableName = "attendance",
                RecordId = null,
                NewValues = JsonSerializer.Serialize(new
                {
                    removed_count = projectedRows.Count,
                    skipped_actual = skippedActual,
                    reopened_periods = reopenedPeriods
                }),
                CreatedAt = now
            });

            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return ServiceResult<ProjectedUpdateSummary>.Ok(
            new ProjectedUpdateSummary(projectedRows.Count, 0, skippedActual, reopenedPeriods),
            auth);
    }

    public async Task<ServiceResult<AttendancePeriodSummaryDto>> GetAttendanceSummaryAsync(
        string? sessionToken,
        long companyId,
        DateOnly periodStart,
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
            return ServiceResult<AttendancePeriodSummaryDto>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        PayrollPeriod period = PaySchedule.ForDate(periodStart, history);

        HashSet<DateOnly> holidays = (await db.Holidays
            .AsNoTracking()
            .Where(h => h.CompanyId == companyId && h.HolidayDate >= period.Start && h.HolidayDate <= period.End)
            .Select(h => h.HolidayDate)
            .ToListAsync(ct))
            .ToHashSet();

        var activeEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => e.Role == AuthRepository.RoleEmployee
                && e.Status == "ACTIVE"
                && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
            .Select(e => new { e.EmployeeId, e.EmployeeCode, e.EmployeeName, e.WorkingDays, e.DateHired, IsActive = true })
            .ToListAsync(ct);

        List<AttendanceEntity> recorded = await db.AttendanceRecords
            .AsNoTracking()
            .Include(a => a.Employee)
            .Where(a => a.CompanyId == companyId
                && a.Employee.Role == AuthRepository.RoleEmployee
                && a.AttendanceDate >= period.Start
                && a.AttendanceDate <= period.End)
            .ToListAsync(ct);

        var recordsByEmp = recorded.GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
        var activeIds = activeEmployees.Select(e => e.EmployeeId).ToHashSet();

        var activeWithRecords = activeEmployees
            .Where(e => recordsByEmp.ContainsKey(e.EmployeeId))
            .ToList();

        var activeWithoutAttendance = activeEmployees
            .Where(e => !recordsByEmp.ContainsKey(e.EmployeeId))
            .OrderBy(e => e.EmployeeName, StringComparer.OrdinalIgnoreCase)
            .Select(e => new StagedEmployeeOption(e.EmployeeId, e.EmployeeCode, e.EmployeeName))
            .ToList();

        var inactiveWithRecords = recorded
            .Where(a => !activeIds.Contains(a.EmployeeId))
            .Select(a => a.Employee)
            .DistinctBy(e => e.EmployeeId)
            .Select(e => new { e.EmployeeId, e.EmployeeCode, e.EmployeeName, e.WorkingDays, e.DateHired, IsActive = false })
            .ToList();

        var allPeople = activeWithRecords.Concat(inactiveWithRecords)
            .OrderBy(e => e.EmployeeName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rows = new List<AttendanceEmployeeSummaryRow>(allPeople.Count);
        int totalUnconfirmed = 0;

        foreach (var emp in allPeople)
        {
            List<AttendanceEntity> empDays = recordsByEmp[emp.EmployeeId];
            HashSet<DateOnly> recordedDates = empDays.Select(d => d.AttendanceDate).ToHashSet();

            int scheduledWorkingDays = 0;
            int virtualUnconfirmed = 0;
            if (emp.IsActive)
            {
                List<DateOnly> workingDays = AttendanceUnconfirmedHelper.GetScheduledWorkingDays(
                    period.Start, period.End, emp.WorkingDays, emp.DateHired, holidays);
                scheduledWorkingDays = workingDays.Count;
                virtualUnconfirmed = workingDays.Count(d => !recordedDates.Contains(d));
            }

            int explicitUnconfirmed = empDays.Count(d =>
                string.Equals(d.AttendanceStatus, PunchMetrics.Unconfirmed.Status, StringComparison.OrdinalIgnoreCase));
            int empUnconfirmed = virtualUnconfirmed + explicitUnconfirmed;
            totalUnconfirmed += empUnconfirmed;

            decimal actualWorked = empDays.Where(d => !d.IsProjected).Sum(d => d.DaysWorked);
            decimal projectedWorked = empDays.Where(d => d.IsProjected).Sum(d => d.DaysWorked);
            int absentDays = empDays.Count(d => string.Equals(d.AttendanceStatus, "ABSENT", StringComparison.OrdinalIgnoreCase));
            int lateMinutes = empDays.Sum(d => d.LateMinutes);
            decimal undertimeHours = empDays.Sum(d => d.UndertimeHours);
            decimal overtimeHours = empDays.Sum(d => d.OvertimeHours);

            rows.Add(new AttendanceEmployeeSummaryRow(
                emp.EmployeeId,
                emp.EmployeeCode,
                emp.EmployeeName,
                scheduledWorkingDays,
                actualWorked,
                projectedWorked,
                absentDays,
                lateMinutes,
                undertimeHours,
                overtimeHours,
                empUnconfirmed));
        }

        return ServiceResult<AttendancePeriodSummaryDto>.Ok(
            new AttendancePeriodSummaryDto(
                period.Start,
                period.End,
                period.Label,
                totalUnconfirmed,
                rows,
                activeWithoutAttendance),
            auth);
    }

    // =========================================================================
    // 3. Retained Uploaded Files & Original Download
    // =========================================================================

    public async Task<ServiceResult<IReadOnlyList<UploadedAttendanceFileDto>>> ListUploadedFilesAsync(
        string? sessionToken,
        long companyId,
        DateOnly? periodStart = null,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<IReadOnlyList<UploadedAttendanceFileDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        IQueryable<AttendanceFileEntity> query = db.AttendanceFiles
            .AsNoTracking()
            .Include(f => f.PayrollPeriod)
            .Include(f => f.UploadedByEmployee)
            .Where(f => f.CompanyId == companyId);

        if (periodStart.HasValue)
        {
            query = query.Where(f => f.PayrollPeriod.StartDate == periodStart.Value);
        }

        List<AttendanceFileEntity> files = (await query
            .OrderByDescending(f => f.AttendanceFileId)
            .ToListAsync(ct))
            .OrderByDescending(f => f.UploadedAt)
            .ToList();

        IReadOnlyList<UploadedAttendanceFileDto> list = files.Select(f =>
        {
            var p = new PayrollPeriod(f.PayrollPeriod.StartDate, f.PayrollPeriod.EndDate, f.PayrollPeriod.PayDate, f.PayrollPeriod.Cutoff);
            return new UploadedAttendanceFileDto(
                f.AttendanceFileId,
                f.FileName,
                p.Label,
                p.Start,
                p.End,
                f.UploadedAt,
                f.UploadedByEmployee?.EmployeeName,
                f.OriginalSizeBytes,
                f.StoredSizeBytes,
                f.Compression,
                f.Status,
                f.DuplicateOverride,
                f.ExtractedRowCount,
                f.CommittedRowCount,
                !string.IsNullOrWhiteSpace(f.StorageBucket) && !string.IsNullOrWhiteSpace(f.StoragePath),
                f.SkippedRowCount);
        }).ToList();

        return ServiceResult<IReadOnlyList<UploadedAttendanceFileDto>>.Ok(list, auth);
    }

    public async Task<ServiceResult<bool>> DownloadOriginalFileAsync(
        string? sessionToken,
        long companyId,
        long attendanceFileId,
        string destinationPath,
        CancellationToken ct = default)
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

        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.ValidationError, "Destination path is required.", auth);
        }

        await using var db = _contextFactory();
        AttendanceFileEntity? file = await db.AttendanceFiles
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.AttendanceFileId == attendanceFileId && f.CompanyId == companyId, ct);

        if (file is null)
        {
            return ServiceResult<bool>.Fail(ServiceErrorCode.NotFound, "Uploaded attendance file not found.", auth);
        }

        if (string.IsNullOrWhiteSpace(file.StorageBucket) || string.IsNullOrWhiteSpace(file.StoragePath))
        {
            return ServiceResult<bool>.Fail(
                ServiceErrorCode.NotFound,
                "This legacy attendance import does not have a retained file in storage.",
                auth);
        }

        ServiceResult<byte[]> download = await _storageClient.DownloadAndDecompressAsync(
            file.StorageBucket,
            file.StoragePath,
            file.Compression,
            ct);

        if (!download.IsSuccess || download.Data is null)
        {
            return ServiceResult<bool>.Fail(download.ErrorCode, download.Message, auth);
        }

        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
        await File.WriteAllBytesAsync(destinationPath, download.Data, ct);

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = "DOWNLOAD_FILE",
            TableName = "attendance_files",
            RecordId = file.AttendanceFileId,
            NewValues = JsonSerializer.Serialize(new { file_name = file.FileName, storage_path = file.StoragePath }),
            CreatedAt = _timeProvider.GetUtcNow()
        });
        await db.SaveChangesAsync(ct);

        return ServiceResult<bool>.Ok(true, auth);
    }

    // =========================================================================
    // 4. Post-Distribution Attendance Adjustments (payroll_adjustments + 1:1 detail)
    // =========================================================================

    public async Task<ServiceResult<AttendanceAdjustmentPreviewDto>> PreviewPostDistributionAdjustmentAsync(
        string? sessionToken,
        long companyId,
        CreatePostDistributionAdjustmentRequest request,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AttendanceAdjustmentPreviewDto>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        var calc = await EvaluateAdjustmentDeltaAsync(db, companyId, request, ct);
        if (!calc.IsSuccess || calc.Data is null)
        {
            return ServiceResult<AttendanceAdjustmentPreviewDto>.Fail(calc.ErrorCode, calc.Message, auth);
        }

        AdjustmentCalculation c = calc.Data;
        return ServiceResult<AttendanceAdjustmentPreviewDto>.Ok(
            new AttendanceAdjustmentPreviewDto(
                c.SourceAttendance?.AttendanceId,
                c.OriginalDaysWorked,
                c.OriginalOvertimeHours,
                c.OriginalUndertimeHours,
                c.OriginalLateMinutes,
                c.OriginalNightMinutes,
                c.DailyRate,
                c.ScheduledMinutes,
                c.PayDelta),
            auth);
    }

    public Task<ServiceResult<AttendanceAdjustmentDto>> CreatePostDistributionAdjustmentAsync(
        string? sessionToken,
        long companyId,
        CreatePostDistributionAdjustmentRequest request,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => CreatePostDistributionAdjustmentCoreAsync(sessionToken, companyId, request, ct));

    private async Task<ServiceResult<AttendanceAdjustmentDto>> CreatePostDistributionAdjustmentCoreAsync(
        string? sessionToken,
        long companyId,
        CreatePostDistributionAdjustmentRequest request,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AttendanceAdjustmentDto>.FromAuthorizationFailure(auth);
        }

        string reason = (request.Reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(ServiceErrorCode.ValidationError, "Adjustment reason is required.", auth);
        }
        if (reason.Length > 250)
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(ServiceErrorCode.ValidationError, "Reason must be 250 characters or fewer.", auth);
        }

        if (request.CorrectedDaysWorked is < 0m or > 1m
            || request.CorrectedOvertimeHours < 0m
            || request.CorrectedUndertimeHours < 0m
            || request.CorrectedLateMinutes < 0
            || request.CorrectedNightMinutes < 0)
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(
                ServiceErrorCode.ValidationError,
                "Corrected attendance metrics cannot be negative, and days worked must be between 0 and 1.",
                auth);
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var calcResult = await EvaluateAdjustmentDeltaAsync(db, companyId, request, ct);
        if (!calcResult.IsSuccess || calcResult.Data is null)
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(calcResult.ErrorCode, calcResult.Message, auth);
        }

        AdjustmentCalculation calc = calcResult.Data;
        if (calc.PayDelta == 0m)
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(
                ServiceErrorCode.ValidationError,
                "The corrected metrics produce a zero pay difference. No adjustment was created.",
                auth);
        }

        bool duplicatePending = await db.PayrollAdjustments
            .AnyAsync(a => a.EmployeeId == request.EmployeeId
                && a.AdjustmentType == "ATTENDANCE"
                && a.Status == "PENDING"
                && a.OriginPayrollDetail.Payroll.CompanyId == companyId
                && a.AttendanceDetail != null
                && a.AttendanceDetail.AttendanceDate == request.AttendanceDate, ct);

        if (duplicatePending)
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(
                ServiceErrorCode.ValidationError,
                $"A PENDING attendance adjustment already exists for {calc.Employee.EmployeeCode} on {request.AttendanceDate:yyyy-MM-dd}. Void it first before creating a replacement.",
                auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        var adjustment = new PayrollAdjustmentEntity
        {
            EmployeeId = request.EmployeeId,
            OriginPayrollDetailId = calc.OriginDetail.PayrollDetailId,
            AdjustmentType = "ATTENDANCE",
            Amount = calc.PayDelta,
            Reason = reason,
            Status = "PENDING",
            AppliedPayrollId = null,
            CreatedBy = auth.Actor.EmployeeId,
            CreatedAt = now,
            UpdatedAt = now,
            AttendanceDetail = new AttendanceAdjustmentDetailEntity
            {
                SourceAttendanceId = calc.SourceAttendance?.AttendanceId,
                AttendanceDate = request.AttendanceDate,
                OriginalDaysWorked = calc.OriginalDaysWorked,
                CorrectedDaysWorked = request.CorrectedDaysWorked,
                OriginalOvertimeHours = calc.OriginalOvertimeHours,
                CorrectedOvertimeHours = request.CorrectedOvertimeHours,
                OriginalUndertimeHours = calc.OriginalUndertimeHours,
                CorrectedUndertimeHours = request.CorrectedUndertimeHours,
                OriginalLateMinutes = calc.OriginalLateMinutes,
                CorrectedLateMinutes = request.CorrectedLateMinutes,
                OriginalNightMinutes = calc.OriginalNightMinutes,
                CorrectedNightMinutes = request.CorrectedNightMinutes
            }
        };

        db.PayrollAdjustments.Add(adjustment);
        await db.SaveChangesAsync(ct);

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = "CREATE_ADJUSTMENT",
            TableName = "payroll_adjustments",
            RecordId = adjustment.AdjustmentId,
            NewValues = JsonSerializer.Serialize(new
            {
                employee_code = calc.Employee.EmployeeCode,
                attendance_date = request.AttendanceDate,
                origin_payroll_detail_id = calc.OriginDetail.PayrollDetailId,
                daily_rate_used = calc.DailyRate,
                scheduled_minutes_used = calc.ScheduledMinutes,
                pay_delta = calc.PayDelta,
                reason
            }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var period = new PayrollPeriod(
            calc.Payroll.PayrollPeriod.StartDate,
            calc.Payroll.PayrollPeriod.EndDate,
            calc.Payroll.PayrollPeriod.PayDate,
            calc.Payroll.PayrollPeriod.Cutoff);

        return ServiceResult<AttendanceAdjustmentDto>.Ok(
            new AttendanceAdjustmentDto(
                adjustment.AdjustmentId,
                calc.Employee.EmployeeId,
                calc.Employee.EmployeeCode,
                calc.Employee.EmployeeName,
                calc.OriginDetail.PayrollDetailId,
                period.Start,
                period.End,
                period.Label,
                request.AttendanceDate,
                calc.SourceAttendance?.AttendanceId,
                calc.OriginalDaysWorked,
                request.CorrectedDaysWorked,
                calc.OriginalOvertimeHours,
                request.CorrectedOvertimeHours,
                calc.OriginalUndertimeHours,
                request.CorrectedUndertimeHours,
                calc.OriginalLateMinutes,
                request.CorrectedLateMinutes,
                calc.OriginalNightMinutes,
                request.CorrectedNightMinutes,
                calc.DailyRate,
                calc.ScheduledMinutes,
                adjustment.Amount,
                adjustment.Status,
                adjustment.Reason,
                adjustment.AppliedPayrollId,
                auth.Actor.FullName,
                adjustment.CreatedAt,
                null,
                null,
                null),
            auth);
    }

    public async Task<ServiceResult<IReadOnlyList<AttendanceAdjustmentDto>>> ListAdjustmentsAsync(
        string? sessionToken,
        long companyId,
        CancellationToken ct = default)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<IReadOnlyList<AttendanceAdjustmentDto>>.FromAuthorizationFailure(auth);
        }

        await using var db = _contextFactory();
        List<PayrollAdjustmentEntity> items = (await db.PayrollAdjustments
            .AsNoTracking()
            .Include(a => a.Employee).ThenInclude(e => e.Salary)
            .Include(a => a.OriginPayrollDetail).ThenInclude(d => d.Payroll).ThenInclude(p => p.PayrollPeriod)
            .Include(a => a.CreatedByEmployee)
            .Include(a => a.AttendanceDetail!).ThenInclude(ad => ad.VoidedByEmployee)
            .Include(a => a.AttendanceDetail!).ThenInclude(ad => ad.SourceAttendance)
            .Where(a => a.AdjustmentType == "ATTENDANCE"
                && a.AttendanceDetail != null
                && a.OriginPayrollDetail.Payroll.CompanyId == companyId)
            .OrderByDescending(a => a.AdjustmentId)
            .ToListAsync(ct))
            .OrderByDescending(a => a.CreatedAt)
            .ToList();

        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);

        IReadOnlyList<AttendanceAdjustmentDto> dtos = items.Select(a =>
        {
            AttendanceAdjustmentDetailEntity d = a.AttendanceDetail!;
            PayrollPeriodEntity p = a.OriginPayrollDetail.Payroll.PayrollPeriod;
            var period = new PayrollPeriod(p.StartDate, p.EndDate, p.PayDate, p.Cutoff);
            decimal rate = a.OriginPayrollDetail.DailyRate ?? a.Employee.Salary?.BasicSalary ?? 0m;
            int sched = d.SourceAttendance?.ScheduledMinutes
                ?? (shifts.ForOrNull(a.Employee.ShiftId) is { } sh ? ShiftTimes.Of(sh).WorkingMinutes : 480);

            return new AttendanceAdjustmentDto(
                a.AdjustmentId,
                a.EmployeeId,
                a.Employee.EmployeeCode,
                a.Employee.EmployeeName,
                a.OriginPayrollDetailId,
                period.Start,
                period.End,
                period.Label,
                d.AttendanceDate,
                d.SourceAttendanceId,
                d.OriginalDaysWorked,
                d.CorrectedDaysWorked,
                d.OriginalOvertimeHours,
                d.CorrectedOvertimeHours,
                d.OriginalUndertimeHours,
                d.CorrectedUndertimeHours,
                d.OriginalLateMinutes,
                d.CorrectedLateMinutes,
                d.OriginalNightMinutes,
                d.CorrectedNightMinutes,
                rate,
                sched,
                a.Amount,
                a.Status,
                a.Reason,
                a.AppliedPayrollId,
                a.CreatedByEmployee?.EmployeeName,
                a.CreatedAt,
                d.VoidedByEmployee?.EmployeeName,
                d.VoidedAt,
                d.VoidReason);
        }).ToList();

        return ServiceResult<IReadOnlyList<AttendanceAdjustmentDto>>.Ok(dtos, auth);
    }

    public Task<ServiceResult<AttendanceAdjustmentDto>> VoidAdjustmentAsync(
        string? sessionToken,
        long companyId,
        long adjustmentId,
        string voidReason,
        CancellationToken ct = default) =>
        ConcurrentWrite.RunAsync(() => VoidAdjustmentCoreAsync(sessionToken, companyId, adjustmentId, voidReason, ct));

    private async Task<ServiceResult<AttendanceAdjustmentDto>> VoidAdjustmentCoreAsync(
        string? sessionToken,
        long companyId,
        long adjustmentId,
        string voidReason,
        CancellationToken ct)
    {
        AuthorizationResult auth = await _authorizationService.AuthorizeAsync(
            sessionToken,
            Permission.ManageAttendance,
            targetCompanyId: companyId,
            ct: ct);
        if (!auth.IsAllowed || auth.Actor is null)
        {
            return ServiceResult<AttendanceAdjustmentDto>.FromAuthorizationFailure(auth);
        }

        string trimmedReason = (voidReason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedReason))
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(ServiceErrorCode.ValidationError, "A void reason is required.", auth);
        }
        if (trimmedReason.Length > 250)
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(ServiceErrorCode.ValidationError, "Void reason must be 250 characters or fewer.", auth);
        }

        await using var db = _contextFactory();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        PayrollAdjustmentEntity? adj = await db.PayrollAdjustments
            .Include(a => a.Employee).ThenInclude(e => e.Salary)
            .Include(a => a.OriginPayrollDetail).ThenInclude(d => d.Payroll).ThenInclude(p => p.PayrollPeriod)
            .Include(a => a.CreatedByEmployee)
            .Include(a => a.AttendanceDetail!).ThenInclude(ad => ad.SourceAttendance)
            .FirstOrDefaultAsync(a => a.AdjustmentId == adjustmentId
                && a.AdjustmentType == "ATTENDANCE"
                && a.AttendanceDetail != null
                && a.OriginPayrollDetail.Payroll.CompanyId == companyId, ct);

        if (adj is null)
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(ServiceErrorCode.NotFound, "Attendance adjustment not found.", auth);
        }

        if (adj.Status == "APPLIED")
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(
                ServiceErrorCode.Conflict,
                "This adjustment has already been applied to a payroll and cannot be voided.",
                auth);
        }

        if (adj.Status == "CANCELLED")
        {
            return ServiceResult<AttendanceAdjustmentDto>.Fail(
                ServiceErrorCode.Conflict,
                "This adjustment is already cancelled.",
                auth);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        adj.Status = "CANCELLED";
        adj.UpdatedAt = now;
        adj.AttendanceDetail!.VoidedBy = auth.Actor.EmployeeId;
        adj.AttendanceDetail.VoidedAt = now;
        adj.AttendanceDetail.VoidReason = trimmedReason;

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = "VOID_ADJUSTMENT",
            TableName = "payroll_adjustments",
            RecordId = adj.AdjustmentId,
            OldValues = JsonSerializer.Serialize(new { status = "PENDING", amount = adj.Amount }),
            NewValues = JsonSerializer.Serialize(new { status = "CANCELLED", void_reason = trimmedReason }),
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        PayrollPeriodEntity p = adj.OriginPayrollDetail.Payroll.PayrollPeriod;
        var period = new PayrollPeriod(p.StartDate, p.EndDate, p.PayDate, p.Cutoff);
        AttendanceAdjustmentDetailEntity d = adj.AttendanceDetail;
        decimal rate = adj.OriginPayrollDetail.DailyRate ?? adj.Employee.Salary?.BasicSalary ?? 0m;

        return ServiceResult<AttendanceAdjustmentDto>.Ok(
            new AttendanceAdjustmentDto(
                adj.AdjustmentId,
                adj.EmployeeId,
                adj.Employee.EmployeeCode,
                adj.Employee.EmployeeName,
                adj.OriginPayrollDetailId,
                period.Start,
                period.End,
                period.Label,
                d.AttendanceDate,
                d.SourceAttendanceId,
                d.OriginalDaysWorked,
                d.CorrectedDaysWorked,
                d.OriginalOvertimeHours,
                d.CorrectedOvertimeHours,
                d.OriginalUndertimeHours,
                d.CorrectedUndertimeHours,
                d.OriginalLateMinutes,
                d.CorrectedLateMinutes,
                d.OriginalNightMinutes,
                d.CorrectedNightMinutes,
                rate,
                d.SourceAttendance?.ScheduledMinutes ?? 480,
                adj.Amount,
                adj.Status,
                adj.Reason,
                adj.AppliedPayrollId,
                adj.CreatedByEmployee?.EmployeeName,
                adj.CreatedAt,
                auth.Actor.FullName,
                d.VoidedAt,
                d.VoidReason),
            auth);
    }

    // =========================================================================
    // 5. Legacy Direct Import & Company Listing (Backwards Compatible)
    // =========================================================================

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
        if (extension is not ".xlsx" and not ".xls" and not ".csv")
        {
            return ServiceResult<AttendanceImportSummary>.Fail(
                ServiceErrorCode.ValidationError,
                "Unsupported file format. Please upload an Excel (.xls, .xlsx) or CSV (.csv) attendance file.");
        }

        byte[] rawBytes = await File.ReadAllBytesAsync(filePath, ct);
        IReadOnlyList<ExtractedAttendanceRow> parsedRows;
        try
        {
            parsedRows = _parserDispatcher.Parse(Path.GetFileName(filePath), rawBytes);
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
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        List<(DateOnly Start, DateOnly End)> locked = await PayrollPeriodStore.LockedRangesAsync(db, companyId, ct);

        long resolvedPeriodId = await ResolveOrCreatePayrollPeriodAsync(
            db, companyId, history, payrollPeriodId,
            parsedRows.FirstOrDefault(r => r.AttendanceDate.HasValue)?.AttendanceDate ?? DateOnly.FromDateTime(now.UtcDateTime),
            now, ct);

        var fileEntity = new AttendanceFileEntity
        {
            CompanyId = companyId,
            PayrollPeriodId = resolvedPeriodId,
            FileName = Path.GetFileName(filePath),
            FileHash = Convert.ToHexString(SHA256.HashData(rawBytes)).ToLowerInvariant(),
            OriginalSizeBytes = rawBytes.Length,
            StoredSizeBytes = 0,
            ContentType = SupabaseStorageClient.ResolveOriginalContentType(filePath),
            Compression = "NONE",
            ExtractedRowCount = parsedRows.Count,
            Status = "COMMITTED",
            UploadedBy = auth.Actor.EmployeeId,
            UploadedAt = now,
            CommittedBy = auth.Actor.EmployeeId,
            CommittedAt = now
        };
        db.AttendanceFiles.Add(fileEntity);
        await db.SaveChangesAsync(ct);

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

        foreach (ExtractedAttendanceRow row in parsedRows)
        {
            string codeRaw = (row.EmployeeCode ?? string.Empty).Trim();
            string codeKey = codeRaw.ToLowerInvariant();
            string? errorReason = row.ParseError;
            EmployeeEntity? matched = null;

            if (errorReason is null)
            {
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
            }

            if (errorReason is not null)
            {
                db.AttendanceImports.Add(new AttendanceImportEntity
                {
                    AttendanceFileId = fileEntity.AttendanceFileId,
                    RowNumber = row.RowNumber,
                    SourceSheet = Truncate(row.SourceSheet, 40),
                    EmployeeCode = string.IsNullOrWhiteSpace(codeRaw) ? null : codeRaw,
                    RawEmployeeName = Truncate(row.RawEmployeeName, 150),
                    AttendanceDate = row.AttendanceDate,
                    DaysWorked = row.DaysWorked,
                    OvertimeHours = row.OvertimeHours,
                    UndertimeHours = row.UndertimeHours,
                    MatchedEmployeeId = matched?.EmployeeId,
                    Status = RowStatusError,
                    ErrorMessage = Truncate(errorReason, 250),
                    UpdatedBy = auth.Actor.EmployeeId,
                    UpdatedAt = now
                });

                rowErrors.Add(new AttendanceImportRowError(row.RowNumber, codeRaw, errorReason));
                continue;
            }

            DateOnly attDate = row.AttendanceDate!.Value;
            ShiftTimes shift = ShiftTimes.Of(shifts.For(matched!.ShiftId));
            bool hasTimes = row.AmIn.HasValue || row.AmOut.HasValue || row.PmIn.HasValue || row.PmOut.HasValue
                || row.OtIn.HasValue || row.OtOut.HasValue;

            PunchMetrics metrics;
            if (row.HasBadTime)
            {
                metrics = PunchMetrics.Unconfirmed;
            }
            else if (hasTimes)
            {
                metrics = PunchMetrics.Compute(
                    row.AmIn, row.AmOut, row.PmIn, row.PmOut, row.OtIn, row.OtOut,
                    shift, PaySchedule.SettingsFor(attDate, history));
            }
            else
            {
                decimal dw = row.DaysWorked ?? (row.RawStatus?.Equals("HALF_DAY", StringComparison.OrdinalIgnoreCase) == true ? 0.5m
                    : row.RawStatus?.Equals("PRESENT", StringComparison.OrdinalIgnoreCase) == true ? 1m
                    : 0m);
                metrics = new PunchMetrics(
                    NormalizeAttendanceStatus(row.RawStatus, dw),
                    Math.Clamp(dw, 0m, 1m),
                    Math.Max(0, row.LateMinutes ?? 0),
                    (int)Math.Round(Math.Max(0m, row.UndertimeHours ?? 0m) * 60m),
                    (int)Math.Round(Math.Max(0m, row.OvertimeHours ?? 0m) * 60m),
                    0);
            }

            AttendanceEntity? existing = await db.AttendanceRecords
                .FirstOrDefaultAsync(a => a.EmployeeId == matched.EmployeeId && a.CompanyId == companyId && a.AttendanceDate == attDate, ct);

            bool wasProjected = existing?.IsProjected == true;
            if (existing is null)
            {
                existing = new AttendanceEntity
                {
                    EmployeeId = matched.EmployeeId,
                    CompanyId = companyId,
                    AttendanceDate = attDate,
                    CreatedAt = now
                };
                db.AttendanceRecords.Add(existing);
            }

            metrics.ApplyTo(existing);
            existing.ScheduledMinutes = shift.WorkingMinutes;
            existing.AmIn = row.AmIn;
            existing.AmOut = row.AmOut;
            existing.PmIn = row.PmIn;
            existing.PmOut = row.PmOut;
            existing.OtIn = row.OtIn;
            existing.OtOut = row.OtOut;
            existing.IsProjected = false;
            if (wasProjected)
            {
                existing.ReconciledFromProjected = true;
            }
            existing.AttendanceFileId = fileEntity.AttendanceFileId;
            existing.Remarks = row.Remarks;
            existing.RecordedBy = auth.Actor.EmployeeId;
            existing.UpdatedAt = now;

            importedCount++;
        }

        fileEntity.CommittedRowCount = importedCount;

        db.AuditLogs.Add(new AuditLogEntity
        {
            EmployeeId = auth.Actor.EmployeeId,
            CompanyId = companyId,
            Module = AuditModuleAttendance,
            Action = "IMPORT",
            TableName = "attendance_files",
            RecordId = fileEntity.AttendanceFileId,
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
        return entities.Select(MapAttendanceRecord).ToList();
    }

    // =========================================================================
    // Internal Helpers: Validation, Payroll Lock/Reopen, Pay Delta, Mapping
    // =========================================================================

    private sealed class ValidationContext
    {
        public required long CompanyId { get; init; }
        public required PayrollPeriod Period { get; init; }
        public required Dictionary<string, EmployeeEntity> AllEmployeesByCode { get; init; }
        public required Dictionary<long, EmployeeEntity> ActiveCompanyEmployeesById { get; init; }
        public required Dictionary<(long EmployeeId, DateOnly Date), AttendanceEntity> ExistingAttendance { get; init; }
        public required HashSet<DateOnly> Holidays { get; init; }
        public required List<(DateOnly Start, DateOnly End)> DistributedRanges { get; init; }
    }

    private static async Task<ValidationContext> LoadValidationContextAsync(
        PayrollDbContext db,
        long companyId,
        PayrollPeriod period,
        CancellationToken ct)
    {
        List<EmployeeEntity> allEmployees = await db.Employees
            .AsNoTracking()
            .Include(e => e.EmployeeCompanies)
            .ToListAsync(ct);

        var allByCode = new Dictionary<string, EmployeeEntity>(StringComparer.OrdinalIgnoreCase);
        var activeInCompanyById = new Dictionary<long, EmployeeEntity>();

        foreach (EmployeeEntity e in allEmployees)
        {
            string trimmedCode = (e.EmployeeCode ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(trimmedCode) && !allByCode.ContainsKey(trimmedCode))
            {
                allByCode[trimmedCode] = e;
            }

            if (string.Equals(e.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase)
                && e.EmployeeCompanies.Any(ec => ec.CompanyId == companyId))
            {
                activeInCompanyById[e.EmployeeId] = e;
            }
        }

        Dictionary<(long, DateOnly), AttendanceEntity> existingAttendance = (await db.AttendanceRecords
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.AttendanceDate >= period.Start && a.AttendanceDate <= period.End)
            .ToListAsync(ct))
            .ToDictionary(a => (a.EmployeeId, a.AttendanceDate));

        HashSet<DateOnly> holidays = (await db.Holidays
            .AsNoTracking()
            .Where(h => h.CompanyId == companyId && h.HolidayDate >= period.Start && h.HolidayDate <= period.End)
            .Select(h => h.HolidayDate)
            .ToListAsync(ct))
            .ToHashSet();

        List<(DateOnly Start, DateOnly End)> distributedRanges = (await db.Payrolls
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.Status == "DISTRIBUTED")
            .Select(p => new { p.PayrollPeriod.StartDate, p.PayrollPeriod.EndDate })
            .ToListAsync(ct))
            .Select(p => (p.StartDate, p.EndDate))
            .ToList();

        return new ValidationContext
        {
            CompanyId = companyId,
            Period = period,
            AllEmployeesByCode = allByCode,
            ActiveCompanyEmployeesById = activeInCompanyById,
            ExistingAttendance = existingAttendance,
            Holidays = holidays,
            DistributedRanges = distributedRanges
        };
    }

    private static void ClearPreviewMetrics(AttendanceImportEntity row)
    {
        row.DaysWorked = null;
        row.LateMinutes = null;
        row.OvertimeHours = null;
        row.UndertimeHours = null;
    }

    private static void ValidateStagedRows(
        List<AttendanceImportEntity> rows,
        ValidationContext ctx,
        CompanyShifts shifts,
        SettingHistory history,
        DateTimeOffset now,
        long actorId,
        Dictionary<int, string>? initialParseErrors = null,
        HashSet<int>? badTimeRows = null)
    {
        var seenEmpDates = new HashSet<(long EmployeeId, DateOnly Date)>();

        foreach (AttendanceImportEntity row in rows)
        {
            if (row.IsExcluded)
            {
                ClearPreviewMetrics(row);
                row.Status = RowStatusExcluded;
                row.ErrorMessage = null;
                continue;
            }

            if (initialParseErrors is not null && initialParseErrors.TryGetValue(row.RowNumber, out string? parseErr))
            {
                ClearPreviewMetrics(row);
                row.Status = RowStatusError;
                row.ErrorMessage = Truncate(parseErr, 250);
                continue;
            }

            if (badTimeRows is not null && badTimeRows.Contains(row.RowNumber))
            {
                ClearPreviewMetrics(row);
                row.Status = RowStatusError;
                row.ErrorMessage = "One or more punch times could not be parsed.";
                continue;
            }

            // 1. Match employee strictly by trimmed case-insensitive employee_code in the active company
            EmployeeEntity? matched = null;
            string? matchError = null;
            string codeTrimmed = (row.EmployeeCode ?? string.Empty).Trim();

            if (!string.IsNullOrEmpty(codeTrimmed) && ctx.AllEmployeesByCode.TryGetValue(codeTrimmed, out EmployeeEntity? byCode))
            {
                if (!string.Equals(byCode.Role, AuthRepository.RoleEmployee, StringComparison.OrdinalIgnoreCase))
                {
                    matchError = $"Employee '{codeTrimmed}' is not a regular EMPLOYEE record.";
                }
                else if (!byCode.EmployeeCompanies.Any(ec => ec.CompanyId == ctx.CompanyId))
                {
                    matchError = $"Employee '{codeTrimmed}' belongs to a different company.";
                }
                else if (!string.Equals(byCode.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
                {
                    matchError = $"Employee '{codeTrimmed}' is {byCode.Status} and cannot be imported.";
                }
                else
                {
                    matched = byCode;
                }
            }
            else
            {
                matchError = string.IsNullOrEmpty(codeTrimmed)
                    ? "Missing employee code."
                    : $"Unknown employee code '{codeTrimmed}'.";
            }

            row.MatchedEmployeeId = matched?.EmployeeId;

            if (matchError is not null)
            {
                ClearPreviewMetrics(row);
                row.Status = RowStatusError;
                row.ErrorMessage = Truncate(matchError, 250);
                continue;
            }

            // 2. Validate date
            if (!row.AttendanceDate.HasValue)
            {
                ClearPreviewMetrics(row);
                row.Status = RowStatusError;
                row.ErrorMessage = "Missing or invalid attendance date.";
                continue;
            }

            DateOnly date = row.AttendanceDate.Value;
            if (date < ctx.Period.Start || date > ctx.Period.End)
            {
                ClearPreviewMetrics(row);
                row.Status = RowStatusError;
                row.ErrorMessage = $"Date {date:yyyy-MM-dd} is outside selected payroll period ({ctx.Period.Label}).";
                continue;
            }

            if (LockedRange(ctx.DistributedRanges, date) is { } distRange)
            {
                ClearPreviewMetrics(row);
                row.Status = RowStatusError;
                row.ErrorMessage = $"Date {date:yyyy-MM-dd} is inside Distributed cutoff {distRange.Start:MMM d} - {distRange.End:MMM d, yyyy}. Use Post-Distribution Adjustments.";
                continue;
            }

            // 3. Duplicate employee + date in same file (1st kept, 2nd+ flagged ERROR)
            if (matched is not null && !seenEmpDates.Add((matched.EmployeeId, date)))
            {
                ClearPreviewMetrics(row);
                row.Status = RowStatusError;
                row.ErrorMessage = $"Duplicate entry for {matched.EmployeeCode} on {date:yyyy-MM-dd} in this file.";
                continue;
            }

            // 4. Validate punches and compute preview metrics
            bool hasPunches = row.AmIn.HasValue || row.AmOut.HasValue || row.PmIn.HasValue || row.PmOut.HasValue
                || row.OtIn.HasValue || row.OtOut.HasValue;

            if (hasPunches && matched is not null)
            {
                ShiftTimes shift = ShiftTimes.Of(shifts.For(matched.ShiftId));
                PunchMetrics m = PunchMetrics.Compute(
                    row.AmIn, row.AmOut, row.PmIn, row.PmOut, row.OtIn, row.OtOut,
                    shift, PaySchedule.SettingsFor(date, history));

                if (m == PunchMetrics.Unconfirmed)
                {
                    ClearPreviewMetrics(row);
                    bool isUnpaired = IsUnpairedPunchSet(row.AmIn, row.AmOut, row.PmIn, row.PmOut, row.OtIn, row.OtOut);
                    row.Status = isUnpaired ? RowStatusWarningIncomplete : RowStatusError;
                    row.ErrorMessage = isUnpaired
                        ? "Incomplete punch pair (missing 1st Timezone, 2nd Timezone, or OT in/out punch). Complete or clear the pair."
                        : "Invalid punch sequence or shift duration exceeds 18 hours.";
                    continue;
                }

                row.DaysWorked = m.DaysWorked;
                row.LateMinutes = m.LateMinutes;
                row.OvertimeHours = PunchMetrics.Hours(m.OvertimeMinutes);
                row.UndertimeHours = PunchMetrics.Hours(m.UndertimeMinutes);
            }
            else if (!hasPunches && !row.DaysWorked.HasValue)
            {
                // All six punch fields blank -> valid ABSENT.
                row.DaysWorked = 0m;
                row.LateMinutes = 0;
                row.OvertimeHours = 0m;
                row.UndertimeHours = 0m;
            }
            else if (!hasPunches && row.DaysWorked.HasValue)
            {
                // Flat CSV row with pre-supplied DaysWorked and blank punches: preserve non-negative LateMinutes.
                row.LateMinutes = Math.Max(0, row.LateMinutes ?? 0);
            }

            // 5. Existing attendance conflict check
            if (matched is not null && ctx.ExistingAttendance.TryGetValue((matched.EmployeeId, date), out AttendanceEntity? existing))
            {
                row.Status = RowStatusWarningConflict;
                if (existing.IsProjected)
                {
                    row.ConflictResolution = ConflictReconcileProjected;
                    row.ErrorMessage = "Existing Projected attendance will be automatically reconciled on commit.";
                }
                else
                {
                    if (row.ConflictResolution is not (ConflictOverwrite or ConflictKeep))
                    {
                        row.ConflictResolution = null;
                    }
                    row.ErrorMessage = "Attendance already exists for this employee and date. Choose Overwrite or Keep.";
                }
                continue;
            }

            row.ConflictResolution = null;
            row.Status = RowStatusValid;
            row.ErrorMessage = null;
        }
    }

    private static bool IsUnpairedPunchSet(
        TimeOnly? amIn, TimeOnly? amOut,
        TimeOnly? pmIn, TimeOnly? pmOut,
        TimeOnly? otIn, TimeOnly? otOut)
    {
        if ((otIn.HasValue) != (otOut.HasValue))
        {
            return true;
        }

        int regCount = (amIn.HasValue ? 1 : 0) + (amOut.HasValue ? 1 : 0)
            + (pmIn.HasValue ? 1 : 0) + (pmOut.HasValue ? 1 : 0);
        if (regCount is 1 or 3)
        {
            return true;
        }

        if (regCount == 2)
        {
            bool validTwo = (amIn.HasValue && amOut.HasValue)
                || (pmIn.HasValue && pmOut.HasValue)
                || (amIn.HasValue && pmOut.HasValue);
            return !validTwo;
        }

        return false;
    }

    private static AttendanceDraftBatchDto BuildDraftBatchDto(
        AttendanceFileEntity file,
        PayrollPeriod period,
        List<AttendanceImportEntity> orderedRows,
        ValidationContext ctx)
    {
        // Compute effective post-commit TotalPresent and TotalAbsent per active matched employee across [period.Start, period.End].
        var employeeTotals = new Dictionary<long, (decimal TotalPresent, decimal TotalAbsent)>();
        HashSet<long> referencedEmployeeIds = orderedRows
            .Where(r => r.MatchedEmployeeId.HasValue && ctx.ActiveCompanyEmployeesById.ContainsKey(r.MatchedEmployeeId.Value))
            .Select(r => r.MatchedEmployeeId!.Value)
            .ToHashSet();

        foreach (long empId in referencedEmployeeIds)
        {
            EmployeeEntity emp = ctx.ActiveCompanyEmployeesById[empId];
            var effectiveByDate = new Dictionary<DateOnly, decimal>();

            foreach (var ((attEmpId, attDate), att) in ctx.ExistingAttendance)
            {
                if (attEmpId == empId
                    && !att.IsProjected
                    && attDate >= period.Start
                    && attDate <= period.End)
                {
                    effectiveByDate[attDate] = att.DaysWorked;
                }
            }

            foreach (AttendanceImportEntity staged in orderedRows)
            {
                if (staged.IsExcluded
                    || staged.MatchedEmployeeId != empId
                    || !staged.AttendanceDate.HasValue
                    || !staged.DaysWorked.HasValue)
                {
                    continue;
                }

                DateOnly attDate = staged.AttendanceDate.Value;
                if (attDate < period.Start || attDate > period.End)
                {
                    continue;
                }

                bool willApply = staged.Status == RowStatusValid
                    || (staged.Status == RowStatusWarningConflict
                        && staged.ConflictResolution is ConflictOverwrite or ConflictReconcileProjected);

                if (willApply)
                {
                    effectiveByDate[attDate] = staged.DaysWorked.Value;
                }
            }

            decimal totalPresent = effectiveByDate.Values.Sum();
            List<DateOnly> scheduledWorkingDays = AttendanceUnconfirmedHelper.GetScheduledWorkingDays(
                period.Start,
                period.End,
                emp.WorkingDays,
                emp.DateHired,
                ctx.Holidays);
            HashSet<DateOnly> scheduledWorkingDaySet = scheduledWorkingDays.ToHashSet();
            decimal workedOnScheduledDays = effectiveByDate
                .Where(kv => scheduledWorkingDaySet.Contains(kv.Key))
                .Sum(kv => kv.Value);
            decimal totalAbsent = Math.Max(0m, scheduledWorkingDays.Count - workedOnScheduledDays);
            employeeTotals[empId] = (totalPresent, totalAbsent);
        }

        var rowDtos = orderedRows.Select(r =>
        {
            EmployeeEntity? matched = r.MatchedEmployeeId.HasValue
                && ctx.ActiveCompanyEmployeesById.TryGetValue(r.MatchedEmployeeId.Value, out EmployeeEntity? emp)
                ? emp
                : null;
            bool conflictsWithProjected = matched is not null
                && r.AttendanceDate.HasValue
                && ctx.ExistingAttendance.TryGetValue((matched.EmployeeId, r.AttendanceDate.Value), out AttendanceEntity? ex)
                && ex.IsProjected;
            (decimal totalPresent, decimal totalAbsent) = matched is not null
                && employeeTotals.TryGetValue(matched.EmployeeId, out var totals)
                    ? totals
                    : (0m, 0m);

            return new StagedAttendanceRowDto(
                r.ImportId,
                r.RowNumber,
                r.SourceSheet,
                r.EmployeeCode,
                r.RawEmployeeName,
                r.MatchedEmployeeId,
                matched?.EmployeeCode,
                matched?.EmployeeName,
                r.AttendanceDate,
                r.AmIn,
                r.AmOut,
                r.PmIn,
                r.PmOut,
                r.OtIn,
                r.OtOut,
                r.Remarks,
                r.DaysWorked,
                r.OvertimeHours,
                r.UndertimeHours,
                r.Status,
                r.ErrorMessage,
                r.IsExcluded,
                r.ConflictResolution,
                conflictsWithProjected,
                r.LateMinutes,
                totalPresent,
                totalAbsent);
        }).ToList();

        int validCount = rowDtos.Count(r => !r.IsExcluded && r.Status == RowStatusValid);
        int errorCount = rowDtos.Count(r => !r.IsExcluded && r.Status == RowStatusError);
        int nameMatchCount = 0;
        int incompleteCount = rowDtos.Count(r => !r.IsExcluded && r.Status == RowStatusWarningIncomplete);
        int conflictCount = rowDtos.Count(r => !r.IsExcluded && r.Status == RowStatusWarningConflict);
        int unresolvedConflicts = rowDtos.Count(r =>
            !r.IsExcluded && r.Status == RowStatusWarningConflict && string.IsNullOrWhiteSpace(r.ConflictResolution));
        int excludedCount = rowDtos.Count(r => r.IsExcluded);
        int nonExcludedCount = rowDtos.Count - excludedCount;

        bool canCommit = file.Status == "DRAFT"
            && nonExcludedCount > 0
            && errorCount == 0
            && incompleteCount == 0
            && unresolvedConflicts == 0;

        List<StagedEmployeeOption> availableEmployees = ctx.ActiveCompanyEmployeesById.Values
            .OrderBy(e => e.EmployeeName, StringComparer.OrdinalIgnoreCase)
            .Select(e => new StagedEmployeeOption(e.EmployeeId, e.EmployeeCode, e.EmployeeName))
            .ToList();

        return new AttendanceDraftBatchDto(
            file.AttendanceFileId,
            file.CompanyId,
            file.PayrollPeriodId,
            period.Start,
            period.End,
            period.Label,
            file.FileName,
            file.Status,
            file.DuplicateOverride,
            file.OriginalSizeBytes,
            file.StoredSizeBytes,
            file.Compression,
            file.UploadedAt,
            file.ExtractedRowCount,
            validCount,
            errorCount,
            nameMatchCount,
            incompleteCount,
            conflictCount,
            unresolvedConflicts,
            excludedCount,
            canCommit,
            rowDtos,
            availableEmployees,
            DuplicateInfo: null,
            SkippedRowCount: file.SkippedRowCount);
    }

    private static async Task<ServiceResult<IReadOnlyList<string>>> CheckAndHandlePayrollLocksAsync(
        PayrollDbContext db,
        long companyId,
        IReadOnlyCollection<DateOnly> writtenDates,
        bool confirmReopenApproved,
        long actorId,
        DateTimeOffset now,
        string triggerReason,
        CancellationToken ct)
    {
        if (writtenDates.Count == 0)
        {
            return ServiceResult<IReadOnlyList<string>>.Ok([]);
        }

        List<PayrollEntity> lockedPayrolls = await db.Payrolls
            .Include(p => p.PayrollPeriod)
            .Where(p => p.CompanyId == companyId && PayrollPeriodStore.LockedStatuses.Contains(p.Status))
            .ToListAsync(ct);

        List<PayrollEntity> affected = lockedPayrolls
            .Where(p => writtenDates.Any(d => d >= p.PayrollPeriod.StartDate && d <= p.PayrollPeriod.EndDate))
            .ToList();

        if (affected.Count == 0)
        {
            return ServiceResult<IReadOnlyList<string>>.Ok([]);
        }

        PayrollEntity? distributed = affected.FirstOrDefault(p => p.Status == "DISTRIBUTED");
        if (distributed is not null)
        {
            var dp = new PayrollPeriod(
                distributed.PayrollPeriod.StartDate,
                distributed.PayrollPeriod.EndDate,
                distributed.PayrollPeriod.PayDate,
                distributed.PayrollPeriod.Cutoff);
            return ServiceResult<IReadOnlyList<string>>.Fail(
                ServiceErrorCode.DistributedCutoffLocked,
                $"Payroll for {dp.Label} is already DISTRIBUTED and locked. Record a Post-Distribution Adjustment instead.");
        }

        List<PayrollEntity> approved = affected.Where(p => p.Status == "APPROVED").ToList();
        if (approved.Count > 0 && !confirmReopenApproved)
        {
            string labels = string.Join(", ", approved.Select(p =>
                new PayrollPeriod(p.PayrollPeriod.StartDate, p.PayrollPeriod.EndDate, p.PayrollPeriod.PayDate, p.PayrollPeriod.Cutoff).Label));
            return ServiceResult<IReadOnlyList<string>>.Fail(
                ServiceErrorCode.ApprovedCutoffConfirmationRequired,
                $"Payroll for {labels} is already APPROVED. Confirm to reopen it to FOR_REVIEW and save this attendance change.");
        }

        var reopenedLabels = new List<string>(approved.Count);
        // The second cutoff goes first, because its tax may depend on the first.
        foreach (PayrollEntity payroll in approved.OrderByDescending(p => p.PayrollPeriod.StartDate))
        {
            if (await PayrollRunService.WhyNotReopenAsync(db, payroll, ct) is { } reason)
            {
                return ServiceResult<IReadOnlyList<string>>.Fail(ServiceErrorCode.Conflict, reason);
            }

            var p = new PayrollPeriod(
                payroll.PayrollPeriod.StartDate,
                payroll.PayrollPeriod.EndDate,
                payroll.PayrollPeriod.PayDate,
                payroll.PayrollPeriod.Cutoff);
            reopenedLabels.Add(p.Label);

            await PayrollRunService.ReopenApprovedPayrollInTransactionAsync(
                db,
                payroll,
                actorId,
                companyId,
                AuditModuleAttendance,
                "REOPEN_APPROVED_BY_ATTENDANCE",
                new { period = p.Label, period_start = p.Start, reason = triggerReason },
                now,
                ct);
        }

        return ServiceResult<IReadOnlyList<string>>.Ok(reopenedLabels);
    }

    private sealed record AdjustmentCalculation(
        PayrollEntity Payroll,
        PayrollDetailEntity OriginDetail,
        EmployeeEntity Employee,
        AttendanceEntity? SourceAttendance,
        decimal DailyRate,
        int ScheduledMinutes,
        decimal OriginalDaysWorked,
        decimal OriginalOvertimeHours,
        decimal OriginalUndertimeHours,
        int OriginalLateMinutes,
        int OriginalNightMinutes,
        decimal PayDelta);

    private static async Task<ServiceResult<AdjustmentCalculation>> EvaluateAdjustmentDeltaAsync(
        PayrollDbContext db,
        long companyId,
        CreatePostDistributionAdjustmentRequest request,
        CancellationToken ct)
    {
        PayrollEntity? payroll = await db.Payrolls
            .Include(p => p.PayrollPeriod)
            .FirstOrDefaultAsync(p => p.CompanyId == companyId && p.PayrollPeriod.StartDate == request.SourcePeriodStart, ct);

        if (payroll is null || payroll.Status != "DISTRIBUTED")
        {
            return ServiceResult<AdjustmentCalculation>.Fail(
                ServiceErrorCode.ValidationError,
                "Post-distribution adjustments can only be created for a DISTRIBUTED payroll cutoff.");
        }

        if (request.AttendanceDate < payroll.PayrollPeriod.StartDate || request.AttendanceDate > payroll.PayrollPeriod.EndDate)
        {
            return ServiceResult<AdjustmentCalculation>.Fail(
                ServiceErrorCode.ValidationError,
                $"Attendance date {request.AttendanceDate:yyyy-MM-dd} is outside distributed cutoff {payroll.PayrollPeriod.StartDate:yyyy-MM-dd} to {payroll.PayrollPeriod.EndDate:yyyy-MM-dd}.");
        }

        PayrollDetailEntity? originDetail = await db.PayrollDetails
            .Include(d => d.Employee).ThenInclude(e => e.Salary)
            .FirstOrDefaultAsync(d => d.PayrollId == payroll.PayrollId && d.EmployeeId == request.EmployeeId, ct);

        if (originDetail is null)
        {
            return ServiceResult<AdjustmentCalculation>.Fail(
                ServiceErrorCode.ValidationError,
                "The selected employee does not have a payroll detail in this distributed cutoff.");
        }

        AttendanceEntity? sourceAttendance = await db.AttendanceRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.CompanyId == companyId
                && a.EmployeeId == request.EmployeeId
                && a.AttendanceDate == request.AttendanceDate, ct);

        CompanyShifts shifts = await CompanyShifts.LoadAsync(db, companyId, ct);
        SettingHistory history = await SettingHistory.LoadAsync(db, companyId, ct);
        SettingsSnapshot settings = history.At(request.AttendanceDate);

        decimal dailyRate = originDetail.DailyRate ?? originDetail.Employee.Salary?.BasicSalary ?? 0m;
        if (dailyRate <= 0m)
        {
            return ServiceResult<AdjustmentCalculation>.Fail(
                ServiceErrorCode.ValidationError,
                "Employee daily rate could not be determined for this distributed payroll.");
        }

        int scheduledMinutes = sourceAttendance?.ScheduledMinutes
            ?? (shifts.ForOrNull(originDetail.Employee.ShiftId) is { } sh ? ShiftTimes.Of(sh).WorkingMinutes : 480);

        decimal origDays = sourceAttendance?.DaysWorked ?? 0m;
        decimal origOt = sourceAttendance?.OvertimeHours ?? 0m;
        decimal origUt = sourceAttendance?.UndertimeHours ?? 0m;
        int origLate = sourceAttendance?.LateMinutes ?? 0;
        int origNight = sourceAttendance?.NightMinutes ?? 0;

        decimal origPay = ComputeSingleDayPay(origDays, origOt, origUt, origLate, origNight, dailyRate, scheduledMinutes, settings);
        decimal corrPay = ComputeSingleDayPay(
            request.CorrectedDaysWorked,
            request.CorrectedOvertimeHours,
            request.CorrectedUndertimeHours,
            request.CorrectedLateMinutes,
            request.CorrectedNightMinutes,
            dailyRate,
            scheduledMinutes,
            settings);

        decimal delta = Math.Round(corrPay - origPay, 2, MidpointRounding.AwayFromZero);

        return ServiceResult<AdjustmentCalculation>.Ok(new AdjustmentCalculation(
            payroll,
            originDetail,
            originDetail.Employee,
            sourceAttendance,
            dailyRate,
            scheduledMinutes,
            origDays,
            origOt,
            origUt,
            origLate,
            origNight,
            delta));
    }

    internal static decimal ComputeSingleDayPay(
        decimal daysWorked,
        decimal overtimeHours,
        decimal undertimeHours,
        int lateMinutes,
        int nightMinutes,
        decimal dailyRate,
        int scheduledMinutes,
        SettingsSnapshot settings)
    {
        decimal hourlyRate = dailyRate / (scheduledMinutes / 60m);
        decimal grace = settings[PayrollSettingCatalog.GracePeriodMinutes];
        decimal otMin = settings[PayrollSettingCatalog.OvertimeMinimumMinutes];
        decimal otMult = settings[PayrollSettingCatalog.OvertimeMultiplier];
        decimal nightRate = settings[PayrollSettingCatalog.NightDifferentialRate];
        decimal lateMult = settings[PayrollSettingCatalog.LateMultiplier];
        decimal utMult = settings[PayrollSettingCatalog.UndertimeMultiplier];

        decimal effectiveLateMin = lateMinutes > grace ? lateMinutes : 0m;
        decimal effectiveOtHrs = (overtimeHours * 60m) >= otMin ? overtimeHours : 0m;

        return (daysWorked * dailyRate)
            + (effectiveOtHrs * hourlyRate * otMult)
            + ((nightMinutes / 60m) * hourlyRate * nightRate)
            - ((effectiveLateMin / 60m) * hourlyRate * lateMult)
            - (undertimeHours * hourlyRate * utMult);
    }

    private static AttendanceRecord MapAttendanceRecord(AttendanceEntity a)
    {
        string uiStatus = a.AttendanceStatus switch
        {
            "ABSENT" => "Absent",
            "HALF_DAY" => "Half Day",
            "OVERTIME_ONLY" => "Overtime Only",
            "UNCONFIRMED" => "Unconfirmed",
            _ => a.LateMinutes > 0 ? "Late" : "Early"
        };

        string source = a.IsProjected
            ? "Projected"
            : (a.AttendanceFileId.HasValue || a.ImportId.HasValue ? "Excel / CSV Import" : "Manual");

        return new AttendanceRecord(
            EmployeeId: a.Employee.EmployeeCode,
            Initials: EmployeeDirectoryService.ComputeInitials(a.Employee.EmployeeName),
            EmployeeName: a.Employee.EmployeeName,
            Role: "Staff",
            Company: a.Company?.CompanyName ?? string.Empty,
            Date: a.AttendanceDate.ToDateTime(TimeOnly.MinValue),
            AmIn: a.AmIn?.ToTimeSpan(),
            AmOut: a.AmOut?.ToTimeSpan(),
            PmIn: a.PmIn?.ToTimeSpan(),
            PmOut: a.PmOut?.ToTimeSpan(),
            OvertimeMinutes: (int)Math.Round(a.OvertimeHours * 60m),
            LateMinutes: a.LateMinutes,
            WorkedHours: Math.Round((double)(a.DaysWorked * a.ScheduledMinutes / 60m + a.OvertimeHours), 2),
            Location: a.Remarks ?? (a.IsProjected ? "Projected Attendance" : "Imported Attendance"),
            Status: uiStatus,
            Source: source,
            UndertimeMinutes: (int)Math.Round(a.UndertimeHours * 60m),
            Remarks: a.Remarks ?? string.Empty,
            DaysWorked: a.DaysWorked,
            NightMinutes: a.NightMinutes,
            ScheduledMinutes: a.ScheduledMinutes,
            OtIn: a.OtIn?.ToTimeSpan(),
            OtOut: a.OtOut?.ToTimeSpan(),
            IsProjected: a.IsProjected,
            IsVirtualUnconfirmed: false,
            ReconciledFromProjected: a.ReconciledFromProjected,
            AttendanceId: a.AttendanceId,
            DbEmployeeId: a.EmployeeId);
    }

    private static (DateOnly Start, DateOnly End)? LockedRange(List<(DateOnly Start, DateOnly End)> locked, DateOnly date) =>
        locked.Where(l => l.Start <= date && l.End >= date).Select(l => ((DateOnly, DateOnly)?)l).FirstOrDefault();

    private static string LockedMessage((DateOnly Start, DateOnly End) range) =>
        string.Create(CultureInfo.InvariantCulture, $"Payroll for {range.Start:MMM d} – {range.End:MMM d, yyyy} is already approved. Reopen it to change attendance.");

    private static string Describe(AttendanceEntity a) => JsonSerializer.Serialize(new
    {
        date = a.AttendanceDate,
        status = a.AttendanceStatus,
        is_projected = a.IsProjected,
        reconciled_from_projected = a.ReconciledFromProjected,
        am_in = a.AmIn,
        am_out = a.AmOut,
        pm_in = a.PmIn,
        pm_out = a.PmOut,
        ot_in = a.OtIn,
        ot_out = a.OtOut,
        days_worked = a.DaysWorked,
        late_minutes = a.LateMinutes,
        undertime_hours = a.UndertimeHours,
        overtime_hours = a.OvertimeHours,
        night_minutes = a.NightMinutes,
        scheduled_minutes = a.ScheduledMinutes,
        remarks = a.Remarks
    });

    private static string NormalizeAttendanceStatus(string? rawStatus, decimal daysWorked)
    {
        string upper = (rawStatus ?? string.Empty).Trim().ToUpperInvariant();
        if (upper is "PRESENT" or "ABSENT" or "HALF_DAY" or "OVERTIME_ONLY" or "UNCONFIRMED")
        {
            return upper;
        }

        if (daysWorked <= 0m) return "ABSENT";
        if (daysWorked < 1m) return "HALF_DAY";
        return "PRESENT";
    }

    private static string? Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen];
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
