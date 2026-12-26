using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

[Table("attendance_files")]
public class AttendanceFileEntity
{
    [Key]
    [Column("attendance_file_id")]
    public long AttendanceFileId { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }

    [Column("payroll_period_id")]
    public long PayrollPeriodId { get; set; }

    [Required, MaxLength(250)]
    [Column("file_name")]
    public string FileName { get; set; } = string.Empty;

    [MaxLength(64)]
    [Column("file_hash", TypeName = "char(64)")]
    public string? FileHash { get; set; }

    [Column("original_size_bytes")]
    public long OriginalSizeBytes { get; set; }

    [Column("stored_size_bytes")]
    public long StoredSizeBytes { get; set; }

    [Required, MaxLength(120)]
    [Column("content_type")]
    public string ContentType { get; set; } = "application/octet-stream";

    [Required, MaxLength(20)]
    [Column("compression")]
    public string Compression { get; set; } = "GZIP";

    [MaxLength(100)]
    [Column("storage_bucket")]
    public string? StorageBucket { get; set; }

    [MaxLength(500)]
    [Column("storage_path")]
    public string? StoragePath { get; set; }

    [Column("duplicate_override")]
    public bool DuplicateOverride { get; set; }

    [Column("extracted_row_count")]
    public int ExtractedRowCount { get; set; }

    [Column("skipped_row_count")]
    public int SkippedRowCount { get; set; }

    [Column("committed_row_count")]
    public int CommittedRowCount { get; set; }

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "DRAFT";

    [Column("uploaded_by")]
    public long? UploadedBy { get; set; }

    [Column("uploaded_at")]
    public DateTimeOffset UploadedAt { get; set; }

    [Column("committed_by")]
    public long? CommittedBy { get; set; }

    [Column("committed_at")]
    public DateTimeOffset? CommittedAt { get; set; }

    public CompanyEntity Company { get; set; } = null!;
    public PayrollPeriodEntity PayrollPeriod { get; set; } = null!;
    public EmployeeEntity? UploadedByEmployee { get; set; }
    public EmployeeEntity? CommittedByEmployee { get; set; }
    public ICollection<AttendanceImportEntity> Imports { get; set; } = new List<AttendanceImportEntity>();
}

[Table("attendance_imports")]
public class AttendanceImportEntity
{
    [Key]
    [Column("import_id")]
    public long ImportId { get; set; }

    [Column("attendance_file_id")]
    public long AttendanceFileId { get; set; }

    [Column("row_number")]
    public int RowNumber { get; set; }

    [MaxLength(40)]
    [Column("source_sheet")]
    public string? SourceSheet { get; set; }

    [MaxLength(50)]
    [Column("employee_code")]
    public string? EmployeeCode { get; set; }

    [MaxLength(150)]
    [Column("raw_employee_name")]
    public string? RawEmployeeName { get; set; }

    [Column("attendance_date")]
    public DateOnly? AttendanceDate { get; set; }

    [Column("am_in")]
    public TimeOnly? AmIn { get; set; }

    [Column("am_out")]
    public TimeOnly? AmOut { get; set; }

    [Column("pm_in")]
    public TimeOnly? PmIn { get; set; }

    [Column("pm_out")]
    public TimeOnly? PmOut { get; set; }

    [Column("ot_in")]
    public TimeOnly? OtIn { get; set; }

    [Column("ot_out")]
    public TimeOnly? OtOut { get; set; }

    [MaxLength(250)]
    [Column("remarks")]
    public string? Remarks { get; set; }

    [Column("days_worked", TypeName = "numeric(3,2)")]
    public decimal? DaysWorked { get; set; }

    [Column("late_minutes")]
    public int? LateMinutes { get; set; }

    [Column("overtime_hours", TypeName = "numeric(7,2)")]
    public decimal? OvertimeHours { get; set; }

    [Column("undertime_hours", TypeName = "numeric(7,2)")]
    public decimal? UndertimeHours { get; set; }

    [Column("matched_employee_id")]
    public long? MatchedEmployeeId { get; set; }

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "VALID";

    [MaxLength(250)]
    [Column("error_message")]
    public string? ErrorMessage { get; set; }

    [Column("is_excluded")]
    public bool IsExcluded { get; set; }

    [MaxLength(25)]
    [Column("conflict_resolution")]
    public string? ConflictResolution { get; set; }

    [Column("updated_by")]
    public long? UpdatedBy { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public AttendanceFileEntity AttendanceFile { get; set; } = null!;
    public EmployeeEntity? MatchedEmployee { get; set; }
    public EmployeeEntity? UpdatedByEmployee { get; set; }
}

[Table("attendance")]
public class AttendanceEntity
{
    [Key]
    [Column("attendance_id")]
    public long AttendanceId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }

    [Column("attendance_date")]
    public DateOnly AttendanceDate { get; set; }

    [Required, MaxLength(50)]
    [Column("attendance_status")]
    public string AttendanceStatus { get; set; } = string.Empty;

    [Column("is_projected")]
    public bool IsProjected { get; set; }

    [Column("reconciled_from_projected")]
    public bool ReconciledFromProjected { get; set; }

    [Column("days_worked", TypeName = "numeric(3,2)")]
    public decimal DaysWorked { get; set; }

    [Column("overtime_hours", TypeName = "numeric(7,2)")]
    public decimal OvertimeHours { get; set; }

    [Column("undertime_hours", TypeName = "numeric(7,2)")]
    public decimal UndertimeHours { get; set; }

    [Column("late_minutes")]
    public int LateMinutes { get; set; }

    [Column("night_minutes")]
    public int NightMinutes { get; set; }

    /// <summary>Working minutes of the shift used for this day. The day's hourly rate comes from it.</summary>
    [Column("scheduled_minutes")]
    public int ScheduledMinutes { get; set; } = 480;

    [Column("am_in")]
    public TimeOnly? AmIn { get; set; }

    [Column("am_out")]
    public TimeOnly? AmOut { get; set; }

    [Column("pm_in")]
    public TimeOnly? PmIn { get; set; }

    [Column("pm_out")]
    public TimeOnly? PmOut { get; set; }

    [Column("ot_in")]
    public TimeOnly? OtIn { get; set; }

    [Column("ot_out")]
    public TimeOnly? OtOut { get; set; }

    [Column("attendance_file_id")]
    public long? AttendanceFileId { get; set; }

    [Column("import_id")]
    public long? ImportId { get; set; }

    [MaxLength(250)]
    [Column("remarks")]
    public string? Remarks { get; set; }

    [Column("recorded_by")]
    public long? RecordedBy { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
    public CompanyEntity Company { get; set; } = null!;
    public AttendanceFileEntity? AttendanceFile { get; set; }
    public AttendanceImportEntity? Import { get; set; }
    public EmployeeEntity? RecordedByEmployee { get; set; }
}

[Table("attendance_adjustment_details")]
public class AttendanceAdjustmentDetailEntity
{
    [Key]
    [Column("adjustment_id")]
    public long AdjustmentId { get; set; }

    [Column("source_attendance_id")]
    public long? SourceAttendanceId { get; set; }

    [Column("attendance_date")]
    public DateOnly AttendanceDate { get; set; }

    [Column("original_days_worked", TypeName = "numeric(3,2)")]
    public decimal OriginalDaysWorked { get; set; }

    [Column("corrected_days_worked", TypeName = "numeric(3,2)")]
    public decimal CorrectedDaysWorked { get; set; }

    [Column("original_overtime_hours", TypeName = "numeric(7,2)")]
    public decimal OriginalOvertimeHours { get; set; }

    [Column("corrected_overtime_hours", TypeName = "numeric(7,2)")]
    public decimal CorrectedOvertimeHours { get; set; }

    [Column("original_undertime_hours", TypeName = "numeric(7,2)")]
    public decimal OriginalUndertimeHours { get; set; }

    [Column("corrected_undertime_hours", TypeName = "numeric(7,2)")]
    public decimal CorrectedUndertimeHours { get; set; }

    [Column("original_late_minutes")]
    public int OriginalLateMinutes { get; set; }

    [Column("corrected_late_minutes")]
    public int CorrectedLateMinutes { get; set; }

    [Column("original_night_minutes")]
    public int OriginalNightMinutes { get; set; }

    [Column("corrected_night_minutes")]
    public int CorrectedNightMinutes { get; set; }

    [Column("voided_by")]
    public long? VoidedBy { get; set; }

    [Column("voided_at")]
    public DateTimeOffset? VoidedAt { get; set; }

    [MaxLength(250)]
    [Column("void_reason")]
    public string? VoidReason { get; set; }

    public PayrollAdjustmentEntity Adjustment { get; set; } = null!;
    public AttendanceEntity? SourceAttendance { get; set; }
    public EmployeeEntity? VoidedByEmployee { get; set; }
}
