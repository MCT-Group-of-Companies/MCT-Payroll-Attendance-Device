using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

/// <summary>A working schedule of one company. Times are minutes after midnight; an end not later than the start is the next morning.</summary>
[Table("shifts")]
public class ShiftEntity
{
    [Key]
    [Column("shift_id")]
    public long ShiftId { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }

    [Required, MaxLength(50)]
    [Column("shift_name")]
    public string ShiftName { get; set; } = string.Empty;

    [Column("start_minute")]
    public int StartMinute { get; set; }

    [Column("end_minute")]
    public int EndMinute { get; set; }

    [Column("break_start_minute")]
    public int BreakStartMinute { get; set; }

    [Column("break_minutes")]
    public int BreakMinutes { get; set; }

    [Column("is_default")]
    public bool IsDefault { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The shift every new company starts with: 8:00 AM to 5:00 PM, with an unpaid break from noon to 1:00 PM.</summary>
    public static ShiftEntity First(DateTimeOffset now) => new()
    {
        ShiftName = "Shift 1",
        StartMinute = 8 * 60,
        EndMinute = 17 * 60,
        BreakStartMinute = 12 * 60,
        BreakMinutes = 60,
        IsDefault = true,
        CreatedAt = now,
        UpdatedAt = now
    };

    public CompanyEntity Company { get; set; } = null!;
    public ICollection<EmployeeEntity> Employees { get; set; } = new List<EmployeeEntity>();
}
