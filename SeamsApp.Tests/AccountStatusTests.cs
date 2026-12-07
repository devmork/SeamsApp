using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// The super admin deactivates and reactivates accounts, but never their own
/// (the only super admin account). Role changes stay super-admin-only
/// (covered in RoleRuleTests).
/// </summary>
public class AccountStatusTests
{
    private const string Password = "Test-User123!";

    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    [Fact]
    public async Task The_super_admin_deactivates_and_reactivates_an_account()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var create = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = officerEmail,
            password = Password,
            role = Roles.DepartmentOfficer
        });
        create.EnsureSuccessStatusCode();
        var officerId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var deactivate = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        var refused = app.CreateSession();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await refused.LoginAsync(officerEmail, Password)).StatusCode);

        var reactivate = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 1 });
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
        var restored = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK,
            (await restored.LoginAsync(officerEmail, Password)).StatusCode);
    }

    [Fact]
    public async Task The_super_admin_cannot_deactivate_themselves()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var me = await superAdmin.GetAsync("/api/auth/me");
        var myId = (await me.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("userId").GetInt32();

        // The seeded seat is the only super admin account: refusing self-deactivation
        // also covers the never-deactivate-a-super-admin guard.
        var self = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{myId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
    }
}
