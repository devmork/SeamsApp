using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using SeamsApp.Data;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Refresh tokens over real HTTP: sign-in issues one, the anonymous refresh
/// endpoint rotates it, and expired, unknown, logged-out, or inactive-account
/// tokens fail without disturbing other sessions.
/// </summary>
public class RefreshTokenTests
{
    private const string RefreshPath = "/api/auth/refresh";
    private const string LogoutPath = "/api/auth/logout";

    [Fact]
    public async Task Sign_in_returns_a_refresh_token_and_its_absolute_expiry()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var before = DateTimeOffset.UtcNow;

        var response = await app.CreateSession().LoginAsync(
            SeamsWebApplicationFactory.SuperAdminEmail,
            SeamsWebApplicationFactory.SuperAdminPassword);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("refreshToken").GetString()));
        Assert.InRange(
            body.GetProperty("refreshTokenExpiresAt").GetDateTimeOffset(),
            before.AddDays(30).AddMinutes(-1),
            DateTimeOffset.UtcNow.AddDays(30).AddMinutes(1));
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_the_old_one_fails()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var signedIn = await app.LoginAsSuperAdminAsync();
        var original = signedIn.RefreshToken!;

        var rotated = await Refresh(app, original);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var replacement = (await rotated.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("refreshToken").GetString()!;
        Assert.NotEqual(original, replacement);

        var replay = await Refresh(app, original);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        var again = await Refresh(app, replacement);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task Replaying_a_rotated_token_within_the_grace_window_returns_401_and_revokes_nothing()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var first = await app.LoginAsSuperAdminAsync();
        var other = await app.LoginAsSuperAdminAsync();
        var replacement = await RefreshedTokenAsync(app, first.RefreshToken!);

        var replay = await Refresh(app, first.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        var replacementStillValid = await Refresh(app, replacement);
        Assert.Equal(HttpStatusCode.OK, replacementStillValid.StatusCode);
        var otherStillValid = await Refresh(app, other.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, otherStillValid.StatusCode);
    }

    [Fact]
    public async Task Replaying_a_rotated_token_after_the_grace_window_revokes_every_refresh_token_of_the_user()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var first = await app.LoginAsSuperAdminAsync();
        var other = await app.LoginAsSuperAdminAsync();
        var replacement = await RefreshedTokenAsync(app, first.RefreshToken!);
        await BackdateRevocationAsync(app, UserIdOf(first), "rotated", seconds: 31);

        var replay = await Refresh(app, first.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(app, replacement)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(app, other.RefreshToken!)).StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var active = await db.RefreshTokens.Where(t => t.UserId == UserIdOf(first) && t.RevokedAt == null).CountAsync();
        Assert.Equal(0, active);
        Assert.Equal("reuse_detected", await RevokeReasonOfAsync(db, other.RefreshToken!));
    }

    [Fact]
    public async Task Reuse_detection_does_not_touch_other_users_refresh_tokens()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var first = await app.LoginAsSuperAdminAsync();
        var officer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);
        await RefreshedTokenAsync(app, first.RefreshToken!);
        await BackdateRevocationAsync(app, UserIdOf(first), "rotated", seconds: 31);

        await Refresh(app, first.RefreshToken!);

        var officerStillValid = await Refresh(app, officer.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, officerStillValid.StatusCode);
    }

    [Fact]
    public async Task Refresh_returns_the_same_shape_as_sign_in_with_the_original_absolute_expiry()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = app.CreateSession();
        var login = await session.LoginAsync(
            SeamsWebApplicationFactory.SuperAdminEmail,
            SeamsWebApplicationFactory.SuperAdminPassword);
        var loginBody = await login.Content.ReadFromJsonAsync<JsonElement>();
        var before = DateTimeOffset.UtcNow;

        var refreshed = await Refresh(app, session.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var body = await refreshed.Content.ReadFromJsonAsync<JsonElement>();

        foreach (var name in new[] { "userId", "email", "role", "accessToken", "expiresAt", "refreshToken", "refreshTokenExpiresAt" })
            Assert.True(body.TryGetProperty(name, out _), name);

        Assert.Equal(loginBody.GetProperty("userId").GetInt32(), body.GetProperty("userId").GetInt32());
        Assert.Equal(SeamsWebApplicationFactory.SuperAdminEmail, body.GetProperty("email").GetString());
        Assert.Equal(Roles.SuperAdmin, body.GetProperty("role").GetString());
        Assert.InRange(body.GetProperty("expiresAt").GetDateTimeOffset(), before.AddMinutes(14), DateTimeOffset.UtcNow.AddMinutes(16));
        Assert.Equal(
            loginBody.GetProperty("refreshTokenExpiresAt").GetDateTimeOffset(),
            body.GetProperty("refreshTokenExpiresAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Refreshed_access_token_authenticates_the_current_user_endpoint()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var signedIn = await app.LoginAsSuperAdminAsync();

        var refreshed = await Refresh(app, signedIn.RefreshToken!);
        var accessToken = (await refreshed.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;

        var me = await WithAccessToken(app, accessToken).GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var meBody = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(SeamsWebApplicationFactory.SuperAdminEmail, meBody.GetProperty("email").GetString());
    }

    [Fact]
    public async Task Refresh_rereads_the_role_from_the_database()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var officer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);
        var userId = UserIdOf(officer);

        using (var scope = app.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(userId.ToString());
            await IdentityRoleUtility.ReplaceRoleAsync(userManager, user!, Roles.Student);
        }

        var refreshed = await Refresh(app, officer.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var body = await refreshed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Roles.Student, body.GetProperty("role").GetString());

        var claims = new JsonWebToken(body.GetProperty("accessToken").GetString()!).Claims;
        Assert.Equal(Roles.Student, claims.Single(c => c.Type == "role").Value);
    }

    [Fact]
    public async Task Unknown_refresh_token_returns_401_and_revokes_nothing()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var signedIn = await app.LoginAsSuperAdminAsync();

        var unknown = await Refresh(app, "not-a-refresh-token");
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);

        var stillValid = await Refresh(app, signedIn.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
    }

    [Fact]
    public async Task A_token_past_its_sliding_expiry_returns_401_and_revokes_nothing()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var idle = await app.LoginAsSuperAdminAsync();
        await ExpireRefreshTokensAsync(app, UserIdOf(idle), absolute: false);
        var live = await app.LoginAsSuperAdminAsync();

        var rejected = await Refresh(app, idle.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);

        var accepted = await Refresh(app, live.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task A_token_past_its_absolute_expiry_returns_401_and_revokes_nothing()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var old = await app.LoginAsSuperAdminAsync();
        await ExpireRefreshTokensAsync(app, UserIdOf(old), absolute: true);
        var live = await app.LoginAsSuperAdminAsync();

        var rejected = await Refresh(app, old.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);

        var accepted = await Refresh(app, live.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task A_logged_out_token_returns_401_and_revokes_nothing()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var loggedOut = await app.LoginAsSuperAdminAsync();
        var live = await app.LoginAsSuperAdminAsync();
        await Logout(loggedOut, loggedOut.RefreshToken!);

        var rejected = await Refresh(app, loggedOut.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);

        var accepted = await Refresh(app, live.RefreshToken!);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_callers_own_refresh_token_and_returns_no_content()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = await app.LoginAsSuperAdminAsync();
        var other = await app.LoginAsSuperAdminAsync();

        var logout = await Logout(session, session.RefreshToken!);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(app, session.RefreshToken!)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(app, other.RefreshToken!)).StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        Assert.Equal("logged_out", await RevokeReasonOfAsync(db, session.RefreshToken!));
    }

    [Fact]
    public async Task Logout_with_another_users_refresh_token_returns_no_content_and_changes_nothing()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var caller = await app.LoginAsSuperAdminAsync();
        var officer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);

        var logout = await Logout(caller, officer.RefreshToken!);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(app, officer.RefreshToken!)).StatusCode);
    }

    [Fact]
    public async Task Logout_with_an_unknown_refresh_token_returns_no_content_and_changes_nothing()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var caller = await app.LoginAsSuperAdminAsync();
        var other = await app.LoginAsSuperAdminAsync();

        var logout = await Logout(caller, "not-a-refresh-token");

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(app, other.RefreshToken!)).StatusCode);
    }

    [Fact]
    public async Task Logout_with_an_already_rotated_token_returns_no_content_and_keeps_its_reason()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = await app.LoginAsSuperAdminAsync();
        var replacement = await RefreshedTokenAsync(app, session.RefreshToken!);

        var logout = await Logout(session, session.RefreshToken!);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(app, replacement)).StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        Assert.Equal("rotated", await RevokeReasonOfAsync(db, session.RefreshToken!));
    }

    [Theory]
    [InlineData("{\"refreshToken\":\"\"}")]
    [InlineData("{\"refreshToken\":\"   \"}")]
    [InlineData("{\"refreshToken\":null}")]
    [InlineData("{}")]
    public async Task Logout_with_a_missing_or_blank_refresh_token_returns_400(string body)
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = await app.LoginAsSuperAdminAsync();
        var other = await app.LoginAsSuperAdminAsync();

        var logout = await session.Client.PostAsync(LogoutPath, new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, logout.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(app, other.RefreshToken!)).StatusCode);
    }

    [Fact]
    public async Task A_rotated_token_that_is_also_expired_returns_401_without_revoking_other_sessions()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var first = await app.LoginAsSuperAdminAsync();
        var other = await app.LoginAsSuperAdminAsync();
        var replacement = await RefreshedTokenAsync(app, first.RefreshToken!);
        await BackdateRevocationAsync(app, UserIdOf(first), "rotated", seconds: 31);
        await ExpireRotatedTokensAsync(app, UserIdOf(first));

        var replay = await Refresh(app, first.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Refresh(app, other.RefreshToken!)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(app, replacement)).StatusCode);
    }

    [Fact]
    public async Task Logout_does_not_trigger_reuse_detection_for_the_callers_other_sessions()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = await app.LoginAsSuperAdminAsync();
        var other = await app.LoginAsSuperAdminAsync();
        await Logout(session, session.RefreshToken!);
        await BackdateRevocationAsync(app, UserIdOf(session), "logged_out", seconds: 31);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(app, session.RefreshToken!)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(app, other.RefreshToken!)).StatusCode);
    }

    [Fact]
    public async Task A_deactivated_account_fails_refresh_and_its_token_stays_revoked()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var officer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);
        var userId = UserIdOf(officer);
        await SetActiveAsync(app, userId, 0);

        var rejected = await Refresh(app, officer.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
            Assert.Equal("account_revoked", await RevokeReasonOfAsync(db, officer.RefreshToken!));
        }

        await SetActiveAsync(app, userId, 1);
        var stillRevoked = await Refresh(app, officer.RefreshToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, stillRevoked.StatusCode);
    }

    [Fact]
    public async Task A_deleted_account_fails_refresh_and_leaves_no_live_refresh_token()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var officer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);
        var userId = UserIdOf(officer);
        using (var scope = app.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(userId.ToString());
            Assert.True((await userManager.DeleteAsync(user!)).Succeeded);
        }

        var rejected = await Refresh(app, officer.RefreshToken!);

        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        using var verifyScope = app.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        Assert.False(await db.RefreshTokens.AnyAsync(t => t.UserId == userId && t.RevokedAt == null));
    }

    [Fact]
    public async Task Refresh_tokens_are_stored_only_as_sha256_hashes()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var signedIn = await app.LoginAsSuperAdminAsync();
        var plaintext = signedIn.RefreshToken!;

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var hashes = await db.RefreshTokens.Select(t => t.TokenHash).ToListAsync();

        var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plaintext))).ToLowerInvariant();
        Assert.Contains(expectedHash, hashes);
        Assert.DoesNotContain(plaintext, hashes);
    }

    [Fact]
    public async Task Sliding_expiry_defaults_to_seven_days_from_sign_in()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var before = DateTime.UtcNow;
        await app.LoginAsSuperAdminAsync();

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var row = await db.RefreshTokens.SingleAsync();

        Assert.InRange(row.SlidingExpiresAt, before.AddDays(7).AddMinutes(-1), DateTime.UtcNow.AddDays(7).AddMinutes(1));
    }

    [Fact]
    public async Task Refresh_token_lifetimes_follow_configuration()
    {
        using var app = new SettingsFactory(new Dictionary<string, string>
        {
            ["Jwt:RefreshTokenDays"] = "2",
            ["Jwt:RefreshTokenMaxDays"] = "4"
        });
        await app.InitializeAsync();

        var response = await app.CreateSession().LoginAsync(
            SeamsWebApplicationFactory.SuperAdminEmail,
            SeamsWebApplicationFactory.SuperAdminPassword);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.InRange(
            body.GetProperty("refreshTokenExpiresAt").GetDateTimeOffset(),
            DateTimeOffset.UtcNow.AddDays(4).AddMinutes(-1),
            DateTimeOffset.UtcNow.AddDays(4).AddMinutes(1));

        var before = DateTime.UtcNow;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var row = await db.RefreshTokens.SingleAsync();
        Assert.InRange(row.SlidingExpiresAt, before.AddDays(2).AddMinutes(-1), DateTime.UtcNow.AddDays(2).AddMinutes(1));
    }

    [Theory]
    [InlineData("Jwt:RefreshTokenDays", "0")]
    [InlineData("Jwt:RefreshTokenDays", "soon")]
    [InlineData("Jwt:RefreshTokenDays", "31")]
    [InlineData("Jwt:RefreshTokenMaxDays", "0")]
    [InlineData("Jwt:RefreshTokenMaxDays", "-1")]
    public void Startup_fails_when_refresh_token_lifetimes_are_invalid(string setting, string value)
    {
        using var app = new SettingsFactory(new Dictionary<string, string> { [setting] = value });

        var error = Assert.ThrowsAny<Exception>(() => _ = app.Server);

        Assert.Contains(setting, error.ToString());
    }

    private static Task<HttpResponseMessage> Refresh(SeamsWebApplicationFactory app, string refreshToken) =>
        app.CreateSession().PostAsJsonAsync(RefreshPath, new { refreshToken });

    private static ApiSession WithAccessToken(SeamsWebApplicationFactory app, string accessToken)
    {
        var session = app.CreateSession();
        session.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return session;
    }

    private static int UserIdOf(ApiSession session) =>
        int.Parse(new JsonWebToken(session.AccessToken!).Claims.Single(c => c.Type == "sub").Value);

    private static async Task ExpireRefreshTokensAsync(SeamsWebApplicationFactory app, int userId, bool absolute)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var past = DateTime.UtcNow.AddMinutes(-1);
        var rows = db.RefreshTokens.Where(t => t.UserId == userId);
        if (absolute)
            await rows.ExecuteUpdateAsync(s => s.SetProperty(t => t.AbsoluteExpiresAt, past));
        else
            await rows.ExecuteUpdateAsync(s => s.SetProperty(t => t.SlidingExpiresAt, past));
    }

    private static async Task BackdateRevocationAsync(SeamsWebApplicationFactory app, int userId, string reason, int seconds)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var revokedAt = DateTime.UtcNow.AddSeconds(-seconds);
        await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokeReason == reason)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, revokedAt));
    }

    private static async Task ExpireRotatedTokensAsync(SeamsWebApplicationFactory app, int userId)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var past = DateTime.UtcNow.AddMinutes(-1);
        await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokeReason == "rotated")
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.SlidingExpiresAt, past)
                .SetProperty(t => t.AbsoluteExpiresAt, past));
    }

    private static async Task<string> RefreshedTokenAsync(SeamsWebApplicationFactory app, string refreshToken)
    {
        var refreshed = await Refresh(app, refreshToken);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        return (await refreshed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refreshToken").GetString()!;
    }

    private static Task<HttpResponseMessage> Logout(ApiSession session, string refreshToken) =>
        session.PostAsJsonAsync(LogoutPath, new { refreshToken });

    private static async Task<string?> RevokeReasonOfAsync(SeamsDbContext db, string refreshToken)
    {
        var hash = RefreshTokenUtility.Hash(refreshToken);
        return (await db.RefreshTokens.SingleAsync(t => t.TokenHash == hash)).RevokeReason;
    }

    private static async Task SetActiveAsync(SeamsWebApplicationFactory app, int userId, int isActive)
    {
        using var scope = app.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        user!.IsActive = isActive;
        Assert.True((await userManager.UpdateAsync(user)).Succeeded);
    }

    /// <summary>Overrides configuration keys so lifetime settings can be exercised.</summary>
    private sealed class SettingsFactory(IReadOnlyDictionary<string, string> settings) : SeamsWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        }
    }
}
