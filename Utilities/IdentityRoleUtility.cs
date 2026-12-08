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
            if (roleList.Count != 1)
            {
                role = string.Empty;
                return false;
            }

            return TryGetCanonicalRole(roleList[0], out role);
        }

        /// <summary>
        /// Normalizes a requested role and accepts only one of the four
        /// canonical application roles.
        /// </summary>
        public static bool TryGetCanonicalRole(string? candidate, out string role)
        {
            role = candidate?.Trim().ToLowerInvariant() switch
            {
                Roles.SuperAdmin => Roles.SuperAdmin,
                Roles.DepartmentAdmin => Roles.DepartmentAdmin,
                Roles.DepartmentOfficer => Roles.DepartmentOfficer,
                Roles.Student => Roles.Student,
                _ => string.Empty
            };

            return role.Length > 0;
        }

        /// <summary>
        /// Makes <paramref name="role"/> the user's only role, removing any others first.
        /// </summary>
        public static async Task ReplaceRoleAsync(UserManager<User> userManager, User user, string role)
        {
            if (!TryGetCanonicalRole(role, out var canonicalRole))
                throw new InvalidOperationException(
                    $"Role '{role}' is not a canonical application role.");

            var currentRoles = await userManager.GetRolesAsync(user);

            var toRemove = currentRoles
                .Where(r => !string.Equals(r, canonicalRole, StringComparison.OrdinalIgnoreCase))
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

            if (currentRoles.Any(r => string.Equals(r, canonicalRole, StringComparison.OrdinalIgnoreCase)))
                return;

            var addResult = await userManager.AddToRoleAsync(user, canonicalRole);
            if (!addResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Failed to assign role: {string.Join("; ", addResult.Errors.Select(e => e.Description))}");
            }
        }
    }
}

