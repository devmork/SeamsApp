using Microsoft.AspNetCore.Identity;
using SeamsApp.DTOs.Auth;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;

namespace SeamsApp.Services.Commands
{
    public class AuthService : IAuthService
    {
        private readonly UserManager<User> _userManager;
        private readonly SignInManager<User> _signInManager;
        private readonly IAccessTokenService _accessTokenService;

        public AuthService(
            UserManager<User> userManager,
            SignInManager<User> signInManager,
            IAccessTokenService accessTokenService)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _accessTokenService = accessTokenService;
        }

        public async Task<LoginResponse> LoginAsync(string email, string password)
        {
            var user = await _userManager.FindByEmailAsync(email)
                ?? throw new UnauthorizedAccessException("Invalid email or password.");

            if (user.IsActive != 1)
                throw new UnauthorizedAccessException("This account is inactive.");

            var result = await _signInManager.PasswordSignInAsync(
                user,
                password,
                isPersistent: true,
                lockoutOnFailure: true);

            if (!result.Succeeded)
                throw new UnauthorizedAccessException("Invalid email or password.");

            var response = await BuildResponseAsync(user);
            var token = _accessTokenService.Create(user.Id, response.Email, response.Role);
            response.AccessToken = token.Token;
            response.ExpiresAt = token.ExpiresAt;
            return response;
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

