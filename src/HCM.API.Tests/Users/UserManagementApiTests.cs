using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using HCM.API.Controllers;
using HCM.API.Tests.Fixtures;
using HCM.Application.Auth.DTOs;
using HCM.Application.Users.DTOs;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace HCM.API.Tests.Users;

// End-to-end checks for /api/users: role gate, ProblemDetails errors and the new
// unlock / reset-password / safeguard behaviour.
public class UserManagementApiTests : IClassFixture<ApiFactory>
{
    private const string AdminUser = "admin";
    private const string AdminPassword = "Admin@123!";

    private readonly ApiFactory _factory;

    public UserManagementApiTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task GetUsers_AsClinician_Returns403()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestAuth.MintToken(_factory, "Clinician"));

        var response = await client.GetAsync("/api/users");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateThenResetPassword_NewPasswordSignsIn()
    {
        var admin = await TestAuth.LoginAsClientAsync(_factory, AdminUser, AdminPassword);
        var create = await admin.PostAsJsonAsync("/api/users", new CreateUserDto
        {
            Username = "reset.me", Email = "reset.me@hcms.local", FirstName = "Reset", LastName = "Me",
            Password = "FirstPass1", Roles = ["Clinician"]
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await create.Content.ReadFromJsonAsync<UserDto>();

        var reset = await admin.PostAsJsonAsync($"/api/users/{created!.Id}/reset-password", new ResetPasswordDto { NewPassword = "SecondPass2" });
        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var login = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("reset.me", "SecondPass2"));
        login.StatusCode.Should().Be(HttpStatusCode.OK);

        var detail = await admin.GetFromJsonAsync<UserDto>($"/api/users/{created.Id}");
        detail!.LastLoginAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ResetPassword_TooShort_Returns400ProblemDetailsWithMessage()
    {
        var admin = await TestAuth.LoginAsClientAsync(_factory, AdminUser, AdminPassword);
        var list = await admin.GetFromJsonAsync<UserListDto>("/api/users?search=sarah.jones");

        var response = await admin.PostAsJsonAsync($"/api/users/{list!.Items[0].Id}/reset-password", new ResetPasswordDto { NewPassword = "short" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem!.Detail.Should().Contain("at least 8 characters");
    }

    [Fact]
    public async Task DeactivateSelf_Returns400()
    {
        var admin = await TestAuth.LoginAsClientAsync(_factory, AdminUser, AdminPassword);
        var list = await admin.GetFromJsonAsync<UserListDto>("/api/users?search=admin&role=Admin");
        var me = list!.Items.Single(u => u.Username == AdminUser);

        var response = await admin.PutAsJsonAsync($"/api/users/{me.Id}/status", new SetActiveStatusDto { IsActive = false });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail.Should().Contain("your own account");
    }

    [Fact]
    public async Task LockThenUnlock_BlocksAndRestoresSignIn()
    {
        var admin = await TestAuth.LoginAsClientAsync(_factory, AdminUser, AdminPassword);
        var create = await admin.PostAsJsonAsync("/api/users", new CreateUserDto
        {
            Username = "lock.me", Email = "lock.me@hcms.local", FirstName = "Lock", LastName = "Me",
            Password = "LockPass1", Roles = ["Clinician"]
        });
        var created = await create.Content.ReadFromJsonAsync<UserDto>();

        var lockResponse = await admin.PostAsync($"/api/users/{created!.Id}/lock", null);
        lockResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await lockResponse.Content.ReadFromJsonAsync<UserDto>())!.IsLockedByAdmin.Should().BeTrue();

        var blocked = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("lock.me", "LockPass1"));
        blocked.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await admin.PostAsync($"/api/users/{created.Id}/unlock", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var allowed = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("lock.me", "LockPass1"));
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetUsers_WithBadStatus_Returns400()
    {
        var admin = await TestAuth.LoginAsClientAsync(_factory, AdminUser, AdminPassword);

        var response = await admin.GetAsync("/api/users?status=deleted");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
