using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// A school admin deactivates and reactivates accounts of their own school, but
/// never themselves and never the CEO. Role changes stay CEO-only.
/// </summary>
public class AccountStatusTests
{
    private const string AdminPassword = "Test-User123!";

    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    private static async Task<(ApiSession Session, int SchoolId)> CreateSchoolAdminAsync(
        SeamsWebApplicationFactory app, ApiSession ceo)
    {
        var email = $"sa-{Guid.NewGuid():N}@test.local";
        var schoolId = await app.CreateSchoolAdminAsync(ceo, email, AdminPassword);
        var session = app.CreateSession();
        (await session.LoginAsync(email, AdminPassword)).EnsureSuccessStatusCode();
        return (session, schoolId);
    }

    [Fact]
    public async Task A_school_admin_deactivates_and_reactivates_an_account_of_their_school()
    {
        using var app = await NewAppAsync();
        var ceo = await app.LoginAsCeoAsync();
        var (schoolAdmin, schoolId) = await CreateSchoolAdminAsync(app, ceo);

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var create = await ceo.Client.PostAsJsonAsync("/api/user", new
        {
            email = officerEmail,
            password = AdminPassword,
            role = Roles.Officer,
            schoolId
        });
        create.EnsureSuccessStatusCode();
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var officerId = created.GetProperty("id").GetInt32();

        var deactivate = await schoolAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        var refused = app.CreateSession();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await refused.LoginAsync(officerEmail, AdminPassword)).StatusCode);

        var reactivate = await schoolAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 1 });
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
        var restored = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK,
            (await restored.LoginAsync(officerEmail, AdminPassword)).StatusCode);
    }

    [Fact]
    public async Task A_school_admin_cannot_deactivate_themselves_or_the_ceo()
    {
        using var app = await NewAppAsync();
        var ceo = await app.LoginAsCeoAsync();
        var (schoolAdmin, _) = await CreateSchoolAdminAsync(app, ceo);

        var me = await schoolAdmin.GetAsync("/api/auth/me");
        var myId = (await me.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("userId").GetInt32();
        var self = await schoolAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{myId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);

        var ceoUser = await ceo.GetAsync("/api/user");
        var ceoId = (await ceoUser.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(u => u.GetProperty("role").GetString() == Roles.Ceo)
            .GetProperty("id").GetInt32();
        var ceoTarget = await schoolAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{ceoId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Conflict, ceoTarget.StatusCode);
    }

    [Fact]
    public async Task A_school_admin_cannot_touch_another_schools_account()
    {
        using var app = await NewAppAsync();
        var ceo = await app.LoginAsCeoAsync();
        var (adminA, _) = await CreateSchoolAdminAsync(app, ceo);
        var (_, schoolB) = await CreateSchoolAdminAsync(app, ceo);

        var create = await ceo.Client.PostAsJsonAsync("/api/user", new
        {
            email = $"b-{Guid.NewGuid():N}@test.local",
            password = AdminPassword,
            role = Roles.Officer,
            schoolId = schoolB
        });
        create.EnsureSuccessStatusCode();
        var targetId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var attempt = await adminA.Client.PatchAsJsonAsync(
            $"/api/user/{targetId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Conflict, attempt.StatusCode);
    }
}
