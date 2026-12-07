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
            var query = _userManager.Users.AsQueryable();

            // A school-bound super admin only ever sees their own school's accounts; the
            // seeded super admin (bound to no school) sees all. School binding for
            // super admins disappears with the School tier in #46.
            var callerId = GetCurrentUserId();
            if (callerId != null)
            {
                var caller = await _userManager.FindByIdAsync(callerId.Value.ToString());
                if (caller?.SchoolId is int schoolId)
                    query = query.Where(u => u.SchoolId == schoolId);
            }

            var users = await query.OrderBy(u => u.Email).ToListAsync();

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

            // The super admin seat is fixed: one seeded account, never created or assigned.
            if (normalizedRole == Roles.SuperAdmin)
                throw new InvalidOperationException("The super admin seat is fixed and cannot be assigned.");

            // Only a super admin may create users (the two former admin seats'
            // narrowing collapses into the single super admin actor).
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext?.User?.IsInRole(Roles.SuperAdmin) != true)
                throw new InvalidOperationException("You are not allowed to create users.");

            if (await _userManager.FindByEmailAsync(request.Email) != null)
                throw new InvalidOperationException($"A user with email '{request.Email}' already exists.");

            // Every creatable account belongs to exactly one school (until #46
            // deletes the School tier); the super admin seat itself is seeded only.
            if (request.SchoolId is not > 0)
                throw new InvalidOperationException("SchoolId is required for this role.");
            if (!await _dbContext.Schools.AnyAsync(s => s.SchoolId == request.SchoolId))
                throw new InvalidOperationException($"School '{request.SchoolId}' does not exist.");
            int? schoolId = request.SchoolId;

            // Department admins must be attached to one department of their school, and
            // a department has exactly one admin.
            int? departmentId = null;
            if (normalizedRole == Roles.DepartmentAdmin)
            {
                if (request.DepartmentId is not > 0)
                    throw new InvalidOperationException("DepartmentId is required for a department admin.");
                var department = await _dbContext.Departments
                    .FirstOrDefaultAsync(d => d.DepartmentId == request.DepartmentId);
                if (department == null)
                    throw new InvalidOperationException($"Department '{request.DepartmentId}' does not exist.");
                if (department.SchoolId != schoolId)
                    throw new InvalidOperationException("The department does not belong to the chosen school.");
                if (await HasDepartmentAdminAsync(department.DepartmentId))
                    throw new InvalidOperationException("This department already has an admin.");
                departmentId = department.DepartmentId;
            }

            var user = new User
            {
                UserName = request.Email,
                Email = request.Email,
                EmailConfirmed = true,
                IsActive = 1,
                SchoolId = schoolId,
                DepartmentId = departmentId,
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

            // The super admin seat is fixed: one seeded account, never created or assigned.
            if (normalizedRole == Roles.SuperAdmin)
                throw new InvalidOperationException("The super admin seat is fixed and cannot be assigned.");

            // Only a super admin may assign roles.
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext?.User?.IsInRole(Roles.SuperAdmin) != true)
                throw new InvalidOperationException("You are not allowed to assign roles.");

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

            // The super admin seat is fixed and never removable.
            if (normalizedRole == Roles.SuperAdmin)
                throw new InvalidOperationException("The super admin seat is fixed and cannot be removed.");

            var result = await _userManager.RemoveFromRoleAsync(user, normalizedRole);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Failed to remove role: {string.Join("; ", result.Errors.Select(e => e.Description))}");
            }

            return await ToResponseAsync(user);
        }

        /// <summary>
        /// A super admin deactivates/reactivates accounts. A school-bound super admin is
        /// limited to their own school (interim, until #46); the seeded super admin,
        /// bound to no school, may act on any account. Never themselves, never a super
        /// admin account. Role changes are not part of this.
        /// </summary>
        public async Task<UserResponse?> SetActiveAsync(int userId, int active)
        {
            var callerId = GetCurrentUserId()
                ?? throw new InvalidOperationException("You are not authenticated.");
            var caller = await _userManager.FindByIdAsync(callerId.ToString())
                ?? throw new InvalidOperationException("You are not authenticated.");

            var target = await _userManager.FindByIdAsync(userId.ToString());
            if (target == null) return null;

            if (target.Id == caller.Id)
                throw new InvalidOperationException("You cannot change your own account status.");
            if (await _userManager.IsInRoleAsync(target, Roles.SuperAdmin))
                throw new InvalidOperationException("A super admin account cannot be deactivated.");
            if (caller.SchoolId != null && target.SchoolId != caller.SchoolId)
                throw new InvalidOperationException("This account belongs to another school.");

            target.IsActive = active;
            target.UpdatedAt = DateTime.UtcNow;
            var result = await _userManager.UpdateAsync(target);
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Failed to update the account: {string.Join("; ", result.Errors.Select(e => e.Description))}");

            return await ToResponseAsync(target);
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
                Role = roles.FirstOrDefault(),
                SchoolId = user.SchoolId,
                DepartmentId = user.DepartmentId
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

        private async Task<bool> HasDepartmentAdminAsync(int departmentId)
        {
            var admins = await _userManager.GetUsersInRoleAsync(Roles.DepartmentAdmin);
            return admins.Any(u => u.DepartmentId == departmentId);
        }

        private static string NormalizeRole(string role)
        {
            return role.Trim().ToLowerInvariant();
        }
    }
}

