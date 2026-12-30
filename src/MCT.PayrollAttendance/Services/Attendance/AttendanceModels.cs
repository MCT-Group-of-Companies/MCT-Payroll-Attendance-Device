using MCT.PayrollAttendance.Models;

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
    string? Remarks,
    TimeOnly? OtIn = null,
    TimeOnly? OtOut = null,
    bool ConfirmReopenApproved = false);

public sealed record AdjustAttendanceResult(
    AttendanceRecord Record,
    IReadOnlyList<string> ReopenedPeriods);

public sealed record DuplicateFileInfo(
    long ExistingAttendanceFileId,
    string FileName,
    string Status,
    DateTimeOffset UploadedAt);

public sealed record StagedEmployeeOption(
    long EmployeeId,
    string EmployeeCode,
    string EmployeeName);

public sealed record StagedAttendanceRowDto(
    long ImportId,
    int RowNumber,
    string? SourceSheet,
    string? EmployeeCode,
    string? RawEmployeeName,
    long? MatchedEmployeeId,
    string? MatchedEmployeeCode,
    string? MatchedEmployeeName,
    DateOnly? AttendanceDate,
    TimeOnly? AmIn,
    TimeOnly? AmOut,
    TimeOnly? PmIn,
    TimeOnly? PmOut,
    TimeOnly? OtIn,
    TimeOnly? OtOut,
    string? Remarks,
    decimal? DaysWorked,
    decimal? OvertimeHours,
    decimal? UndertimeHours,
    string Status,
    string? ErrorMessage,
    bool IsExcluded,
    string? ConflictResolution,
    bool ConflictsWithProjected,
    int? LateMinutes = null,
    decimal TotalPresent = 0m,
    decimal TotalAbsent = 0m);

public sealed record AttendanceDraftBatchDto(
    long AttendanceFileId,
    long CompanyId,
    long PayrollPeriodId,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    string PeriodLabel,
    string FileName,
    string Status,
    bool DuplicateOverride,
    long OriginalSizeBytes,
    long StoredSizeBytes,
    string Compression,
    DateTimeOffset UploadedAt,
    int ExtractedRowCount,
    int ValidCount,
    int ErrorCount,
    int WarningNameMatchCount,
    int WarningIncompleteCount,
    int WarningConflictCount,
    int UnresolvedConflictCount,
    int ExcludedCount,
    bool CanCommit,
    IReadOnlyList<StagedAttendanceRowDto> Rows,
    IReadOnlyList<StagedEmployeeOption> AvailableEmployees,
    DuplicateFileInfo? DuplicateInfo = null,
    int SkippedRowCount = 0);

public sealed record UpdateStagedRowRequest(
    long ImportId,
    long? MatchedEmployeeId,
    string? EmployeeCode,
    DateOnly? AttendanceDate,
    TimeOnly? AmIn,
    TimeOnly? AmOut,
    TimeOnly? PmIn,
    TimeOnly? PmOut,
    TimeOnly? OtIn,
    TimeOnly? OtOut,
    string? Remarks,
    bool IsExcluded,
    string? ConflictResolution,
    bool ConfirmNameMatch = false);

public sealed record CommitBatchSummary(
    long AttendanceFileId,
    int CommittedCount,
    int KeptCount,
    int ReconciledCount,
    IReadOnlyList<string> ReopenedPeriods);

public sealed record SetProjectedAttendanceRequest(
    DateOnly PeriodStart,
    IReadOnlyList<long> EmployeeIds,
    IReadOnlyList<DateOnly> Dates,
    string ProjectedStatus,
    string? Remarks,
    bool ConfirmReopenApproved = false);

public sealed record RemoveProjectedAttendanceRequest(
    DateOnly PeriodStart,
    IReadOnlyList<long> EmployeeIds,
    IReadOnlyList<DateOnly> Dates,
    bool ConfirmReopenApproved = false);

public sealed record ProjectedUpdateSummary(
    int UpdatedCount,
    int SkippedNonWorkingCount,
    int SkippedActualCount,
    IReadOnlyList<string> ReopenedPeriods);

public sealed record AttendanceEmployeeSummaryRow(
    long EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    int ScheduledWorkingDays,
    decimal ActualDaysWorked,
    decimal ProjectedDaysWorked,
    int AbsentDays,
    int LateMinutes,
    decimal UndertimeHours,
    decimal OvertimeHours,
    int UnconfirmedDays);

public sealed record AttendancePeriodSummaryDto(
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    string PeriodLabel,
    int TotalUnconfirmedDays,
    IReadOnlyList<AttendanceEmployeeSummaryRow> Employees,
    IReadOnlyList<StagedEmployeeOption>? ActiveEmployeesWithoutAttendance = null)
{
    public IReadOnlyList<StagedEmployeeOption> ActiveEmployeesWithoutAttendance { get; init; } =
        ActiveEmployeesWithoutAttendance ?? [];
}

public sealed record UploadedAttendanceFileDto(
    long AttendanceFileId,
    string FileName,
    string PeriodLabel,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    DateTimeOffset UploadedAt,
    string? UploadedByName,
    long OriginalSizeBytes,
    long StoredSizeBytes,
    string Compression,
    string Status,
    bool DuplicateOverride,
    int ExtractedRowCount,
    int CommittedRowCount,
    bool HasRetainedFile,
    int SkippedRowCount = 0);

public sealed record CreatePostDistributionAdjustmentRequest(
    DateOnly SourcePeriodStart,
    long EmployeeId,
    DateOnly AttendanceDate,
    decimal CorrectedDaysWorked,
    decimal CorrectedOvertimeHours,
    decimal CorrectedUndertimeHours,
    int CorrectedLateMinutes,
    int CorrectedNightMinutes,
    string Reason);

public sealed record AttendanceAdjustmentPreviewDto(
    long? SourceAttendanceId,
    decimal OriginalDaysWorked,
    decimal OriginalOvertimeHours,
    decimal OriginalUndertimeHours,
    int OriginalLateMinutes,
    int OriginalNightMinutes,
    decimal DailyRateUsed,
    int ScheduledMinutesUsed,
    decimal ComputedPayDelta);

public sealed record AttendanceAdjustmentDto(
    long AdjustmentId,
    long EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    long OriginPayrollDetailId,
    DateOnly SourcePeriodStart,
    DateOnly SourcePeriodEnd,
    string SourcePeriodLabel,
    DateOnly AttendanceDate,
    long? SourceAttendanceId,
    decimal OriginalDaysWorked,
    decimal CorrectedDaysWorked,
    decimal OriginalOvertimeHours,
    decimal CorrectedOvertimeHours,
    decimal OriginalUndertimeHours,
    decimal CorrectedUndertimeHours,
    int OriginalLateMinutes,
    int CorrectedLateMinutes,
    int OriginalNightMinutes,
    int CorrectedNightMinutes,
    decimal DailyRateUsed,
    int ScheduledMinutesUsed,
    decimal Amount,
    string Status,
    string Reason,
    long? AppliedPayrollId,
    string? CreatedByName,
    DateTimeOffset CreatedAt,
    string? VoidedByName,
    DateTimeOffset? VoidedAt,
    string? VoidReason);
