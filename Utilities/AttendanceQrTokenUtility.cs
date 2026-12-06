using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace SeamsApp.Utilities
{
    /// <summary>
    /// Builds and validates the short-lived, signed tokens embedded in session QR codes.
    /// Tokens are stateless: they encode the attendance session and a time bucket, and are
    /// authenticated with HMAC-SHA256. A token stays valid for its own bucket plus the
    /// previous one, which tolerates the rotation boundary and minor clock skew.
    /// </summary>
    public static class AttendanceQrTokenUtility
    {
        public const int DefaultRotationSeconds = 15;

        public static string CreateToken(int attendanceId, string secret, int rotationSeconds)
        {
            var bucket = GetCurrentBucket(rotationSeconds);
            var payload = $"{attendanceId}.{bucket}";
            return $"{payload}.{Sign(payload, secret)}";
        }

        public static bool TryValidateToken(string token, string secret, int rotationSeconds, out int attendanceId)
        {
            attendanceId = 0;

            if (string.IsNullOrWhiteSpace(token))
                return false;

            var parts = token.Split('.');
            if (parts.Length != 3)
                return false;

            if (!int.TryParse(parts[0], out attendanceId) || attendanceId <= 0)
                return false;

            if (!long.TryParse(parts[1], out var bucket))
                return false;

            var payload = $"{parts[0]}.{parts[1]}";
            var expectedSignature = Sign(payload, secret);

            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(expectedSignature),
                    Encoding.ASCII.GetBytes(parts[2])))
            {
                return false;
            }

            var currentBucket = GetCurrentBucket(rotationSeconds);
            return bucket == currentBucket || bucket == currentBucket - 1;
        }

        public static DateTime GetExpiryUtc(int rotationSeconds)
        {
            var bucket = GetCurrentBucket(rotationSeconds);
            return DateTimeOffset.FromUnixTimeSeconds((bucket + 1) * rotationSeconds).UtcDateTime;
        }

        public static long GetCurrentBucket(int rotationSeconds)
        {
            var seconds = rotationSeconds > 0 ? rotationSeconds : DefaultRotationSeconds;
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() / seconds;
        }

        private static string Sign(string payload, string secret)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
            return WebEncoders.Base64UrlEncode(hash);
        }
    }
}

