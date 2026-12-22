using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

[Table("audit_logs")]
public class AuditLogEntity
{
    [Key]
    [Column("audit_id")]
    public long AuditId { get; set; }

    [Column("employee_id")]
    public long? EmployeeId { get; set; }

    [Column("company_id")]
    public long? CompanyId { get; set; }

    [Required, MaxLength(50)]
    [Column("module")]
    public string Module { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    [Column("action")]
    public string Action { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    [Column("table_name")]
    public string TableName { get; set; } = string.Empty;

    [Column("record_id")]
    public long? RecordId { get; set; }

    [Column("old_values", TypeName = "jsonb")]
    public string? OldValues { get; set; }

    [Column("new_values", TypeName = "jsonb")]
    public string? NewValues { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    public EmployeeEntity? Employee { get; set; }
    public CompanyEntity? Company { get; set; }
}
