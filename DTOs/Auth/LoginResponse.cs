namespace SeamsApp.DTOs.Auth
{
    public class LoginResponse
    {
        public int UserId { get; set; }
        public string Email { get; set; } = string.Empty;

        /// <summary>The user's single application role, or empty when unassigned.</summary>
        public string Role { get; set; } = string.Empty;

        /// <summary>
        /// Short-lived bearer access token for the signed-in account. Populated by
        /// sign-in only; current-user lookup leaves it null.
        /// </summary>
        public string? AccessToken { get; set; }

        /// <summary>UTC instant at which <see cref="AccessToken"/> expires.</summary>
        public DateTime? ExpiresAt { get; set; }
    }
}
