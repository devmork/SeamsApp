using SeamsApp.DTOs.User;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IUserService
    {
        Task<IEnumerable<UserResponse>> GetAllUsersAsync();
        Task<UserResponse?> GetUserByIdAsync(int userId);
        Task<UserResponse?> CreateUserAsync(CreateUserRequest request);
        Task<UserResponse?> AssignRoleAsync(int userId, string role);
        Task<UserResponse?> RemoveRoleAsync(int userId, string role);
        Task<UserResponse?> SetActiveAsync(int userId, int active);
    }
}

