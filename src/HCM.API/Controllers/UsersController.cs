using System.Security.Claims;
using HCM.Application.Users.DataHandlers;
using HCM.Application.Users.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HCM.API.Controllers;

// Admin user management. Errors (validation 400, not found 404) are turned into
// ProblemDetails by ExceptionHandlerMiddleware, so actions don't catch exceptions.
[ApiController]
[Route("api/users")]
[Authorize(Roles = "Admin")]
public class UsersController : ControllerBase
{
    private const int AssignableListSize = 200;

    private readonly IUserDataHandler _handler;

    public UsersController(IUserDataHandler handler)
    {
        _handler = handler;
    }

    // Lightweight list of active users for dropdowns — accessible to all authenticated users
    [HttpGet("assignable")]
    [Authorize]
    public async Task<IActionResult> GetAssignableUsers(CancellationToken ct)
    {
        var result = await _handler.GetUsersAsync(
            new UserListQuery { PageSize = AssignableListSize, Status = UserDataHandler.StatusActive }, ct);
        var items = result.Items
            .Select(u => new { u.Id, u.FullName, u.Email, u.Roles })
            .ToList();
        return Ok(items);
    }

    // Paged user list with optional search, role and status ("active", "locked", "inactive") filters
    [HttpGet]
    public async Task<IActionResult> GetUsers(
        [FromQuery] string? search,
        [FromQuery] string? role,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var query = new UserListQuery { Search = search, Role = role, Status = status, Page = page, PageSize = pageSize };
        return Ok(await _handler.GetUsersAsync(query, ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetUser(Guid id, CancellationToken ct) =>
        Ok(await _handler.GetUserByIdAsync(id, ct));

    [HttpPost]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserDto dto, CancellationToken ct)
    {
        var result = await _handler.CreateUserAsync(dto, ct);
        return CreatedAtAction(nameof(GetUser), new { id = result.Id }, result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> UpdateUser(Guid id, [FromBody] UpdateUserDto dto, CancellationToken ct) =>
        Ok(await _handler.UpdateUserAsync(id, dto, ct));

    [HttpPost("{id:guid}/roles")]
    public async Task<IActionResult> AssignRoles(Guid id, [FromBody] AssignRolesDto dto, CancellationToken ct) =>
        Ok(await _handler.AssignRolesAsync(id, dto.Roles, GetCurrentUserId(), ct));

    [HttpPut("{id:guid}/status")]
    public async Task<IActionResult> SetActiveStatus(Guid id, [FromBody] SetActiveStatusDto dto, CancellationToken ct) =>
        Ok(await _handler.SetActiveStatusAsync(id, dto.IsActive, GetCurrentUserId(), ct));

    [HttpPost("{id:guid}/lock")]
    public async Task<IActionResult> Lock(Guid id, CancellationToken ct) =>
        Ok(await _handler.LockAsync(id, GetCurrentUserId(), ct));

    [HttpPost("{id:guid}/unlock")]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken ct) =>
        Ok(await _handler.UnlockAsync(id, ct));

    // Sets a temporary password. Returns 204; the password is never echoed back.
    [HttpPost("{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, [FromBody] ResetPasswordDto dto, CancellationToken ct)
    {
        await _handler.ResetPasswordAsync(id, dto.NewPassword, ct);
        return NoContent();
    }

    // Reads the signed-in user's ID from the JWT; throws 401 if missing
    private Guid GetCurrentUserId() =>
        Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id)
            ? id
            : throw new UnauthorizedAccessException("User ID claim missing.");
}
