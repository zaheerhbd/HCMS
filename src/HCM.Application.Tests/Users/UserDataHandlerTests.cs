using FluentAssertions;
using FluentValidation;
using HCM.Application.Tests.Helpers;
using HCM.Application.Users.DataHandlers;
using HCM.Application.Users.DTOs;
using HCM.Domain.Entities;
using HCM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HCM.Application.Tests.Users;

public class UserDataHandlerTests
{
    // ===== Test data helpers =====

    // Creates an InMemory context with the five standard roles
    private static async Task<ApplicationDbContext> NewDbAsync()
    {
        var db = TestDbContextFactory.Create();
        var roleId = 1;
        foreach (var name in RoleNames.All)
            db.Roles.Add(new Role { Id = roleId++, Name = name });
        await db.SaveChangesAsync();
        return db;
    }

    // Adds a user with the given roles and state, returning the saved entity
    private static async Task<User> AddUserAsync(ApplicationDbContext db, string username, string[] roles,
        bool isActive = true, DateTime? lockoutEnd = null, string last = "Doe")
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = username,
            Email = $"{username}@hcms.local",
            FirstName = "Test",
            LastName = last,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Password1!"),
            IsActive = isActive,
            LockoutEnd = lockoutEnd,
            FailedLoginAttempts = lockoutEnd is null ? 0 : 5,
            CreatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        foreach (var roleName in roles)
        {
            var role = await db.Roles.SingleAsync(r => r.Name == roleName);
            db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });
        }
        await db.SaveChangesAsync();
        return user;
    }

    private static CreateUserDto ValidCreate(string username = "newuser") => new()
    {
        Username = username,
        Email = $"{username}@hcms.local",
        FirstName = "New",
        LastName = "User",
        Password = "TempPass1",
        Roles = [RoleNames.Clinician]
    };

    // ===== List and filters =====

    [Fact]
    public async Task GetUsersAsync_FiltersByRoleAndStatus()
    {
        await using var db = await NewDbAsync();
        await AddUserAsync(db, "admin1", [RoleNames.Admin], last: "A");
        await AddUserAsync(db, "clin1", [RoleNames.Clinician], last: "B");
        await AddUserAsync(db, "clin2", [RoleNames.Clinician], lockoutEnd: DateTime.UtcNow.AddMinutes(10), last: "C");
        await AddUserAsync(db, "clin3", [RoleNames.Clinician], isActive: false, last: "D");
        var sut = new UserDataHandler(db);

        (await sut.GetUsersAsync(new UserListQuery { Role = RoleNames.Clinician })).TotalCount.Should().Be(3);
        (await sut.GetUsersAsync(new UserListQuery { Status = "active" })).Items.Select(u => u.Username)
            .Should().Equal("admin1", "clin1");
        var locked = await sut.GetUsersAsync(new UserListQuery { Status = "locked" });
        locked.Items.Should().ContainSingle(u => u.Username == "clin2" && u.IsLockedOut);
        (await sut.GetUsersAsync(new UserListQuery { Status = "inactive" })).Items.Should().ContainSingle(u => u.Username == "clin3");
    }

    [Fact]
    public async Task GetUsersAsync_WithUnknownStatus_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var sut = new UserDataHandler(db);

        await sut.Invoking(s => s.GetUsersAsync(new UserListQuery { Status = "deleted" }))
            .Should().ThrowAsync<ValidationException>();
    }

    [Fact]
    public async Task GetUserByIdAsync_ReturnsLastLoginFromNewestRefreshToken()
    {
        await using var db = await NewDbAsync();
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician]);
        var newest = new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
        db.RefreshTokens.Add(new RefreshToken { Id = Guid.NewGuid(), UserId = user.Id, Token = "a", CreatedAt = newest.AddDays(-2), ExpiresAt = newest });
        db.RefreshTokens.Add(new RefreshToken { Id = Guid.NewGuid(), UserId = user.Id, Token = "b", CreatedAt = newest, ExpiresAt = newest.AddDays(7) });
        await db.SaveChangesAsync();

        var result = await new UserDataHandler(db).GetUserByIdAsync(user.Id);

        result.LastLoginAt.Should().Be(newest);
    }

    [Fact]
    public async Task GetUserByIdAsync_WhenNeverSignedIn_ReturnsNullLastLogin()
    {
        await using var db = await NewDbAsync();
        var user = await AddUserAsync(db, "newbie", [RoleNames.Clinician]);

        var result = await new UserDataHandler(db).GetUserByIdAsync(user.Id);

        result.LastLoginAt.Should().BeNull();
    }

    // ===== Create and update =====

    [Fact]
    public async Task CreateUserAsync_WithValidInput_HashesPasswordAndAssignsRoles()
    {
        await using var db = await NewDbAsync();
        var sut = new UserDataHandler(db);

        var result = await sut.CreateUserAsync(ValidCreate());

        result.Roles.Should().Equal(RoleNames.Clinician);
        var saved = await db.Users.SingleAsync(u => u.Id == result.Id);
        saved.PasswordHash.Should().NotBe("TempPass1");
        BCrypt.Net.BCrypt.Verify("TempPass1", saved.PasswordHash).Should().BeTrue();
    }

    [Fact]
    public async Task CreateUserAsync_WithNoRoles_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var dto = ValidCreate();
        dto.Roles = [];

        await new UserDataHandler(db).Invoking(s => s.CreateUserAsync(dto))
            .Should().ThrowAsync<ValidationException>().WithMessage("*at least one role*");
    }

    [Fact]
    public async Task CreateUserAsync_WithDuplicateUsername_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        await AddUserAsync(db, "taken", [RoleNames.Clinician]);

        await new UserDataHandler(db).Invoking(s => s.CreateUserAsync(ValidCreate("taken")))
            .Should().ThrowAsync<ValidationException>().WithMessage("*already taken*");
    }

    [Fact]
    public async Task UpdateUserAsync_WithInvalidEmail_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician]);

        await new UserDataHandler(db).Invoking(s => s.UpdateUserAsync(user.Id, new UpdateUserDto { Email = "not-an-email" }))
            .Should().ThrowAsync<ValidationException>();
    }

    // ===== Roles safeguards =====

    [Fact]
    public async Task AssignRolesAsync_ReplacesRoles()
    {
        await using var db = await NewDbAsync();
        var admin = await AddUserAsync(db, "admin1", [RoleNames.Admin]);
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician]);

        var result = await new UserDataHandler(db).AssignRolesAsync(user.Id, [RoleNames.Supervisor, RoleNames.CareCoordinator], admin.Id);

        result.Roles.Should().BeEquivalentTo([RoleNames.Supervisor, RoleNames.CareCoordinator]);
    }

    [Fact]
    public async Task AssignRolesAsync_RemovingOwnAdminRole_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var me = await AddUserAsync(db, "me", [RoleNames.Admin]);
        await AddUserAsync(db, "other", [RoleNames.Admin]);

        await new UserDataHandler(db).Invoking(s => s.AssignRolesAsync(me.Id, [RoleNames.Supervisor], me.Id))
            .Should().ThrowAsync<ValidationException>().WithMessage("*your own Admin role*");
    }

    [Fact]
    public async Task AssignRolesAsync_RemovingLastActiveAdmin_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var me = await AddUserAsync(db, "me", [RoleNames.Supervisor]);
        var lastAdmin = await AddUserAsync(db, "boss", [RoleNames.Admin]);
        await AddUserAsync(db, "former", [RoleNames.Admin], isActive: false);

        await new UserDataHandler(db).Invoking(s => s.AssignRolesAsync(lastAdmin.Id, [RoleNames.Clinician], me.Id))
            .Should().ThrowAsync<ValidationException>().WithMessage("*one active Admin*");
    }

    // ===== Activation safeguards =====

    [Fact]
    public async Task SetActiveStatusAsync_DeactivatingSelf_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var me = await AddUserAsync(db, "me", [RoleNames.Admin]);
        await AddUserAsync(db, "other", [RoleNames.Admin]);

        await new UserDataHandler(db).Invoking(s => s.SetActiveStatusAsync(me.Id, false, me.Id))
            .Should().ThrowAsync<ValidationException>().WithMessage("*your own account*");
    }

    [Fact]
    public async Task SetActiveStatusAsync_DeactivatingLastActiveAdmin_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var lastAdmin = await AddUserAsync(db, "boss", [RoleNames.Admin]);

        await new UserDataHandler(db).Invoking(s => s.SetActiveStatusAsync(lastAdmin.Id, false, Guid.NewGuid()))
            .Should().ThrowAsync<ValidationException>().WithMessage("*one active Admin*");
    }

    [Fact]
    public async Task SetActiveStatusAsync_Deactivating_RevokesRefreshTokens()
    {
        await using var db = await NewDbAsync();
        var admin = await AddUserAsync(db, "admin1", [RoleNames.Admin]);
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician]);
        db.RefreshTokens.Add(new RefreshToken { Id = Guid.NewGuid(), UserId = user.Id, Token = "t", CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddDays(7) });
        await db.SaveChangesAsync();

        var result = await new UserDataHandler(db).SetActiveStatusAsync(user.Id, false, admin.Id);

        result.IsActive.Should().BeFalse();
        (await db.RefreshTokens.SingleAsync(t => t.UserId == user.Id)).IsRevoked.Should().BeTrue();
    }

    // ===== Lock =====

    [Fact]
    public async Task LockAsync_LocksWithoutExpiryAndRevokesRefreshTokens()
    {
        await using var db = await NewDbAsync();
        var admin = await AddUserAsync(db, "admin1", [RoleNames.Admin]);
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician]);
        db.RefreshTokens.Add(new RefreshToken { Id = Guid.NewGuid(), UserId = user.Id, Token = "t", CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddDays(7) });
        await db.SaveChangesAsync();

        var result = await new UserDataHandler(db).LockAsync(user.Id, admin.Id);

        result.IsLockedOut.Should().BeTrue();
        result.IsLockedByAdmin.Should().BeTrue();
        (await db.Users.SingleAsync(u => u.Id == user.Id)).LockoutEnd.Should().Be(User.AdminLockoutEnd);
        (await db.RefreshTokens.SingleAsync(t => t.UserId == user.Id)).IsRevoked.Should().BeTrue();
    }

    [Fact]
    public async Task LockAsync_LockingSelf_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var me = await AddUserAsync(db, "me", [RoleNames.Admin]);
        await AddUserAsync(db, "other", [RoleNames.Admin]);

        await new UserDataHandler(db).Invoking(s => s.LockAsync(me.Id, me.Id))
            .Should().ThrowAsync<ValidationException>().WithMessage("*your own account*");
    }

    [Fact]
    public async Task LockAsync_LockingLastAdminWhoCanSignIn_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var me = await AddUserAsync(db, "me", [RoleNames.Admin]);
        var other = await AddUserAsync(db, "other", [RoleNames.Admin], lockoutEnd: User.AdminLockoutEnd);

        // "other" is already admin-locked, so "me" is the only Admin left who can sign in
        await new UserDataHandler(db).Invoking(s => s.LockAsync(me.Id, other.Id))
            .Should().ThrowAsync<ValidationException>().WithMessage("*one Admin who can sign in*");
    }

    [Fact]
    public async Task UnlockAsync_ClearsAdminLock()
    {
        await using var db = await NewDbAsync();
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician], lockoutEnd: User.AdminLockoutEnd);

        var result = await new UserDataHandler(db).UnlockAsync(user.Id);

        result.IsLockedOut.Should().BeFalse();
        result.IsLockedByAdmin.Should().BeFalse();
    }

    [Fact]
    public async Task ResetPasswordAsync_KeepsAdminLock()
    {
        await using var db = await NewDbAsync();
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician], lockoutEnd: User.AdminLockoutEnd);

        await new UserDataHandler(db).ResetPasswordAsync(user.Id, "BrandNew99");

        (await db.Users.SingleAsync(u => u.Id == user.Id)).LockoutEnd.Should().Be(User.AdminLockoutEnd);
    }

    // ===== Unlock and reset password =====

    [Fact]
    public async Task UnlockAsync_ClearsLockoutAndFailedAttempts()
    {
        await using var db = await NewDbAsync();
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician], lockoutEnd: DateTime.UtcNow.AddMinutes(10));

        var result = await new UserDataHandler(db).UnlockAsync(user.Id);

        result.IsLockedOut.Should().BeFalse();
        var saved = await db.Users.SingleAsync(u => u.Id == user.Id);
        saved.FailedLoginAttempts.Should().Be(0);
        saved.LockoutEnd.Should().BeNull();
    }

    [Fact]
    public async Task ResetPasswordAsync_SetsNewHashAndUnlocks()
    {
        await using var db = await NewDbAsync();
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician], lockoutEnd: DateTime.UtcNow.AddMinutes(10));

        await new UserDataHandler(db).ResetPasswordAsync(user.Id, "BrandNew99");

        var saved = await db.Users.SingleAsync(u => u.Id == user.Id);
        BCrypt.Net.BCrypt.Verify("BrandNew99", saved.PasswordHash).Should().BeTrue();
        saved.LockoutEnd.Should().BeNull();
    }

    [Fact]
    public async Task ResetPasswordAsync_WithShortPassword_ThrowsValidationException()
    {
        await using var db = await NewDbAsync();
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician]);

        await new UserDataHandler(db).Invoking(s => s.ResetPasswordAsync(user.Id, "short"))
            .Should().ThrowAsync<ValidationException>();
    }

    [Fact]
    public async Task ResetPasswordAsync_NeverWritesPasswordHashToAuditLog()
    {
        await using var db = await NewDbAsync();
        var user = await AddUserAsync(db, "jdoe", [RoleNames.Clinician]);

        await new UserDataHandler(db).ResetPasswordAsync(user.Id, "BrandNew99");

        var hash = (await db.Users.SingleAsync(u => u.Id == user.Id)).PasswordHash;
        var audit = await db.AuditLogs.Where(a => a.EntityType == nameof(User)).ToListAsync();
        audit.Should().NotBeEmpty();
        audit.Should().OnlyContain(a => (a.NewValues ?? "").Contains("[redacted]") || !(a.NewValues ?? "").Contains("PasswordHash"));
        audit.Should().NotContain(a => (a.NewValues ?? "").Contains(hash) || (a.OldValues ?? "").Contains("$2"));
    }
}
