using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// A school-bound super admin deactivates and reactivates accounts of their own
/// school, but never themselves and never a super admin account. Role changes stay
/// super-admin-only (covered in RoleRuleTests).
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

    private static async Task<(ApiSession Session, int SchoolId)> CreateInvitedSuperAdminAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin)
    {
        var email = $"sa-{Guid.NewGuid():N}@test.local";
        var schoolId = await app.CreateInvitedSuperAdminAsync(superAdmin, email, AdminPassword);
        var session = app.CreateSession();
        (await session.LoginAsync(email, AdminPassword)).EnsureSuccessStatusCode();
        return (session, schoolId);
    }

    [Fact]
    public async Task A_super_admin_deactivates_and_reactivates_an_account_of_their_school()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, schoolId) = await CreateInvitedSuperAdminAsync(app, superAdmin);

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var create = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = officerEmail,
            password = AdminPassword,
            role = Roles.DepartmentOfficer,
            schoolId
        });
        create.EnsureSuccessStatusCode();
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var officerId = created.GetProperty("id").GetInt32();

        var deactivate = await invitedSuperAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        var refused = app.CreateSession();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await refused.LoginAsync(officerEmail, AdminPassword)).StatusCode);

        var reactivate = await invitedSuperAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 1 });
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
        var restored = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK,
            (await restored.LoginAsync(officerEmail, AdminPassword)).StatusCode);
    }

    [Fact]
    public async Task A_super_admin_cannot_deactivate_themselves_or_the_seeded_super_admin()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, _) = await CreateInvitedSuperAdminAsync(app, superAdmin);

        var me = await invitedSuperAdmin.GetAsync("/api/auth/me");
        var myId = (await me.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("userId").GetInt32();
        var self = await invitedSuperAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{myId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);

        // The seeded super admin is identified by its seeded email: other super
        // admin accounts (invited, interim) may also exist in the list.
        var superAdminUser = await superAdmin.GetAsync("/api/user");
        var seededSuperAdminId = (await superAdminUser.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(u => u.GetProperty("email").GetString() == SeamsWebApplicationFactory.SuperAdminEmail)
            .GetProperty("id").GetInt32();
        var superAdminTarget = await invitedSuperAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{seededSuperAdminId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Conflict, superAdminTarget.StatusCode);
    }

    [Fact]
    public async Task A_school_bound_super_admin_cannot_touch_another_schools_account()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (adminA, _) = await CreateInvitedSuperAdminAsync(app, superAdmin);
        var (_, schoolB) = await CreateInvitedSuperAdminAsync(app, superAdmin);

        var create = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = $"b-{Guid.NewGuid():N}@test.local",
            password = AdminPassword,
            role = Roles.DepartmentOfficer,
            schoolId = schoolB
        });
        create.EnsureSuccessStatusCode();
        var targetId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var attempt = await adminA.Client.PatchAsJsonAsync(
            $"/api/user/{targetId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Conflict, attempt.StatusCode);
    }
}
