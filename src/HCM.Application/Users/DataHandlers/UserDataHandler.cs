using FluentValidation;
using HCM.Application.Interfaces;
using HCM.Application.Users.DTOs;
using HCM.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Users.DataHandlers;

public class UserDataHandler : IUserDataHandler
{
    // ===== Constants =====
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 200;
    private const int MinPasswordLength = 8;
    private const int MaxNameLength = 100;

    public const string StatusActive = "active";
    public const string StatusLocked = "locked";
    public const string StatusInactive = "inactive";

    private readonly IApplicationDbContext _db;

    public UserDataHandler(IApplicationDbContext db)
    {
        _db = db;
    }

    // ===== Queries =====

    // Returns one page of users, filtered by search text, role and status.
    // Input: paging and filter options. Returns: the page plus the total match count.
    public async Task<UserListDto> GetUsersAsync(UserListQuery query, CancellationToken ct = default)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize < 1 || query.PageSize > MaxPageSize ? DefaultPageSize : query.PageSize;
        var now = DateTime.UtcNow;

        var users = _db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            users = users.Where(u =>
                u.Username.ToLower().Contains(term) ||
                u.Email.ToLower().Contains(term) ||
                u.FirstName.ToLower().Contains(term) ||
                u.LastName.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(query.Role))
            users = users.Where(u => u.UserRoles.Any(ur => ur.Role.Name == query.Role));

        users = query.Status?.Trim().ToLowerInvariant() switch
        {
            StatusActive => users.Where(u => u.IsActive && (u.LockoutEnd == null || u.LockoutEnd <= now)),
            StatusLocked => users.Where(u => u.IsActive && u.LockoutEnd > now),
            StatusInactive => users.Where(u => !u.IsActive),
            null or "" => users,
            _ => throw new ValidationException("Status must be active, locked or inactive.")
        };

        var total = await users.CountAsync(ct);
        var items = await users
            .OrderBy(u => u.LastName).ThenBy(u => u.FirstName)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var lastLogins = await GetLastLoginTimesAsync(items.Select(u => u.Id).ToList(), ct);

        return new UserListDto
        {
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
            Items = items.Select(u => MapToDto(u, LastLoginOrNull(lastLogins, u.Id))).ToList()
        };
    }

    // Returns a single user by ID; throws KeyNotFoundException if not found
    public async Task<UserDto> GetUserByIdAsync(Guid id, CancellationToken ct = default)
    {
        var user = await LoadUserAsync(id, ct);
        var lastLogins = await GetLastLoginTimesAsync([id], ct);
        return MapToDto(user, LastLoginOrNull(lastLogins, id));
    }

    // ===== Commands =====

    // Creates a new user with a hashed password and at least one role.
    // Throws ValidationException on bad input or a duplicate username/email.
    public async Task<UserDto> CreateUserAsync(CreateUserDto dto, CancellationToken ct = default)
    {
        ValidateCreateInput(dto);

        var username = dto.Username.Trim();
        var email = dto.Email.Trim();

        if (await _db.Users.AnyAsync(u => u.Username == username, ct))
            throw new ValidationException($"Username '{username}' is already taken.");

        if (await _db.Users.AnyAsync(u => u.Email == email, ct))
            throw new ValidationException($"Email '{email}' is already in use.");

        var validRoles = await ValidateRoleNamesAsync(dto.Roles, ct);

        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = username,
            Email = email,
            FirstName = dto.FirstName.Trim(),
            LastName = dto.LastName.Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password),
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _db.Users.Add(user);

        foreach (var role in validRoles)
            _db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });

        await _db.SaveChangesAsync(ct);

        return await GetUserByIdAsync(user.Id, ct);
    }

    // Updates name and email; the username is immutable because audit entries refer to it
    public async Task<UserDto> UpdateUserAsync(Guid id, UpdateUserDto dto, CancellationToken ct = default)
    {
        var user = await LoadUserAsync(id, ct);

        if (!string.IsNullOrWhiteSpace(dto.Email) && dto.Email.Trim() != user.Email)
        {
            var email = dto.Email.Trim();
            if (!IsPlausibleEmail(email))
                throw new ValidationException("A valid email address is required.");
            if (await _db.Users.AnyAsync(u => u.Email == email && u.Id != id, ct))
                throw new ValidationException($"Email '{email}' is already in use.");
            user.Email = email;
        }

        if (!string.IsNullOrWhiteSpace(dto.FirstName))
            user.FirstName = RequireMaxLength(dto.FirstName.Trim(), "First name");

        if (!string.IsNullOrWhiteSpace(dto.LastName))
            user.LastName = RequireMaxLength(dto.LastName.Trim(), "Last name");

        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return await GetUserByIdAsync(id, ct);
    }

    // Replaces the user's roles. Guards: at least one role, admins can't drop their own
    // Admin role, and the last active Admin keeps the role.
    public async Task<UserDto> AssignRolesAsync(Guid id, IEnumerable<string> roles, Guid actingUserId, CancellationToken ct = default)
    {
        var user = await LoadUserAsync(id, ct);
        var roleList = roles.Distinct().ToList();
        var validRoles = await ValidateRoleNamesAsync(roleList, ct);

        var isAdminNow = HasRole(user, RoleNames.Admin);
        var losesAdmin = isAdminNow && !roleList.Contains(RoleNames.Admin);

        if (losesAdmin && id == actingUserId)
            throw new ValidationException("You can't remove your own Admin role.");

        if (losesAdmin && user.IsActive && await CountOtherActiveAdminsAsync(id, ct) == 0)
            throw new ValidationException("At least one active Admin is required.");

        // Apply only the difference so unchanged assignments are left alone
        var wantedRoleIds = validRoles.Select(r => r.Id).ToHashSet();
        var currentRoleIds = user.UserRoles.Select(ur => ur.RoleId).ToHashSet();

        _db.UserRoles.RemoveRange(user.UserRoles.Where(ur => !wantedRoleIds.Contains(ur.RoleId)).ToList());
        foreach (var roleId in wantedRoleIds.Where(rid => !currentRoleIds.Contains(rid)))
            _db.UserRoles.Add(new UserRole { UserId = id, RoleId = roleId });

        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return await GetUserByIdAsync(id, ct);
    }

    // Activates or deactivates an account. Deactivating revokes all refresh tokens.
    // Guards: no self-deactivation, and the last active Admin can't be deactivated.
    public async Task<UserDto> SetActiveStatusAsync(Guid id, bool isActive, Guid actingUserId, CancellationToken ct = default)
    {
        var user = await LoadUserAsync(id, ct);

        if (!isActive)
        {
            if (id == actingUserId)
                throw new ValidationException("You can't deactivate your own account.");

            if (user.IsActive && HasRole(user, RoleNames.Admin) && await CountOtherActiveAdminsAsync(id, ct) == 0)
                throw new ValidationException("At least one active Admin is required.");

            await RevokeRefreshTokensAsync(id, ct);
        }

        user.IsActive = isActive;
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return await GetUserByIdAsync(id, ct);
    }

    // Locks an account until an administrator unlocks it, and signs the user out everywhere.
    // Inputs: the user to lock and the signed-in admin. Returns the updated user.
    // Guards: no locking yourself, and at least one Admin who can sign in must remain.
    public async Task<UserDto> LockAsync(Guid id, Guid actingUserId, CancellationToken ct = default)
    {
        if (id == actingUserId)
            throw new ValidationException("You can't lock your own account.");

        var user = await LoadUserAsync(id, ct);

        if (user.IsActive && HasRole(user, RoleNames.Admin) && await CountOtherActiveAdminsAsync(id, ct) == 0)
            throw new ValidationException("At least one Admin who can sign in is required.");

        user.LockoutEnd = User.AdminLockoutEnd;
        user.UpdatedAt = DateTime.UtcNow;
        await RevokeRefreshTokensAsync(id, ct);
        await _db.SaveChangesAsync(ct);

        return await GetUserByIdAsync(id, ct);
    }

    // Clears a sign-in lockout (timed or admin) and the failed-attempt counter
    public async Task<UserDto> UnlockAsync(Guid id, CancellationToken ct = default)
    {
        var user = await LoadUserAsync(id, ct);

        user.FailedLoginAttempts = 0;
        user.LockoutEnd = null;
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return await GetUserByIdAsync(id, ct);
    }

    // Sets a new temporary password, clears a timed lockout and signs the user out everywhere.
    // The password itself is never stored or logged; only its BCrypt hash is saved.
    public async Task ResetPasswordAsync(Guid id, string newPassword, CancellationToken ct = default)
    {
        ValidatePassword(newPassword);
        var user = await LoadUserAsync(id, ct);

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        user.FailedLoginAttempts = 0;
        if (!user.IsLockedByAdmin)          // an admin lock stays until someone unlocks it on purpose
            user.LockoutEnd = null;
        user.UpdatedAt = DateTime.UtcNow;
        await RevokeRefreshTokensAsync(id, ct);

        await _db.SaveChangesAsync(ct);
    }

    // ===== Helpers =====

    // Loads a user with roles or throws KeyNotFoundException
    private async Task<User> LoadUserAsync(Guid id, CancellationToken ct) =>
        await _db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == id, ct)
        ?? throw new KeyNotFoundException($"User {id} not found.");

    // Returns userId → time of last sign-in. Refresh tokens are only issued at sign-in,
    // so the newest token's CreatedAt is the last sign-in time.
    private async Task<Dictionary<Guid, DateTime>> GetLastLoginTimesAsync(List<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0) return new Dictionary<Guid, DateTime>();

        var rows = await _db.RefreshTokens
            .Where(t => userIds.Contains(t.UserId))
            .GroupBy(t => t.UserId)
            .Select(g => new { UserId = g.Key, Last = g.Max(t => t.CreatedAt) })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.UserId, r => r.Last);
    }

    // Null when the user has never signed in (avoids DateTime.MinValue from GetValueOrDefault)
    private static DateTime? LastLoginOrNull(Dictionary<Guid, DateTime> lastLogins, Guid userId) =>
        lastLogins.TryGetValue(userId, out var last) ? last : null;

    // Counts Admins other than the given user who can still sign in
    // (active and not locked by an administrator; a timed lockout clears itself)
    private Task<int> CountOtherActiveAdminsAsync(Guid excludedUserId, CancellationToken ct) =>
        _db.Users.CountAsync(u =>
            u.Id != excludedUserId && u.IsActive &&
            (u.LockoutEnd == null || u.LockoutEnd < User.AdminLockoutEnd) &&
            u.UserRoles.Any(ur => ur.Role.Name == RoleNames.Admin), ct);

    // Marks every still-valid refresh token for the user as revoked
    private async Task RevokeRefreshTokensAsync(Guid userId, CancellationToken ct)
    {
        var tokens = await _db.RefreshTokens.Where(t => t.UserId == userId && !t.IsRevoked).ToListAsync(ct);
        foreach (var token in tokens)
            token.IsRevoked = true;
    }

    private static bool HasRole(User user, string roleName) =>
        user.UserRoles.Any(ur => ur.Role?.Name == roleName);

    // Validates required fields, lengths and password strength for user creation
    private static void ValidateCreateInput(CreateUserDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Username))
            throw new ValidationException("Username is required.");
        RequireMaxLength(dto.Username.Trim(), "Username");
        if (string.IsNullOrWhiteSpace(dto.Email) || !IsPlausibleEmail(dto.Email.Trim()))
            throw new ValidationException("A valid email address is required.");
        if (string.IsNullOrWhiteSpace(dto.FirstName))
            throw new ValidationException("First name is required.");
        RequireMaxLength(dto.FirstName.Trim(), "First name");
        if (string.IsNullOrWhiteSpace(dto.LastName))
            throw new ValidationException("Last name is required.");
        RequireMaxLength(dto.LastName.Trim(), "Last name");
        ValidatePassword(dto.Password);
    }

    private static void ValidatePassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
            throw new ValidationException($"Password must be at least {MinPasswordLength} characters.");
    }

    private static string RequireMaxLength(string value, string fieldName) =>
        value.Length > MaxNameLength
            ? throw new ValidationException($"{fieldName} must not exceed {MaxNameLength} characters.")
            : value;

    // Light email check: one "@" with text on both sides and a dot in the domain
    private static bool IsPlausibleEmail(string email)
    {
        var at = email.IndexOf('@');
        return at > 0 && at == email.LastIndexOf('@') && email.IndexOf('.', at) > at + 1 && !email.EndsWith('.');
    }

    // Resolves role names to Role entities; requires at least one and throws if any is invalid
    private async Task<List<Role>> ValidateRoleNamesAsync(IEnumerable<string> roleNames, CancellationToken ct)
    {
        var names = roleNames.Distinct().ToList();
        if (names.Count == 0)
            throw new ValidationException("Pick at least one role.");

        var roles = await _db.Roles.Where(r => names.Contains(r.Name)).ToListAsync(ct);
        var invalid = names.Except(roles.Select(r => r.Name)).ToList();

        if (invalid.Count > 0)
            throw new ValidationException($"Invalid role(s): {string.Join(", ", invalid)}.");

        return roles;
    }

    private static UserDto MapToDto(User user, DateTime? lastLoginAt) => new()
    {
        Id = user.Id,
        Username = user.Username,
        Email = user.Email,
        FirstName = user.FirstName,
        LastName = user.LastName,
        FullName = user.FullName,
        IsActive = user.IsActive,
        IsLockedOut = user.IsLockedOut,
        IsLockedByAdmin = user.IsLockedByAdmin,
        LockoutEnd = user.IsLockedOut ? user.LockoutEnd : null,
        LastLoginAt = lastLoginAt,
        Roles = user.UserRoles.Select(ur => ur.Role.Name).OrderBy(n => n).ToList(),
        CreatedAt = user.CreatedAt
    };
}
