namespace HCM.Domain.Entities;

public class User
{
    public Guid Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int FailedLoginAttempts { get; set; }
    public DateTime? LockoutEnd { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();

    // LockoutEnd value used when an administrator locks an account by hand.
    // It never expires on its own; only an administrator can unlock it.
    public static readonly DateTime AdminLockoutEnd = new(9999, 12, 31, 0, 0, 0, DateTimeKind.Utc);

    public bool IsLockedOut => LockoutEnd.HasValue && LockoutEnd > DateTime.UtcNow;
    public bool IsLockedByAdmin => LockoutEnd.HasValue && LockoutEnd >= AdminLockoutEnd;
    public string FullName => $"{FirstName} {LastName}".Trim();
}
