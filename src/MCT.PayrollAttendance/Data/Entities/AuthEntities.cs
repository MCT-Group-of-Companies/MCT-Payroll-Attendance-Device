using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

[Table("auth_sessions")]
public class AuthSessionEntity
{
    [Key]
    [Column("session_id")]
    public long SessionId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Required, MaxLength(64)]
    [Column("token_hash")]
    public string TokenHash { get; set; } = string.Empty;

    [MaxLength(100)]
    [Column("machine_name")]
    public string? MachineName { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("last_activity_at")]
    public DateTimeOffset LastActivityAt { get; set; }

    [Column("expires_at")]
    public DateTimeOffset ExpiresAt { get; set; }

    [Column("revoked_at")]
    public DateTimeOffset? RevokedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
}

[Table("password_reset_tokens")]
public class PasswordResetTokenEntity
{
    [Key]
    [Column("token_id")]
    public long TokenId { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }

    [Required, MaxLength(64)]
    [Column("token_hash")]
    public string TokenHash { get; set; } = string.Empty;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("expires_at")]
    public DateTimeOffset ExpiresAt { get; set; }

    [Column("used_at")]
    public DateTimeOffset? UsedAt { get; set; }

    [Column("revoked_at")]
    public DateTimeOffset? RevokedAt { get; set; }

    public EmployeeEntity Employee { get; set; } = null!;
}
