using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// The bearer access-token tracer: sign-in issues a short-lived JWT, protected
/// endpoints accept it, and role doors behave exactly as they do under cookie
/// authentication. All assertions are made over real HTTP against the real
/// sign-in endpoint.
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
    public async Task Cookie_authentication_still_works_while_bearer_is_added()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var session = await app.LoginAsSuperAdminAsync();

        // The expand step must not break existing cookie clients: replay only the cookie.
        session.UseCookieAuthentication();
        var me = await session.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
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
