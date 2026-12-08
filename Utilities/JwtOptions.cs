using System.Text;

namespace SeamsApp.Utilities
{
    /// <summary>
    /// Bearer access-token settings, read from the existing <c>Jwt</c> configuration
    /// section. Loaded once at startup so a missing or too-short signing key fails
    /// fast instead of letting the API issue forgeable tokens.
    /// </summary>
    public sealed class JwtOptions
    {
        public const string SectionName = "Jwt";

        /// <summary>HMAC-SHA256 needs a key of at least 32 bytes (256 bits).</summary>
        public const int MinimumKeyBytes = 32;

        public const int DefaultAccessTokenMinutes = 15;
        public const int DefaultRefreshTokenDays = 7;
        public const int DefaultRefreshTokenMaxDays = 30;

        public string Issuer { get; init; } = string.Empty;
        public string Audience { get; init; } = string.Empty;
        public string Key { get; init; } = string.Empty;

        /// <summary>Access-token lifetime in minutes; defaults to 15.</summary>
        public int AccessTokenMinutes { get; init; } = DefaultAccessTokenMinutes;

        public TimeSpan AccessTokenLifetime => TimeSpan.FromMinutes(AccessTokenMinutes);

        /// <summary>Refresh-token idle limit in days, counted from last use; defaults to 7.</summary>
        public int RefreshTokenDays { get; init; } = DefaultRefreshTokenDays;

        /// <summary>Refresh-token hard limit in days, counted from sign-in; defaults to 30.</summary>
        public int RefreshTokenMaxDays { get; init; } = DefaultRefreshTokenMaxDays;

        public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(RefreshTokenDays);

        public TimeSpan RefreshTokenMaxLifetime => TimeSpan.FromDays(RefreshTokenMaxDays);

        /// <summary>
        /// Reads the <c>Jwt</c> section and validates it. Throws
        /// <see cref="InvalidOperationException"/> when issuer, audience, or a
        /// key of at least <see cref="MinimumKeyBytes"/> bytes is absent.
        /// </summary>
        public static JwtOptions Load(IConfiguration configuration)
        {
            var section = configuration.GetSection(SectionName);
            var options = new JwtOptions
            {
                Issuer = section["Issuer"]?.Trim() ?? string.Empty,
                Audience = section["Audience"]?.Trim() ?? string.Empty,
                Key = section["Key"] ?? string.Empty,
                AccessTokenMinutes = int.TryParse(section["AccessTokenMinutes"], out var minutes) && minutes > 0
                    ? minutes
                    : DefaultAccessTokenMinutes,
                RefreshTokenDays = ReadPositiveDays(section, "RefreshTokenDays", DefaultRefreshTokenDays),
                RefreshTokenMaxDays = ReadPositiveDays(section, "RefreshTokenMaxDays", DefaultRefreshTokenMaxDays)
            };

            if (string.IsNullOrWhiteSpace(options.Issuer))
                throw new InvalidOperationException("Jwt:Issuer is required for bearer access tokens.");

            if (string.IsNullOrWhiteSpace(options.Audience))
                throw new InvalidOperationException("Jwt:Audience is required for bearer access tokens.");

            if (Encoding.UTF8.GetByteCount(options.Key) < MinimumKeyBytes)
            {
                throw new InvalidOperationException(
                    $"Jwt:Key is required and must be at least {MinimumKeyBytes} bytes for HMAC-SHA256.");
            }

            if (options.RefreshTokenDays > options.RefreshTokenMaxDays)
            {
                throw new InvalidOperationException(
                    "Jwt:RefreshTokenDays cannot exceed Jwt:RefreshTokenMaxDays.");
            }

            return options;
        }

        private static int ReadPositiveDays(IConfigurationSection section, string key, int defaultValue)
        {
            var raw = section[key];
            if (string.IsNullOrWhiteSpace(raw))
                return defaultValue;

            if (!int.TryParse(raw, out var days) || days <= 0)
                throw new InvalidOperationException($"Jwt:{key} must be a positive whole number of days.");

            return days;
        }
    }
}
