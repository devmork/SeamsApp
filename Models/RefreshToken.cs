namespace SeamsApp.Models
{
    /// <summary>
    /// A stored refresh token. Only the SHA-256 hash of the token is kept; the
    /// plaintext is returned once by sign-in or refresh and never stored.
    /// </summary>
    public class RefreshToken
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string TokenHash { get; set; } = string.Empty;
        public DateTime LastUsedAt { get; set; }

        /// <summary>Idle limit: 7 days from last use by default, never past <see cref="AbsoluteExpiresAt"/>.</summary>
        public DateTime SlidingExpiresAt { get; set; }

        /// <summary>Hard limit: 30 days from sign-in by default. Carried unchanged across rotations.</summary>
        public DateTime AbsoluteExpiresAt { get; set; }

        public DateTime? RevokedAt { get; set; }
        public string? RevokeReason { get; set; }
    }
}
