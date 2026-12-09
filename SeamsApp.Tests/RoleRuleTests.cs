using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Regression tests for the role rules the review surfaced: the super admin seat is
/// fixed, role changes are super-admin-only, a removed department officer is gone
/// outright, and the department officer list and QR are department-scoped.
/// </summary>
public class RoleRuleTests
{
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
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var createSuperAdmin = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = $"super-admin2-{Guid.NewGuid():N}@test.local",
            password = "Test-User123!",
            role = Roles.SuperAdmin
        });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, createSuperAdmin.StatusCode);

        // An ordinary officer account, arrived through the invitation door.
        var (departmentAdmin, _) = await CreateDepartmentAdminAsync(
            app, superAdmin, $"D-{Guid.NewGuid():N}");
        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var invite = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer/accounts", new { email = officerEmail });
        invite.EnsureSuccessStatusCode();
        var departmentOfficerId = await invite.Content.ReadFromJsonAsync<int>();

        var assignSuperAdmin = await superAdmin.Client.PostAsJsonAsync($"/api/user/{departmentOfficerId}/roles", new { role = Roles.SuperAdmin });
        Assert.Equal(HttpStatusCode.Conflict, assignSuperAdmin.StatusCode);

        // Even the acting super admin cannot shed the super admin seat.
        var allUsers = await superAdmin.GetAsync("/api/user");
        var superAdminId = (await allUsers.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(u => u.GetProperty("role").GetString() == Roles.SuperAdmin)
            .GetProperty("id").GetInt32();
        // Role removal no longer exists at all: no account may ever be left
        // role-less through the API, so the endpoint is gone and the seat stands.
        var removeSuperAdmin = await superAdmin.Client.DeleteAsync($"/api/user/{superAdminId}/roles/{Roles.SuperAdmin}");
        Assert.Equal(HttpStatusCode.NotFound, removeSuperAdmin.StatusCode);
        var usersAfter = await superAdmin.GetAsync("/api/user");
        Assert.Equal(Roles.SuperAdmin,
            (await usersAfter.Content.ReadFromJsonAsync<JsonElement>())
                .EnumerateArray().Single(u => u.GetProperty("id").GetInt32() == superAdminId)
                .GetProperty("role").GetString());
    }

    [Fact]
    public async Task Role_changes_are_super_admin_only()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (departmentAdmin, _) = await CreateDepartmentAdminAsync(
            app, superAdmin, $"D-{Guid.NewGuid():N}");

        var targetEmail = $"t-{Guid.NewGuid():N}@test.local";
        var invite = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer/accounts", new { email = targetEmail });
        invite.EnsureSuccessStatusCode();
        var targetId = await invite.Content.ReadFromJsonAsync<int>();

        // A department admin holds no role-change power; only the super admin does.
        var assign = await departmentAdmin.Client.PostAsJsonAsync(
            $"/api/user/{targetId}/roles", new { role = Roles.Student });
        Assert.Equal(HttpStatusCode.Forbidden, assign.StatusCode);

        // Role removal is gone entirely (not merely forbidden): the target
        // keeps its single role.
        var remove = await departmentAdmin.Client.DeleteAsync($"/api/user/{targetId}/roles/{Roles.DepartmentOfficer}");
        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        var target = await superAdmin.GetAsync($"/api/user/{targetId}");
        Assert.Equal(Roles.DepartmentOfficer,
            (await target.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString());
    }

    [Fact]
    public async Task Role_assignment_rejects_an_existing_noncanonical_role()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (departmentAdmin, _) = await CreateDepartmentAdminAsync(
            app, superAdmin, $"D-{Guid.NewGuid():N}");

        var targetEmail = $"t-{Guid.NewGuid():N}@test.local";
        var invite = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer/accounts", new { email = targetEmail });
        invite.EnsureSuccessStatusCode();
        var targetId = await invite.Content.ReadFromJsonAsync<int>();

        const string unknownRole = "legacy_role";
        using (var scope = app.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<int>>>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            Assert.True((await roleManager.CreateAsync(new IdentityRole<int>(unknownRole))).Succeeded);

            var target = await userManager.FindByIdAsync(targetId.ToString());
            Assert.NotNull(target);
            Assert.True((await userManager.RemoveFromRoleAsync(target!, Roles.DepartmentOfficer)).Succeeded);
            Assert.True((await userManager.AddToRoleAsync(target!, unknownRole)).Succeeded);
        }

        var assign = await superAdmin.Client.PostAsJsonAsync(
            $"/api/user/{targetId}/roles", new { role = unknownRole });
        Assert.Equal(HttpStatusCode.Conflict, assign.StatusCode);

        var response = await superAdmin.GetAsync($"/api/user/{targetId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("role").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task A_removed_department_officer_no_longer_exists()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (departmentAdmin, _) = await CreateDepartmentAdminAsync(app, superAdmin, $"D-{Guid.NewGuid():N}");

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        (await departmentAdmin.Client.PostAsJsonAsync("/api/officer/accounts", new { email = officerEmail }))
            .EnsureSuccessStatusCode();
        var officerPassword = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == officerEmail).Payload;
        var officer = app.CreateSession();
        (await officer.LoginAsync(officerEmail, officerPassword)).EnsureSuccessStatusCode();

        var me = await officer.GetAsync("/api/auth/me");
        var officerId = (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetInt32();

        // Removal hard-deletes the account: no demotion back to student, nothing left to reactivate.
        Assert.Equal(HttpStatusCode.OK,
            (await departmentAdmin.Client.DeleteAsync($"/api/officer/{officerId}")).StatusCode);

        var users = await superAdmin.GetAsync("/api/user");
        Assert.DoesNotContain(
            (await users.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray(),
            u => u.GetProperty("id").GetInt32() == officerId);
    }

    [Fact]
    public async Task The_department_officer_list_and_session_qr_are_department_scoped()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (adminA, _) = await CreateDepartmentAdminAsync(app, superAdmin, $"A-{Guid.NewGuid():N}");
        var (adminB, _) = await CreateDepartmentAdminAsync(app, superAdmin, $"B-{Guid.NewGuid():N}");

        // Department A gets an officer and a session.
        (await adminA.Client.PostAsJsonAsync("/api/officer/accounts",
            new { email = $"o-{Guid.NewGuid():N}@test.local" })).EnsureSuccessStatusCode();

        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, SessionTimeUtility.PhilippineTime);
        (await adminA.Client.PostAsJsonAsync("/api/event", new
        {
            title = "A Event",
            targetYearLevels = Array.Empty<int>()
        })).EnsureSuccessStatusCode();
        var eventId = (await (await adminA.GetAsync("/api/event")).Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(e => e.GetProperty("title").GetString() == "A Event")
            .GetProperty("eventId").GetInt32();
        (await adminA.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title = "S", date = now.ToString("yyyy-MM-dd"), session = "Morning", logType = "IN",
            startTime = now.AddMinutes(-5).ToString("HH:mm"), endTime = now.AddMinutes(30).ToString("HH:mm")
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
