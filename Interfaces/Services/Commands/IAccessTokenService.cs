namespace SeamsApp.Interfaces.Services.Commands
{
    /// <summary>An issued bearer access token and the UTC instant it expires.</summary>
    public sealed record AccessToken(string Token, DateTime ExpiresAt);

    /// <summary>Issues short-lived bearer access tokens for signed-in accounts.</summary>
    public interface IAccessTokenService
    {
        /// <summary>
        /// Signs a new access token for the account. The token carries the short
        /// standard claims (<c>sub</c>, <c>email</c>, <c>role</c>, <c>jti</c>) and is
        /// mapped back to the claim types the API already authorizes against.
        /// </summary>
        AccessToken Create(int userId, string email, string role);
    }
}
