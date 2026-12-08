using Microsoft.AspNetCore.Identity;
using SeamsApp.Models;

namespace SeamsApp.Utilities
{
    /// <summary>
    /// Helpers for the app's single-role-per-user rule. Identity stores roles in a
    /// many-to-many table, but SEAMS assigns exactly one role per account, so every
    /// role change goes through <see cref="ReplaceRoleAsync"/> (or a plain add for
    /// brand-new accounts that have no role yet).
    /// </summary>
    public static class IdentityRoleUtility
    {
        /// <summary>
        /// Returns the only canonical application role in a role assignment, if
        /// the assignment satisfies the single-role account invariant.
        /// </summary>
        public static bool TryGetCanonicalRole(
            IEnumerable<string> roles,
            out string role)
        {
            var roleList = roles.ToList();
            role = roleList.Count == 1 ? roleList[0] : string.Empty;
            return role is Roles.SuperAdmin
                or Roles.DepartmentAdmin
                or Roles.DepartmentOfficer
                or Roles.Student;
        }

        /// <summary>
        /// Makes <paramref name="role"/> the user's only role, removing any others first.
        /// </summary>
        public static async Task ReplaceRoleAsync(UserManager<User> userManager, User user, string role)
        {
            var currentRoles = await userManager.GetRolesAsync(user);

            var toRemove = currentRoles
                .Where(r => !string.Equals(r, role, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (toRemove.Count > 0)
            {
                var removeResult = await userManager.RemoveFromRolesAsync(user, toRemove);
                if (!removeResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to replace role: {string.Join("; ", removeResult.Errors.Select(e => e.Description))}");
                }
            }

            if (currentRoles.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase)))
                return;

            var addResult = await userManager.AddToRoleAsync(user, role);
            if (!addResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Failed to assign role: {string.Join("; ", addResult.Errors.Select(e => e.Description))}");
            }
        }
    }
}

