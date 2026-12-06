using Microsoft.AspNetCore.Identity;
using SeamsApp.Utilities;

namespace SeamsApp.Seeders
{
    /// <summary>
    /// Seeds the application roles. Idempotent: existing roles are left untouched.
    /// Both the canonical names (school_admin, department_admin) and the legacy
    /// names (headmaster, president) are seeded during the expand phase so either
    /// vocabulary keeps working until the contract step removes the legacy ones.
    /// </summary>
    public static class RoleSeeder
    {
        public static async Task SeedAsync(IServiceProvider services)
        {
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole<int>>>();

            foreach (var role in new[] { Roles.Ceo, Roles.SchoolAdmin, Roles.DepartmentAdmin, Roles.Headmaster, Roles.President, Roles.Officer, Roles.Student })
            {
                if (await roleManager.RoleExistsAsync(role))
                    continue;

                var result = await roleManager.CreateAsync(new IdentityRole<int>(role));
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to seed role '{role}': {string.Join("; ", result.Errors.Select(e => e.Description))}");
                }
            }
        }
    }
}

