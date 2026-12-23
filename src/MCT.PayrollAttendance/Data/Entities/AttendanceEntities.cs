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

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "UPLOADED";

    [Column("uploaded_by")]
    public long? UploadedBy { get; set; }

    [Column("uploaded_at")]
    public DateTimeOffset UploadedAt { get; set; }

    public CompanyEntity Company { get; set; } = null!;
    public PayrollPeriodEntity PayrollPeriod { get; set; } = null!;
    public EmployeeEntity? UploadedByEmployee { get; set; }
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

    [MaxLength(50)]
    [Column("employee_code")]
    public string? EmployeeCode { get; set; }

    [Column("attendance_date")]
    public DateOnly? AttendanceDate { get; set; }

    [Column("days_worked", TypeName = "numeric(3,2)")]
    public decimal? DaysWorked { get; set; }

    [Column("overtime_hours", TypeName = "numeric(7,2)")]
    public decimal? OvertimeHours { get; set; }

    [Column("undertime_hours", TypeName = "numeric(7,2)")]
    public decimal? UndertimeHours { get; set; }

    [Column("matched_employee_id")]
    public long? MatchedEmployeeId { get; set; }

    [Required, MaxLength(50)]
    [Column("status")]
    public string Status { get; set; } = "PENDING";

    [MaxLength(250)]
    [Column("error_message")]
    public string? ErrorMessage { get; set; }

    public AttendanceFileEntity AttendanceFile { get; set; } = null!;
    public EmployeeEntity? MatchedEmployee { get; set; }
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
    public AttendanceImportEntity? Import { get; set; }
    public EmployeeEntity? RecordedByEmployee { get; set; }
}
