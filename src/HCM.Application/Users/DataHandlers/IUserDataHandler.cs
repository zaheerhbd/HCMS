using HCM.Application.Users.DTOs;

namespace HCM.Application.Users.DataHandlers;

public interface IUserDataHandler
{
    Task<UserListDto> GetUsersAsync(UserListQuery query, CancellationToken ct = default);
    Task<UserDto> GetUserByIdAsync(Guid id, CancellationToken ct = default);
    Task<UserDto> CreateUserAsync(CreateUserDto dto, CancellationToken ct = default);
    Task<UserDto> UpdateUserAsync(Guid id, UpdateUserDto dto, CancellationToken ct = default);
    Task<UserDto> AssignRolesAsync(Guid id, IEnumerable<string> roles, Guid actingUserId, CancellationToken ct = default);
    Task<UserDto> SetActiveStatusAsync(Guid id, bool isActive, Guid actingUserId, CancellationToken ct = default);
    Task<UserDto> LockAsync(Guid id, Guid actingUserId, CancellationToken ct = default);
    Task<UserDto> UnlockAsync(Guid id, CancellationToken ct = default);
    Task ResetPasswordAsync(Guid id, string newPassword, CancellationToken ct = default);
}
