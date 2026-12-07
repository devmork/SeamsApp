using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Behavior of the super admin's school and subscription management and the login
/// enforcement it drives. Every test gets a fresh factory (fresh database) so
/// subscription state never leaks between tests.
/// </summary>
public class SchoolTests
{
    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    private static async Task<int> RegisterSchoolAsync(ApiSession superAdmin, params string[] domains)
    {
        var response = await superAdmin.Client.PostAsJsonAsync("/api/school", new
        {
            name = $"School {Guid.NewGuid():N}",
            emailDomains = domains.Length > 0 ? domains : new[] { $"school-{Guid.NewGuid():N}.local" },
            adminEmail = $"admin-{Guid.NewGuid():N}@test.local"
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("schoolId").GetInt32();
    }

    private static async Task<(string Email, string Password)> CreateUserInSchoolAsync(
        ApiSession superAdmin, int schoolId, string role)
    {
        var email = $"{role}-{Guid.NewGuid():N}@test.local";
        const string password = "Test-User123!";
        var create = await superAdmin.Client.PostAsJsonAsync("/api/user", new { email, password, role, schoolId });
        create.EnsureSuccessStatusCode();
        return (email, password);
    }

    [Fact]
    public async Task Registering_a_school_creates_it_with_an_active_subscription()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var schoolId = await RegisterSchoolAsync(superAdmin, "alpha.local");

        var list = await superAdmin.GetAsync("/api/school");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var schools = await list.Content.ReadFromJsonAsync<JsonElement>();
        var school = schools.EnumerateArray().Single(s => s.GetProperty("schoolId").GetInt32() == schoolId);
        Assert.Equal("active", school.GetProperty("subscriptionStatus").GetString());
        Assert.Equal(1, school.GetProperty("active").GetInt32());
        Assert.Contains("alpha.local", school.GetProperty("emailDomains").EnumerateArray().Select(d => d.GetString()));
    }

    [Fact]
    public async Task A_domain_already_used_by_another_school_is_rejected()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        await RegisterSchoolAsync(superAdmin, "shared.local");

        var second = await superAdmin.Client.PostAsJsonAsync("/api/school", new
        {
            name = "Second School",
            emailDomains = new[] { "shared.local" },
            adminEmail = $"admin-{Guid.NewGuid():N}@test.local"
        });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task A_non_super_admin_cannot_use_school_management()
    {
        using var app = await NewAppAsync();
        var departmentOfficer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);

        var list = await departmentOfficer.GetAsync("/api/school");
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);

        var register = await departmentOfficer.PostAsJsonAsync("/api/school", new
        {
            name = "Nope",
            emailDomains = new[] { "nope.local" }
        });
        Assert.Equal(HttpStatusCode.Forbidden, register.StatusCode);
    }

    [Fact]
    public async Task Suspending_a_schools_subscription_refuses_its_users_at_login_but_not_the_super_admin()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var schoolId = await RegisterSchoolAsync(superAdmin);
        var (email, password) = await CreateUserInSchoolAsync(superAdmin, schoolId, Roles.DepartmentOfficer);

        // Sanity: the account can log in while active.
        var before = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK, (await before.LoginAsync(email, password)).StatusCode);

        var suspend = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/school/{schoolId}/subscription", new { status = "suspended" });
        suspend.EnsureSuccessStatusCode();

        var after = app.CreateSession();
        var refused = await after.LoginAsync(email, password);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        // The super admin is exempt.
        var superAdminAgain = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK, (await superAdminAgain.LoginAsync(
            SeamsWebApplicationFactory.SuperAdminEmail, SeamsWebApplicationFactory.SuperAdminPassword)).StatusCode);

        // Reactivating restores access.
        var reactivate = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/school/{schoolId}/subscription", new { status = "active" });
        reactivate.EnsureSuccessStatusCode();
        var restored = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK, (await restored.LoginAsync(email, password)).StatusCode);
    }

    [Fact]
    public async Task Closing_a_school_refuses_its_users_at_login()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var schoolId = await RegisterSchoolAsync(superAdmin);
        var (email, password) = await CreateUserInSchoolAsync(superAdmin, schoolId, Roles.DepartmentOfficer);

        var close = await superAdmin.Client.PatchAsJsonAsync($"/api/school/{schoolId}", new { active = 0 });
        close.EnsureSuccessStatusCode();

        var session = app.CreateSession();
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.LoginAsync(email, password)).StatusCode);
    }

    [Fact]
    public async Task An_unknown_subscription_status_is_rejected()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var schoolId = await RegisterSchoolAsync(superAdmin);

        var response = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/school/{schoolId}/subscription", new { status = "cancelled" });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task The_super_admin_reads_students_but_not_operational_data()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // Union seat: the former school-admin student surface is open...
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
}
