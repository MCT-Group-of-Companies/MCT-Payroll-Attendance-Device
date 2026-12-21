using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MCT.PayrollAttendance.Data.Entities;

[Table("roles")]
public class RoleEntity
{
    [Key]
    [Column("role_id")]
    public long RoleId { get; set; }

    [Required, MaxLength(50)]
    [Column("role_name")]
    public string RoleName { get; set; } = string.Empty;

    [MaxLength(250)]
    [Column("description")]
    public string? Description { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<RolePermissionEntity> RolePermissions { get; set; } = new List<RolePermissionEntity>();
    public ICollection<UserEntity> Users { get; set; } = new List<UserEntity>();
}

[Table("permissions")]
public class PermissionEntity
{
    [Key]
    [Column("permission_id")]
    public long PermissionId { get; set; }

    [Required, MaxLength(100)]
    [Column("permission_code")]
    public string PermissionCode { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    [Column("permission_name")]
    public string PermissionName { get; set; } = string.Empty;

    [MaxLength(250)]
    [Column("description")]
    public string? Description { get; set; }

    public ICollection<RolePermissionEntity> RolePermissions { get; set; } = new List<RolePermissionEntity>();
}

[Table("role_permissions")]
public class RolePermissionEntity
{
    [Column("role_id")]
    public long RoleId { get; set; }

    [Column("permission_id")]
    public long PermissionId { get; set; }

    public RoleEntity Role { get; set; } = null!;
    public PermissionEntity Permission { get; set; } = null!;
}

[Table("users")]
public class UserEntity
{
    [Key]
    [Column("user_id")]
    public long UserId { get; set; }

    [Required, MaxLength(50)]
    [Column("username")]
    public string Username { get; set; } = string.Empty;

    [Required, MaxLength(255)]
    [Column("password_hash")]
    public string PasswordHash { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    [Column("full_name")]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(100)]
    [Column("email")]
    public string? Email { get; set; }

    [Column("role_id")]
    public long RoleId { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("last_login_at")]
    public DateTimeOffset? LastLoginAt { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    public RoleEntity Role { get; set; } = null!;
    public ICollection<UserCompanyEntity> UserCompanies { get; set; } = new List<UserCompanyEntity>();
}
