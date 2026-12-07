using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// The seeded super admin seat: the union of the former ceo and school_admin surface
/// groups, minus everything School-shaped (schools, subscriptions, domains, school
/// invitations are gone — covered in SignupFlowTests). The seat itself stays fixed.
/// </summary>
public class SuperAdminSeatTests
{
    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    /// <summary>One department with its admin logged in, registered by the super admin through the real flow.</summary>
    private static async Task<ApiSession> CreateDepartmentAdminAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin)
    {
        var email = $"da-{Guid.NewGuid():N}@test.local";
        var response = await superAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name = $"D-{Guid.NewGuid():N}",
            adminEmail = email
        });
        response.EnsureSuccessStatusCode();

        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == email).Payload;
        var session = app.CreateSession();
        (await session.LoginAsync(email, temp)).EnsureSuccessStatusCode();
        return session;
    }

    [Fact]
    public async Task The_seeded_super_admin_covers_the_merged_admin_surfaces()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // Former ceo group (users; schools no longer exist).
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/user")).StatusCode);

        // Former school_admin group (the ceo was refused all of these).
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/department")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/student")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await superAdmin.GetAsync("/api/student-application/pending-applications")).StatusCode);
    }

    [Fact]
    public async Task The_super_admin_reads_students_but_not_operational_data()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // The union seat keeps the former school-admin student surface...
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/student")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await superAdmin.GetAsync("/api/student-application/pending-applications")).StatusCode);

        // ...but neither predecessor could read raw attendance operations.
        foreach (var url in new[] { "/api/attendance", "/api/attendance-record" })
        {
            var response = await superAdmin.GetAsync(url);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        // The user surface stays open to the super admin.
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/user")).StatusCode);
    }

    [Fact]
    public async Task The_seeded_super_admin_registers_a_department()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var adminEmail = $"da-{Guid.NewGuid():N}@test.local";
        var create = await superAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name = $"Dept {Guid.NewGuid():N}",
            adminEmail
        });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var body = await create.Content.ReadFromJsonAsync<JsonElement>();
        var departmentId = body.GetProperty("departmentId").GetInt32();

        // The department admin was created atomically with an emailed password.
        var tempPassword = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == adminEmail)
            .Payload;
        var departmentAdmin = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK,
            (await departmentAdmin.LoginAsync(adminEmail, tempPassword)).StatusCode);
        var me = await departmentAdmin.GetAsync("/api/auth/me");
        Assert.Equal(Roles.DepartmentAdmin,
            (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString());

        // And the seeded seat sees the department in its global list.
        var list = await superAdmin.GetAsync("/api/department");
        var departments = await list.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(departments.EnumerateArray(),
            d => d.GetProperty("departmentId").GetInt32() == departmentId);
    }

    [Fact]
    public async Task The_seeded_super_admin_deactivates_any_account_but_not_themselves()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // The officer arrives through the invitation door (department admin invite).
        var departmentAdmin = await CreateDepartmentAdminAsync(app, superAdmin);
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
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateSession().LoginAsync(officerEmail, officerPassword)).StatusCode);

        var reactivate = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 1 });
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);

        // The seat can never deactivate itself.
        var me = await superAdmin.GetAsync("/api/auth/me");
        var myId = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetInt32();
        var self = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{myId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
    }
}
