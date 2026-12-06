using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.User;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class UserService : IUserService
    {
        private readonly UserManager<User> _userManager;
        private readonly RoleManager<IdentityRole<int>> _roleManager;
        private readonly SeamsDbContext _dbContext;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public UserService(
            UserManager<User> userManager,
            RoleManager<IdentityRole<int>> roleManager,
            SeamsDbContext dbContext,
            IHttpContextAccessor httpContextAccessor)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _dbContext = dbContext;
            _httpContextAccessor = httpContextAccessor;
        }

        public async Task<IEnumerable<UserResponse>> GetAllUsersAsync()
        {
            var users = await _userManager.Users.OrderBy(u => u.Email).ToListAsync();

            var responses = new List<UserResponse>(users.Count);
            foreach (var user in users)
            {
                responses.Add(await ToResponseAsync(user));
            }

            return responses;
        }

        public async Task<UserResponse?> GetUserByIdAsync(int userId)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            return user == null ? null : await ToResponseAsync(user);
        }

        public async Task<UserResponse?> CreateUserAsync(CreateUserRequest request)
        {
            var normalizedRole = NormalizeRole(request.Role);
            if (!await _roleManager.RoleExistsAsync(normalizedRole))
                throw new InvalidOperationException($"Role '{normalizedRole}' does not exist.");

            // School admins (headmasters) may only create department admin (president) accounts; ceo can create any role.
            var httpContext = _httpContextAccessor.HttpContext;
            var isCeo = httpContext?.User?.IsInRole(Roles.Ceo) == true;
            if (!isCeo)
            {
                var isSchoolAdmin = httpContext?.User?.IsInRole(Roles.Headmaster) == true
                    || httpContext?.User?.IsInRole(Roles.SchoolAdmin) == true;
                if (!isSchoolAdmin)
                    throw new InvalidOperationException("You are not allowed to create users.");
                if (normalizedRole != Roles.President && normalizedRole != Roles.DepartmentAdmin)
                    throw new InvalidOperationException("School admins can only create department admin accounts.");
            }

            if (await _userManager.FindByEmailAsync(request.Email) != null)
                throw new InvalidOperationException($"A user with email '{request.Email}' already exists.");

            var user = new User
            {
                UserName = request.Email,
                Email = request.Email,
                EmailConfirmed = true,
                IsActive = 1,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            var createResult = await _userManager.CreateAsync(user, request.Password);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Failed to create user: {string.Join("; ", createResult.Errors.Select(e => e.Description))}");
            }

            // Single-role app: assign the requested role.
            await IdentityRoleUtility.ReplaceRoleAsync(_userManager, user, normalizedRole);

            return await ToResponseAsync(user);
        }

        public async Task<UserResponse?> AssignRoleAsync(int userId, string role)
        {
            var normalizedRole = NormalizeRole(role);
            if (!await _roleManager.RoleExistsAsync(normalizedRole))
                throw new InvalidOperationException($"Role '{normalizedRole}' does not exist.");

            // School admins (headmasters) may only assign the department admin (president) role; ceo can assign any role.
            var httpContext = _httpContextAccessor.HttpContext;
            var isCeo = httpContext?.User?.IsInRole(Roles.Ceo) == true;
            if (!isCeo)
            {
                var isSchoolAdmin = httpContext?.User?.IsInRole(Roles.Headmaster) == true
                    || httpContext?.User?.IsInRole(Roles.SchoolAdmin) == true;
                if (!isSchoolAdmin)
                    throw new InvalidOperationException("You are not allowed to assign roles.");
                if (normalizedRole != Roles.President && normalizedRole != Roles.DepartmentAdmin)
                    throw new InvalidOperationException("School admins can only assign the department admin role.");
            }

            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null) return null;

            // Single-role app: assigning a role replaces any role the user already has.
            await IdentityRoleUtility.ReplaceRoleAsync(_userManager, user, normalizedRole);

            return await ToResponseAsync(user);
        }

        public async Task<UserResponse?> RemoveRoleAsync(int userId, string role)
        {
            var normalizedRole = NormalizeRole(role);
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null) return null;

            if (!await _userManager.IsInRoleAsync(user, normalizedRole))
                return await ToResponseAsync(user);

            if (normalizedRole == Roles.Ceo)
            {
                var ceos = await _userManager.GetUsersInRoleAsync(Roles.Ceo);
                if (ceos.Count <= 1)
                    throw new InvalidOperationException("Cannot remove the last ceo.");
            }

            var result = await _userManager.RemoveFromRoleAsync(user, normalizedRole);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Failed to remove role: {string.Join("; ", result.Errors.Select(e => e.Description))}");
            }

            return await ToResponseAsync(user);
        }

        private async Task<UserResponse> ToResponseAsync(User user)
        {
            var roles = await _userManager.GetRolesAsync(user);

            return new UserResponse
            {
                Id = user.Id,
                UserName = user.UserName,
                Email = user.Email,
                IsActive = user.IsActive,
                Role = roles.FirstOrDefault()
            };
        }

        private int? GetCurrentUserId()
        {
            var claim = _httpContextAccessor.HttpContext?.User
                .FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
            if (claim == null || !int.TryParse(claim.Value, out var id))
                return null;
            return id;
        }

        private async Task<bool> IsInRoleAsync(int? userId, string role)
        {
            if (userId == null) return false;
            var user = await _userManager.FindByIdAsync(userId.Value.ToString());
            return user != null && await _userManager.IsInRoleAsync(user, role);
        }

        private static string NormalizeRole(string role)
        {
            return role.Trim().ToLowerInvariant();
        }
    }
}

