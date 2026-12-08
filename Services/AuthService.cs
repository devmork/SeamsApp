using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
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
        private readonly SeamsDbContext _dbContext;
        private readonly JwtOptions _jwtOptions;
        private static readonly TimeSpan RotationGracePeriod = TimeSpan.FromSeconds(30);

        public AuthService(
            UserManager<User> userManager,
            SignInManager<User> signInManager,
            IAccessTokenService accessTokenService,
            SeamsDbContext dbContext,
            JwtOptions jwtOptions)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _accessTokenService = accessTokenService;
            _dbContext = dbContext;
            _jwtOptions = jwtOptions;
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

            var now = DateTime.UtcNow;
            return await IssueSessionAsync(user, response, now, now.Add(_jwtOptions.RefreshTokenMaxLifetime));
        }

        public async Task<LoginResponse?> RefreshAsync(string refreshToken)
        {
            var now = DateTime.UtcNow;
            var hash = RefreshTokenUtility.Hash(refreshToken);
            var stored = await _dbContext.RefreshTokens.AsNoTracking()
                .SingleOrDefaultAsync(t => t.TokenHash == hash);

            if (stored is null)
                return null;

            if (stored.SlidingExpiresAt <= now || stored.AbsoluteExpiresAt <= now)
                return null;

            if (stored.RevokedAt is not null)
            {
                if (stored.RevokeReason == RefreshTokenRevokeReasons.Rotated
                    && now - stored.RevokedAt.Value > RotationGracePeriod)
                {
                    await RevokeAllForUserAsync(stored.UserId, now, RefreshTokenRevokeReasons.ReuseDetected);
                }
                return null;
            }

            var user = await _userManager.FindByIdAsync(stored.UserId.ToString());
            if (user is null || user.IsActive != 1)
            {
                await RevokeAsync(stored.Id, now, RefreshTokenRevokeReasons.AccountRevoked);
                return null;
            }

            var response = await BuildResponseAsync(user);
            if (response is null)
                return null;

            await using var transaction = await _dbContext.Database.BeginTransactionAsync();
            if (await RevokeAsync(stored.Id, now, RefreshTokenRevokeReasons.Rotated) == 0)
                return null;

            var session = await IssueSessionAsync(
                user,
                response,
                now,
                DateTime.SpecifyKind(stored.AbsoluteExpiresAt, DateTimeKind.Utc));
            await transaction.CommitAsync();
            return session;
        }

        public async Task LogoutAsync(int userId, string refreshToken)
        {
            var now = DateTime.UtcNow;
            var hash = RefreshTokenUtility.Hash(refreshToken);
            await _dbContext.RefreshTokens
                .Where(t => t.TokenHash == hash && t.UserId == userId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.RevokeReason, RefreshTokenRevokeReasons.LoggedOut));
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

        private async Task<LoginResponse> IssueSessionAsync(
            User user,
            LoginResponse response,
            DateTime now,
            DateTime absoluteExpiresAt)
        {
            var access = _accessTokenService.Create(user.Id, response.Email, response.Role);

            var refreshToken = RefreshTokenUtility.Generate();
            var slidingExpiresAt = now.Add(_jwtOptions.RefreshTokenLifetime);
            _dbContext.RefreshTokens.Add(new RefreshToken
            {
                UserId = user.Id,
                TokenHash = RefreshTokenUtility.Hash(refreshToken),
                LastUsedAt = now,
                SlidingExpiresAt = slidingExpiresAt < absoluteExpiresAt ? slidingExpiresAt : absoluteExpiresAt,
                AbsoluteExpiresAt = absoluteExpiresAt
            });
            await _dbContext.SaveChangesAsync();

            response.AccessToken = access.Token;
            response.ExpiresAt = access.ExpiresAt;
            response.RefreshToken = refreshToken;
            response.RefreshTokenExpiresAt = absoluteExpiresAt;
            return response;
        }

        private Task<int> RevokeAsync(int refreshTokenId, DateTime now, string reason) =>
            _dbContext.RefreshTokens
                .Where(t => t.Id == refreshTokenId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.RevokeReason, reason));

        private Task<int> RevokeAllForUserAsync(int userId, DateTime now, string reason) =>
            _dbContext.RefreshTokens
                .Where(t => t.UserId == userId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.RevokedAt, now)
                    .SetProperty(t => t.RevokeReason, reason));
    }
}
