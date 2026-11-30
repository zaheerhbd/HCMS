namespace HCM.Application.Users.DTOs;

public class UserDto
{
    public Guid Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public bool IsActive { get; set; }

    // True while a lockout from failed sign-in attempts is in force
    public bool IsLockedOut { get; set; }
    public bool IsLockedByAdmin { get; set; }   // true = locked by hand, no expiry; false = timed lockout after failed sign-ins
    public DateTime? LockoutEnd { get; set; }

    // Time of the most recent successful sign-in (null if the user has never signed in)
    public DateTime? LastLoginAt { get; set; }

    public List<string> Roles { get; set; } = new();
    public DateTime CreatedAt { get; set; }
}

public class UserListDto
{
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public List<UserDto> Items { get; set; } = new();
}

// Query options for the admin user list
public class UserListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? Search { get; set; }

    // Role name to filter by (e.g. "Clinician"); null for all roles
    public string? Role { get; set; }

    // "active", "locked" or "inactive"; null for all
    public string? Status { get; set; }
}
