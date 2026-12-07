using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// The seeded super admin seat: one account holding the union of the former ceo and
/// school_admin endpoint groups. Formerly ceo-only surfaces (schools, users) and
/// formerly school_admin-only surfaces (departments, students, applications,
/// account status) all answer to the seeded seat; the seat itself stays fixed.
/// </summary>
public class SuperAdminSeatTests
{
    private const string Password = "Test-User123!";

    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    [Fact]
    public async Task The_seeded_super_admin_can_call_both_former_admin_surface_groups()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // Former ceo group.
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/school")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/user")).StatusCode);

        // Former school_admin group (the ceo was refused all of these).
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/department")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/student")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await superAdmin.GetAsync("/api/student-application/pending-applications")).StatusCode);
    }

    [Fact]
    public async Task The_seeded_super_admin_creates_a_department_in_a_school()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var schoolId = await app.EnsureSchoolAsync();

        // The seeded seat is bound to no school, so it names the school explicitly
        // (interim until #46 drops Department.SchoolId).
        var adminEmail = $"da-{Guid.NewGuid():N}@test.local";
        var create = await superAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name = $"Dept {Guid.NewGuid():N}",
            adminEmail,
            schoolId
        });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var body = await create.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(schoolId, body.GetProperty("schoolId").GetInt32());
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
        var schoolId = await app.EnsureSchoolAsync();

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var create = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = officerEmail,
            password = Password,
            role = Roles.DepartmentOfficer,
            schoolId
        });
        create.EnsureSuccessStatusCode();
        var officerId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var deactivate = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateSession().LoginAsync(officerEmail, Password)).StatusCode);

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

    [Fact]
    public async Task The_seeded_super_admin_approves_a_pending_application_from_any_school()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var domain = $"s{Guid.NewGuid():N}.local";
        var register = await superAdmin.Client.PostAsJsonAsync("/api/school", new
        {
            name = $"School {Guid.NewGuid():N}",
            emailDomains = new[] { domain },
            adminEmail = $"admin-{Guid.NewGuid():N}@test.local"
        });
        register.EnsureSuccessStatusCode();

        var email = $"applicant-{Guid.NewGuid():N}@{domain}";
        var signup = await app.CreateSession().PostAsJsonAsync("/api/student-application/signup", new
        {
            firstName = "Test",
            lastName = "Applicant",
            email,
            schoolStudentId = "2024-0045",
            yearLevel = "1",
            course = "BSIT"
        });
        signup.EnsureSuccessStatusCode();
        var applicationId = (await signup.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("applicationId").GetInt32();

        var otp = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.Otp && e.To == email)
            .Payload;
        (await app.CreateSession().PostAsJsonAsync("/api/auth/verify-email", new { email, code = otp }))
            .EnsureSuccessStatusCode();

        // The seeded seat's queue is global: the application is listed and approvable.
        var pending = await superAdmin.GetAsync("/api/student-application/pending-applications");
        var pendingIds = (await pending.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Select(a => a.GetProperty("applicationId").GetInt32())
            .ToList();
        Assert.Contains(applicationId, pendingIds);

        var approve = await superAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var approved = app.Email.Sent.Last(e => e.Kind == SentEmailKind.ApplicationApproved && e.To == email);
        var student = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK,
            (await student.LoginAsync(email, approved.Payload)).StatusCode);
        var me = await student.GetAsync("/api/auth/me");
        Assert.Equal(Roles.Student,
            (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString());
    }
}
