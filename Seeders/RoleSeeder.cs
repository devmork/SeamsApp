using Microsoft.AspNetCore.Identity;
using SeamsApp.Utilities;

namespace SeamsApp.Seeders
{
    /// <summary>
    /// Seeds the five application roles. Idempotent: existing roles are left untouched.
    /// </summary>
    public static class RoleSeeder
    {
        public static async Task SeedAsync(IServiceProvider services)
        {
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole<int>>>();

            foreach (var role in new[] { Roles.Ceo, Roles.SchoolAdmin, Roles.DepartmentAdmin, Roles.Officer, Roles.Student })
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

