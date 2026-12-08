using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Access-token-only bearer auth: sign-in issues a short-lived JWT (there is no
/// refresh token, so expiry means signing in again), protected endpoints accept
/// it, cookies authenticate nothing, and role doors behave exactly as they did
/// under cookie authentication. All assertions are made over real HTTP against
/// the real sign-in endpoint.
/// </summary>
public class BearerTokenTests
{
    [Fact]
    public async Task Sign_in_returns_an_access_token_and_its_expiry()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = app.CreateSession();
        var before = DateTimeOffset.UtcNow;

        var response = await session.LoginAsync(
            SeamsWebApplicationFactory.SuperAdminEmail,
            SeamsWebApplicationFactory.SuperAdminPassword);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var token = body.GetProperty("accessToken").GetString();
        var expiresAt = body.GetProperty("expiresAt").GetDateTimeOffset();

        // A JWT: three dot-separated segments.
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.Equal(3, token!.Split('.').Length);

        // Fifteen-minute lifetime by default, with a little clock tolerance.
        Assert.InRange(expiresAt, before.AddMinutes(14), DateTimeOffset.UtcNow.AddMinutes(16));

        // The existing response fields are untouched.
        Assert.Equal(SeamsWebApplicationFactory.SuperAdminEmail, body.GetProperty("email").GetString());
        Assert.Equal(Roles.SuperAdmin, body.GetProperty("role").GetString());

        // Access-token-only contract (owner decision): no refresh token is
        // issued in any field, and no auth cookie is set on sign-in.
        Assert.False(body.TryGetProperty("refreshToken", out _));
        var hasAuthCookie = response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(c => c.StartsWith("seams.auth=", StringComparison.OrdinalIgnoreCase));
        Assert.False(hasAuthCookie);
    }

    [Fact]
    public async Task Access_token_authenticates_the_current_user_endpoint()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = await app.LoginAsSuperAdminAsync();
        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));

        var me = await session.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(SeamsWebApplicationFactory.SuperAdminEmail, body.GetProperty("email").GetString());
        Assert.Equal(Roles.SuperAdmin, body.GetProperty("role").GetString());
    }

    [Fact]
    public async Task A_request_without_a_token_is_rejected()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var anonymous = app.CreateSession();

        var me = await anonymous.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task A_tampered_access_token_is_rejected()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var signedIn = await app.LoginAsSuperAdminAsync();
        var parts = signedIn.AccessToken!.Split('.');
        var signature = parts[2];
        var tamperedSignature = $"{(signature[0] == 'A' ? 'B' : 'A')}{signature[1..]}";

        var tampered = app.CreateSession();
        tampered.Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", $"{parts[0]}.{parts[1]}.{tamperedSignature}");

        var me = await tampered.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task An_expired_access_token_is_rejected()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = app.CreateSession();
        session.Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateExpiredToken());

        var me = await session.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Cookie_only_authentication_is_rejected()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = app.CreateSession();

        // The hard cutover deleted the cookie scheme: a request carrying only a
        // (legacy) seams.auth cookie, and no bearer token, authenticates nothing.
        session.Client.DefaultRequestHeaders.Add("Cookie", "seams.auth=legacy-cookie-value");
        var me = await session.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Logout_requires_a_bearer_token_and_returns_no_content()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = await app.LoginAsSuperAdminAsync();

        var logout = await session.Client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var anonymousLogout = await app.CreateSession().Client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousLogout.StatusCode);
    }

    [Fact]
    public async Task There_is_no_refresh_endpoint()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();

        // Owner decision: no refresh concept at all — no endpoint, no rotation.
        // An expired access token means signing in again.
        var refresh = await app.CreateSession().PostAsJsonAsync("/api/auth/refresh", new { });

        Assert.Equal(HttpStatusCode.NotFound, refresh.StatusCode);
    }

    private static string CreateExpiredToken()
    {
        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, "1"),
                new Claim(JwtRegisteredClaimNames.Email, SeamsWebApplicationFactory.SuperAdminEmail),
                new Claim("role", Roles.SuperAdmin),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
            }),
            Issuer = SeamsWebApplicationFactory.JwtIssuer,
            Audience = SeamsWebApplicationFactory.JwtAudience,
            IssuedAt = now.AddMinutes(-20),
            NotBefore = now.AddMinutes(-20),
            Expires = now.AddMinutes(-10),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SeamsWebApplicationFactory.JwtKey)),
                SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    [Fact]
    public async Task Role_doors_are_enforced_under_bearer_tokens()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var officer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);

        // The officer's own door (attendance viewing) stays open.
        var attendance = await officer.GetAsync("/api/attendance");
        Assert.Equal(HttpStatusCode.OK, attendance.StatusCode);

        // A Super-Admin-only door stays closed to the officer's role claim.
        var users = await officer.GetAsync("/api/user");
        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
    }

    [Theory]
    [InlineData("zero")]
    [InlineData("multiple")]
    [InlineData("unknown")]
    public async Task Invalid_database_role_state_rejects_bearer_authentication(string state)
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var account = await CreateInvalidRoleAccountAsync(app, state);
        var session = app.CreateSession();

        using (var scope = app.Services.CreateScope())
        {
            var tokenService = scope.ServiceProvider.GetRequiredService<IAccessTokenService>();
            var token = tokenService.Create(account.Id, account.Email, Roles.SuperAdmin);
            session.Client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", token.Token);
        }

        var me = await session.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Theory]
    [InlineData("zero")]
    [InlineData("multiple")]
    [InlineData("unknown")]
    public async Task Login_rejects_an_invalid_database_role_state(string state)
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var account = await CreateInvalidRoleAccountAsync(app, state);

        var response = await app.CreateSession().LoginAsync(account.Email, account.Password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<InvalidRoleAccount> CreateInvalidRoleAccountAsync(
        SeamsWebApplicationFactory app,
        string state)
    {
        using var scope = app.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<int>>>();
        var email = $"invalid-role-{state}-{Guid.NewGuid():N}@test.local";
        const string password = "Invalid-Role123!";
        var user = new User
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            IsActive = 1
        };
        var createResult = await userManager.CreateAsync(user, password);
        Assert.True(createResult.Succeeded);

        if (state == "multiple")
        {
            Assert.True((await userManager.AddToRoleAsync(user, Roles.Student)).Succeeded);
            Assert.True((await userManager.AddToRoleAsync(user, Roles.DepartmentOfficer)).Succeeded);
        }
        else if (state == "unknown")
        {
            const string unknownRole = "unknown_role";
            if (!await roleManager.RoleExistsAsync(unknownRole))
                Assert.True((await roleManager.CreateAsync(new IdentityRole<int>(unknownRole))).Succeeded);
            Assert.True((await userManager.AddToRoleAsync(user, unknownRole)).Succeeded);
        }

        return new InvalidRoleAccount(user.Id, email, password);
    }

    private sealed record InvalidRoleAccount(int Id, string Email, string Password);

    [Theory]
    [InlineData("too-short")]
    [InlineData("")]
    public void Startup_fails_when_the_signing_key_is_missing_or_too_short(string key)
    {
        using var app = new InvalidKeyFactory(key);

        var error = Assert.ThrowsAny<Exception>(() => _ = app.Server);

        Assert.Contains("Jwt:Key", error.ToString());
    }

    /// <summary>Overrides the suite's hermetic key so startup validation is observable.</summary>
    private sealed class InvalidKeyFactory(string key) : SeamsWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Jwt:Key", key);
        }
    }
}
