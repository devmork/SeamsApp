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
    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    private static async Task<(ApiSession Session, int DepartmentId)> CreateDepartmentAdminAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin, string departmentName)
    {
        var email = $"da-{Guid.NewGuid():N}@test.local";
        var response = await superAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name = departmentName,
            adminEmail = email
        });
        response.EnsureSuccessStatusCode();
        var departmentId = (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("departmentId").GetInt32();

        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == email).Payload;
        var session = app.CreateSession();
        (await session.LoginAsync(email, temp)).EnsureSuccessStatusCode();
        return (session, departmentId);
    }

    [Fact]
    public async Task The_super_admin_deactivates_and_reactivates_an_account()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // The officer arrives through the invitation door (department admin invite).
        var (departmentAdmin, _) = await CreateDepartmentAdminAsync(
            app, superAdmin, $"D-{Guid.NewGuid():N}");
        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var invite = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer/accounts", new { email = officerEmail });
        invite.EnsureSuccessStatusCode();
        var officerId = await invite.Content.ReadFromJsonAsync<int>();
        var officerPassword = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == officerEmail).Payload;

        var deactivate = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        var refused = app.CreateSession();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await refused.LoginAsync(officerEmail, officerPassword)).StatusCode);

        var reactivate = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 1 });
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
        var restored = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK,
            (await restored.LoginAsync(officerEmail, officerPassword)).StatusCode);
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
