using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SeamsApp.DTOs.User;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    /// <summary>
    /// Account administration for the super admin: list/view accounts, assign or
    /// remove roles on ordinary accounts, and deactivate/reactivate accounts.
    ///
    /// There is deliberately no generic account-creation method here: every role
    /// has exactly one creation door (the seeded super admin, department
    /// registration for department admins, officer invitation, and approved
    /// student applications), so no request through this service can mint a
    /// Student, Department Admin, Department Officer, or Super Admin account.
    /// </summary>
    public class UserService : IUserService
    {
        private readonly UserManager<User> _userManager;
        private readonly RoleManager<IdentityRole<int>> _roleManager;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public UserService(
            UserManager<User> userManager,
            RoleManager<IdentityRole<int>> roleManager,
            IHttpContextAccessor httpContextAccessor)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _httpContextAccessor = httpContextAccessor;
        }

        public async Task<IEnumerable<UserResponse>> GetAllUsersAsync()
        {
            var users = await _userManager.Users
                .OrderBy(u => u.Email).ToListAsync();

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

            // The seeded seat itself can never be reshaped through this endpoint:
            // replacing its role would silently strip the super admin seat.
            if (await _userManager.IsInRoleAsync(user, Roles.SuperAdmin))
                throw new InvalidOperationException("The super admin seat is fixed and cannot be changed.");

            var currentRoles = await _userManager.GetRolesAsync(user);
            if (currentRoles.Count != 1
                || !string.Equals(currentRoles[0], normalizedRole, StringComparison.OrdinalIgnoreCase))
            {
                // No cross-seat conversion: assigning a different role would mint
                // that seat outside its single creation door (student → officer
                // promotion, officer → student demotion, conversion into a
                // department admin, or any assignment onto a role-less account
                // created by an earlier removal). Re-assigning the account's
                // current role is the only operation allowed here.
                throw new InvalidOperationException(
                    $"An account's role cannot be changed to '{normalizedRole}': each role is created only " +
                    "through its own door (approved student application, department registration, or " +
                    "department officer invitation), and the super admin seat is seeded only.");
            }

            // Single-role app: assigning the current role replaces any role the
            // user already has, leaving exactly one role.
            await IdentityRoleUtility.ReplaceRoleAsync(_userManager, user, normalizedRole);

            return await ToResponseAsync(user);
        }

        public async Task<UserResponse?> RemoveRoleAsync(int userId, string role)
        {
            var normalizedRole = NormalizeRole(role);

            // Only a super admin may remove roles.
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext?.User?.IsInRole(Roles.SuperAdmin) != true)
                throw new InvalidOperationException("You are not allowed to remove roles.");

            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null) return null;

            // The super admin seat is fixed and never removable — not even by
            // naming the seat's own role against the seeded account.
            if (await _userManager.IsInRoleAsync(user, Roles.SuperAdmin))
                throw new InvalidOperationException("The super admin seat is fixed and cannot be removed.");

            if (!await _userManager.IsInRoleAsync(user, normalizedRole))
                return await ToResponseAsync(user);

            var result = await _userManager.RemoveFromRoleAsync(user, normalizedRole);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Failed to remove role: {string.Join("; ", result.Errors.Select(e => e.Description))}");
            }

            return await ToResponseAsync(user);
        }

        /// <summary>
        /// A super admin deactivates/reactivates any account. Never themselves,
        /// never a super admin account. Department admins deactivate nobody.
        /// Role changes are not part of this.
        /// </summary>
        public async Task<UserResponse?> SetActiveAsync(int userId, int active)
        {
            var callerId = GetCurrentUserId()
                ?? throw new InvalidOperationException("You are not authenticated.");
            var caller = await _userManager.FindByIdAsync(callerId.ToString())
                ?? throw new InvalidOperationException("You are not authenticated.");

            // Only a super admin may change account status (the controller also
            // guards the route; this keeps the rule at the service seam too).
            if (!await _userManager.IsInRoleAsync(caller, Roles.SuperAdmin))
                throw new InvalidOperationException("You are not allowed to change account status.");

            var target = await _userManager.FindByIdAsync(userId.ToString());
            if (target == null) return null;

            if (target.Id == caller.Id)
                throw new InvalidOperationException(active == 0
                    ? "You cannot deactivate your own account."
                    : "You cannot reactivate your own account.");
            if (await _userManager.IsInRoleAsync(target, Roles.SuperAdmin))
                throw new InvalidOperationException("A super admin account cannot be deactivated.");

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

        private static string NormalizeRole(string role)
        {
            return role.Trim().ToLowerInvariant();
        }
    }
}
