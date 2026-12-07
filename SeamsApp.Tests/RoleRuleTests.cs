using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Regression tests for the role rules the review surfaced: the super admin seat is
/// fixed, role changes are super-admin-only, a demoted department officer leaves their
/// department, and the department officer list and QR are department-scoped.
/// </summary>
public class RoleRuleTests
{
    private const string Password = "Test-User123!";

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
        var schoolId = await app.CreateInvitedSuperAdminAsync(superAdmin, email, Password);
        var session = app.CreateSession();
        (await session.LoginAsync(email, Password)).EnsureSuccessStatusCode();
        return (session, schoolId);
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
    public async Task The_super_admin_seat_is_fixed()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var schoolId = await app.EnsureSchoolAsync();

        var createSuperAdmin = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = $"super-admin2-{Guid.NewGuid():N}@test.local",
            password = Password,
            role = Roles.SuperAdmin
        });
        Assert.Equal(HttpStatusCode.Conflict, createSuperAdmin.StatusCode);

        var departmentOfficer = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = $"off-{Guid.NewGuid():N}@test.local",
            password = Password,
            role = Roles.DepartmentOfficer,
            schoolId
        });
        var departmentOfficerId = (await departmentOfficer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var assignSuperAdmin = await superAdmin.Client.PostAsJsonAsync($"/api/user/{departmentOfficerId}/roles", new { role = Roles.SuperAdmin });
        Assert.Equal(HttpStatusCode.Conflict, assignSuperAdmin.StatusCode);

        // Even the acting super admin cannot shed the super admin seat.
        var allUsers = await superAdmin.GetAsync("/api/user");
        var superAdminId = (await allUsers.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(u => u.GetProperty("role").GetString() == Roles.SuperAdmin)
            .GetProperty("id").GetInt32();
        var removeSuperAdmin = await superAdmin.Client.DeleteAsync($"/api/user/{superAdminId}/roles/{Roles.SuperAdmin}");
        Assert.Equal(HttpStatusCode.Conflict, removeSuperAdmin.StatusCode);
    }

    [Fact]
    public async Task Role_changes_are_super_admin_only()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, schoolId) = await CreateInvitedSuperAdminAsync(app, superAdmin);
        var (departmentAdmin, _) = await CreateDepartmentAdminAsync(
            app, invitedSuperAdmin, $"D-{Guid.NewGuid():N}");

        var target = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = $"t-{Guid.NewGuid():N}@test.local",
            password = Password,
            role = Roles.DepartmentOfficer,
            schoolId
        });
        var targetId = (await target.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        // A department admin holds no role-change power; only the super admin does.
        var assign = await departmentAdmin.Client.PostAsJsonAsync(
            $"/api/user/{targetId}/roles", new { role = Roles.Student });
        Assert.Equal(HttpStatusCode.Forbidden, assign.StatusCode);

        var remove = await departmentAdmin.Client.DeleteAsync($"/api/user/{targetId}/roles/{Roles.DepartmentOfficer}");
        Assert.Equal(HttpStatusCode.Forbidden, remove.StatusCode);
    }

    [Fact]
    public async Task A_demoted_department_officer_loses_their_department()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, schoolId) = await CreateInvitedSuperAdminAsync(app, superAdmin);
        var (departmentAdmin, _) = await CreateDepartmentAdminAsync(app, invitedSuperAdmin, $"D-{Guid.NewGuid():N}");

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        (await departmentAdmin.Client.PostAsJsonAsync("/api/officer/accounts", new { email = officerEmail }))
            .EnsureSuccessStatusCode();
        var officerPassword = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == officerEmail).Payload;
        var officer = app.CreateSession();
        (await officer.LoginAsync(officerEmail, officerPassword)).EnsureSuccessStatusCode();

        var me = await officer.GetAsync("/api/auth/me");
        var officerId = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetInt32();

        (await departmentAdmin.Client.PatchAsync($"/api/officer/{officerId}", null)).EnsureSuccessStatusCode();

        var users = await invitedSuperAdmin.GetAsync("/api/user");
        var demoted = (await users.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(u => u.GetProperty("id").GetInt32() == officerId);
        Assert.Equal(Roles.Student, demoted.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, demoted.GetProperty("departmentId").ValueKind);
    }

    [Fact]
    public async Task The_department_officer_list_and_session_qr_are_department_scoped()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, _) = await CreateInvitedSuperAdminAsync(app, superAdmin);
        var (adminA, _) = await CreateDepartmentAdminAsync(app, invitedSuperAdmin, $"A-{Guid.NewGuid():N}");
        var (adminB, _) = await CreateDepartmentAdminAsync(app, invitedSuperAdmin, $"B-{Guid.NewGuid():N}");

        // Department A gets an officer and a session.
        (await adminA.Client.PostAsJsonAsync("/api/officer/accounts",
            new { email = $"o-{Guid.NewGuid():N}@test.local" })).EnsureSuccessStatusCode();

        var now = DateTime.UtcNow;
        (await adminA.Client.PostAsJsonAsync("/api/event", new
        {
            title = "A Event", startDate = now.AddDays(-1), endDate = now.AddDays(1),
            targetYearLevels = Array.Empty<string>()
        })).EnsureSuccessStatusCode();
        var eventId = (await (await adminA.GetAsync("/api/event")).Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(e => e.GetProperty("title").GetString() == "A Event")
            .GetProperty("eventId").GetInt32();
        (await adminA.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title = "S", date = now, session = "Morning", logType = "IN",
            startTime = now.AddMinutes(-5), endTime = now.AddMinutes(30)
        })).EnsureSuccessStatusCode();
        var attendanceId = (await (await adminA.GetAsync($"/api/attendance/event/{eventId}")).Content
            .ReadFromJsonAsync<JsonElement>()).EnumerateArray().First().GetProperty("attendanceId").GetInt32();

        // Department B sees none of it.
        var officersB = await adminB.GetAsync("/api/officer");
        Assert.Empty((await officersB.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());

        var qrB = await adminB.GetAsync($"/api/attendance/{attendanceId}/qr");
        Assert.Equal(HttpStatusCode.NotFound, qrB.StatusCode);

        // ...while A can display its own session.
        Assert.Equal(HttpStatusCode.OK, (await adminA.GetAsync($"/api/attendance/{attendanceId}/qr")).StatusCode);
    }
}
