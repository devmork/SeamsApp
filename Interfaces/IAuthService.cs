using SeamsApp.DTOs.Auth;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IAuthService
    {
        /// <summary>
        /// Verifies credentials (inactive and locked-out accounts included) and, on
        /// success, returns the user details plus a short-lived bearer access token
        /// and a refresh token. Returns null for any credential failure so callers can
        /// answer with one generic 401.
        /// </summary>
        Task<LoginResponse?> LoginAsync(string email, string password);

        /// <summary>
        /// Rotates a refresh token: revokes it and returns the account's current role
        /// with a fresh access token and refresh token. Returns null, and revokes
        /// nothing, for unknown, expired, or revoked tokens. A token whose account is
        /// inactive or deleted is revoked.
        /// </summary>
        Task<LoginResponse?> RefreshAsync(string refreshToken);

        /// <summary>Stateless sign-out: the client discards its access token.</summary>
        Task LogoutAsync();

        Task<LoginResponse?> GetCurrentUserAsync(int userId);
    }
}
