using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace SeamsApp.Utilities
{
    /// <summary>Generates opaque refresh tokens and the SHA-256 hashes stored in their place.</summary>
    public static class RefreshTokenUtility
    {
        public static string Generate() =>
            WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        public static string Hash(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }
}
