using SeamsApp.DTOs.Auth;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IAuthService
    {
        /// <summary>
        /// Verifies credentials (inactive and locked-out accounts included) and, on
        /// success, returns the user details plus a short-lived bearer access token.
        /// Returns null for any credential failure so callers can answer with one
        /// generic 401. There is no refresh flow: expiry means signing in again.
        /// </summary>
        Task<LoginResponse?> LoginAsync(string email, string password);

        /// <summary>Stateless sign-out: the client discards its access token.</summary>
        Task LogoutAsync();

        Task<LoginResponse?> GetCurrentUserAsync(int userId);
    }
}
