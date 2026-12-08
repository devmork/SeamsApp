using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    /// <summary>Issues short-lived HS256 bearer access tokens for signed-in accounts.</summary>
    public class AccessTokenService : IAccessTokenService
    {
        private static readonly JsonWebTokenHandler TokenHandler = new();

        private readonly JwtOptions _options;
        private readonly SigningCredentials _credentials;

        public AccessTokenService(JwtOptions options)
        {
            _options = options;
            _credentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key)),
                SecurityAlgorithms.HmacSha256);
        }

        public AccessToken Create(int userId, string email, string role)
        {
            var issuedAt = DateTime.UtcNow;
            var expiresAt = issuedAt.Add(_options.AccessTokenLifetime);

            var descriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(new[]
                {
                    new Claim(JwtRegisteredClaimNames.Sub, userId.ToString(CultureInfo.InvariantCulture)),
                    new Claim(JwtRegisteredClaimNames.Email, email),
                    new Claim("role", role),
                    new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
                }),
                Issuer = _options.Issuer,
                Audience = _options.Audience,
                IssuedAt = issuedAt,
                NotBefore = issuedAt,
                Expires = expiresAt,
                SigningCredentials = _credentials
            };

            return new AccessToken(TokenHandler.CreateToken(descriptor), expiresAt);
        }
    }
}
