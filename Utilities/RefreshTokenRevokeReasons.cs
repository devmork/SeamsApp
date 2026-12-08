namespace SeamsApp.Utilities
{
    /// <summary>Why a refresh token was revoked. Stored in RefreshToken.RevokeReason.</summary>
    public static class RefreshTokenRevokeReasons
    {
        public const string Rotated = "rotated";
        public const string AccountRevoked = "account_revoked";
    }
}
