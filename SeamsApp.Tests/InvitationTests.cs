using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SeamsApp.Data;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// The school admin invitation lifecycle: issue by email, single-use acceptance,
/// expiry, and replacement on re-invite.
/// </summary>
public class InvitationTests
{
    private const string Password = "Test-User123!";

    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    private static async Task<(int SchoolId, string AdminEmail)> RegisterSchoolAsync(ApiSession superAdmin)
    {
        var adminEmail = $"admin-{Guid.NewGuid():N}@test.local";
        var response = await superAdmin.Client.PostAsJsonAsync("/api/school", new
        {
            name = $"School {Guid.NewGuid():N}",
            emailDomains = new[] { $"d{Guid.NewGuid():N}.local" },
            adminEmail
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("schoolId").GetInt32(), adminEmail);
    }

    private static string LastTokenFor(SeamsWebApplicationFactory app, string email) =>
        Uri.UnescapeDataString(
            app.Email.Sent
                .Last(e => e.Kind == SentEmailKind.SchoolAdminInvitation
                        && e.To == email.ToLowerInvariant())
                .Payload
                .Split("token=")[1]);

    [Fact]
    public async Task Registering_a_school_emails_an_invitation_that_creates_a_loggable_super_admin()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (_, adminEmail) = await RegisterSchoolAsync(superAdmin);

        var token = LastTokenFor(app, adminEmail);
        Assert.NotEmpty(token);

        var accept = await app.CreateSession().PostAsJsonAsync(
            "/api/invitation/accept", new { token, password = Password });
        Assert.Equal(HttpStatusCode.NoContent, accept.StatusCode);

        var session = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK, (await session.LoginAsync(adminEmail, Password)).StatusCode);
        var me = await session.GetAsync("/api/auth/me");
        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Roles.SuperAdmin, body.GetProperty("role").GetString());
    }

    [Fact]
    public async Task An_invitation_is_single_use()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (_, adminEmail) = await RegisterSchoolAsync(superAdmin);
        var token = LastTokenFor(app, adminEmail);

        var first = await app.CreateSession().PostAsJsonAsync(
            "/api/invitation/accept", new { token, password = Password });
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var second = await app.CreateSession().PostAsJsonAsync(
            "/api/invitation/accept", new { token, password = "Other-User123!" });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task An_expired_invitation_is_refused()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (_, adminEmail) = await RegisterSchoolAsync(superAdmin);
        var token = LastTokenFor(app, adminEmail);

        // Arrange: expire the invitation in the database (there is no way to travel in
        // time through the seam). Assert through HTTP.
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
            var invitation = await db.SchoolAdminInvitations.SingleAsync();
            invitation.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        var accept = await app.CreateSession().PostAsJsonAsync(
            "/api/invitation/accept", new { token, password = Password });
        Assert.Equal(HttpStatusCode.Conflict, accept.StatusCode);
    }

    [Fact]
    public async Task Reinviting_replaces_the_outstanding_token()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (schoolId, adminEmail) = await RegisterSchoolAsync(superAdmin);
        var oldToken = LastTokenFor(app, adminEmail);

        var reissue = await superAdmin.Client.PostAsJsonAsync(
            $"/api/school/{schoolId}/invitation", new { email = adminEmail });
        Assert.Equal(HttpStatusCode.NoContent, reissue.StatusCode);
        var newToken = LastTokenFor(app, adminEmail);
        Assert.NotEqual(oldToken, newToken);

        var withOld = await app.CreateSession().PostAsJsonAsync(
            "/api/invitation/accept", new { token = oldToken, password = Password });
        Assert.Equal(HttpStatusCode.Conflict, withOld.StatusCode);

        var withNew = await app.CreateSession().PostAsJsonAsync(
            "/api/invitation/accept", new { token = newToken, password = Password });
        Assert.Equal(HttpStatusCode.NoContent, withNew.StatusCode);
    }

    [Fact]
    public async Task The_super_admin_cannot_create_a_super_admin_directly()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var schoolId = await app.EnsureSchoolAsync();

        var create = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = $"direct-{Guid.NewGuid():N}@test.local",
            password = Password,
            role = Roles.SuperAdmin,
            schoolId
        });
        Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
    }
}
