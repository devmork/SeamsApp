using Microsoft.AspNetCore.Identity;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Seeders
{
    public static class IdentitySeeder
    {
        public static async Task SeedAsync(IServiceProvider services)
        {
            var userManager = services.GetRequiredService<UserManager<User>>();
            var configuration = services.GetRequiredService<IConfiguration>();

            // Roles are seeded separately so they are easy to find and test.
            await RoleSeeder.SeedAsync(services);

            var email = configuration["Seed:superAdminEmail"] ?? "enoymarkden@gmail.com";
            // Must satisfy the Identity password policy in Program.cs
            // (8+ chars, upper, lower, digit, non-alphanumeric).
            var password = configuration["Seed:superAdminPassword"] ?? "mork_sEAms04";

            var user = await userManager.FindByEmailAsync(email);
            if (user == null)
            {
                user = new User
                {
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    IsActive = 1,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                var createResult = await userManager.CreateAsync(user, password);
                if (!createResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to seed super admin: {string.Join("; ", createResult.Errors.Select(e => e.Description))}");
                }
            }

            // Single-role app: the seeded super admin must not carry any other role.
            await IdentityRoleUtility.ReplaceRoleAsync(userManager, user, Roles.SuperAdmin);
        }
    }
}

