using Microsoft.AspNetCore.Identity;
using SeamsApp.DTOs.Auth;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services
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

        public async Task<LoginResponse?> LoginAsync(string email, string password)
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
                return null;

            // Inactive-account pre-check: deactivated accounts never get a token,
            // whatever password they present.
            if (user.IsActive != 1)
                return null;

            // Check-only verification (no cookie session is issued) with lockout
            // preserved: failed attempts still count toward lockout.
            var result = await _signInManager.CheckPasswordSignInAsync(
                user,
                password,
                lockoutOnFailure: true);

            if (!result.Succeeded)
                return null;

            var response = await BuildResponseAsync(user);
            if (response is null)
                return null;

            var token = _accessTokenService.Create(user.Id, response.Email, response.Role);
            response.AccessToken = token.Token;
            response.ExpiresAt = token.ExpiresAt;
            return response;
        }

        public Task LogoutAsync()
        {
            // Bearer auth is stateless: there is no server session to revoke.
            // The client discards its access token; an already-issued token simply
            // expires at the end of its short lifetime.
            return Task.CompletedTask;
        }

        public async Task<LoginResponse?> GetCurrentUserAsync(int userId)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            return user == null ? null : await BuildResponseAsync(user);
        }

        private async Task<LoginResponse?> BuildResponseAsync(User user)
        {
            var roles = await _userManager.GetRolesAsync(user);
            if (!IdentityRoleUtility.TryGetCanonicalRole(roles, out var role))
                return null;

            return new LoginResponse
            {
                UserId = user.Id,
                Email = user.Email ?? string.Empty,
                Role = role
            };
        }
    }
}
