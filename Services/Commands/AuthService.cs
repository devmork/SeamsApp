using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.Auth;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class AuthService : IAuthService
    {
        private readonly UserManager<User> _userManager;
        private readonly SignInManager<User> _signInManager;
        private readonly SeamsDbContext _dbContext;

        public AuthService(UserManager<User> userManager, SignInManager<User> signInManager, SeamsDbContext dbContext)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _dbContext = dbContext;
        }

        public async Task<LoginResponse> LoginAsync(string email, string password)
        {
            var user = await _userManager.FindByEmailAsync(email)
                ?? throw new UnauthorizedAccessException("Invalid email or password.");

            if (user.IsActive != 1)
                throw new UnauthorizedAccessException("This account is inactive.");

            // The super admin always keeps access; every other account is bound to a school
            // whose structural switch and subscription status gate login. (The school gates
            // themselves are deleted with the School tier in ticket #46.)
            var roles = await _userManager.GetRolesAsync(user);
            if (!roles.Contains(Roles.SuperAdmin, StringComparer.OrdinalIgnoreCase))
            {
                if (user.SchoolId == null)
                    throw new UnauthorizedAccessException("This account is not assigned to a school.");

                var school = await _dbContext.Schools
                    .Include(s => s.Subscription)
                    .FirstOrDefaultAsync(s => s.SchoolId == user.SchoolId.Value);
                if (school == null)
                    throw new UnauthorizedAccessException("This account's school no longer exists.");
                if (school.Active != 1)
                    throw new UnauthorizedAccessException("This school is closed.");
                if (string.Equals(school.Subscription?.Status, SubscriptionStatuses.Suspended,
                        StringComparison.OrdinalIgnoreCase))
                    throw new UnauthorizedAccessException("This school's subscription is suspended.");
            }

            var result = await _signInManager.PasswordSignInAsync(
                user,
                password,
                isPersistent: true,
                lockoutOnFailure: true);

            if (!result.Succeeded)
                throw new UnauthorizedAccessException("Invalid email or password.");

            return await BuildResponseAsync(user);
        }

        public async Task LogoutAsync()
        {
            await _signInManager.SignOutAsync();
        }

        public async Task<LoginResponse?> GetCurrentUserAsync(int userId)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            return user == null ? null : await BuildResponseAsync(user);
        }

        private async Task<LoginResponse> BuildResponseAsync(User user)
        {
            var roles = await _userManager.GetRolesAsync(user);

            return new LoginResponse
            {
                UserId = user.Id,
                Email = user.Email ?? string.Empty,
                Role = roles.FirstOrDefault() ?? string.Empty
            };
        }
    }
}

