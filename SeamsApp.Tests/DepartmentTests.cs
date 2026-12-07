using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Departments are created together with their single admin, scoped to the school,
/// and department officers/department admins carry a department binding. Fresh factory per test.
/// </summary>
public class DepartmentTests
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

    private static async Task<(int DepartmentId, string AdminEmail)> CreateDepartmentAsync(
        ApiSession superAdmin, string name = "CCS")
    {
        var adminEmail = $"da-{Guid.NewGuid():N}@test.local";
        var response = await superAdmin.Client.PostAsJsonAsync(
            "/api/department", new { name, adminEmail, description = "Computer studies" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("departmentId").GetInt32(), adminEmail);
    }

    [Fact]
    public async Task A_super_admin_creates_a_department_and_its_admin_can_log_in()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, _) = await CreateInvitedSuperAdminAsync(app, superAdmin);

        var (departmentId, adminEmail) = await CreateDepartmentAsync(invitedSuperAdmin);

        var list = await invitedSuperAdmin.GetAsync("/api/department");
        var departments = await list.Content.ReadFromJsonAsync<JsonElement>();
        var department = departments.EnumerateArray()
            .Single(d => d.GetProperty("departmentId").GetInt32() == departmentId);
        Assert.Equal(adminEmail.ToLowerInvariant(), department.GetProperty("adminEmail").GetString());

        // The temporary password was emailed and works.
        var tempPassword = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == adminEmail)
            .Payload;
        var session = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK, (await session.LoginAsync(adminEmail, tempPassword)).StatusCode);
        var me = await session.GetAsync("/api/auth/me");
        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Roles.DepartmentAdmin, body.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Departments_are_invisible_to_another_school()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (adminA, _) = await CreateInvitedSuperAdminAsync(app, superAdmin);
        var (adminB, _) = await CreateInvitedSuperAdminAsync(app, superAdmin);

        var (departmentId, _) = await CreateDepartmentAsync(adminA);

        var list = await adminB.GetAsync("/api/department");
        var departments = await list.Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(departments.EnumerateArray(),
            d => d.GetProperty("departmentId").GetInt32() == departmentId);

        var patch = await adminB.Client.PatchAsJsonAsync(
            $"/api/department/{departmentId}", new { status = 0 });
        Assert.Equal(HttpStatusCode.NotFound, patch.StatusCode);
    }

    [Fact]
    public async Task A_department_cannot_have_a_second_admin()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, schoolId) = await CreateInvitedSuperAdminAsync(app, superAdmin);
        var (departmentId, _) = await CreateDepartmentAsync(invitedSuperAdmin);

        var second = await invitedSuperAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = $"second-{Guid.NewGuid():N}@test.local",
            password = AdminPassword,
            role = Roles.DepartmentAdmin,
            schoolId,
            departmentId
        });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task A_department_with_an_admin_cannot_be_deleted_but_can_be_deactivated()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, _) = await CreateInvitedSuperAdminAsync(app, superAdmin);
        var (departmentId, _) = await CreateDepartmentAsync(invitedSuperAdmin);

        var delete = await invitedSuperAdmin.Client.DeleteAsync($"/api/department/{departmentId}");
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);

        var deactivate = await invitedSuperAdmin.Client.PatchAsJsonAsync(
            $"/api/department/{departmentId}", new { status = 0 });
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        var body = await deactivate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, body.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task A_department_admin_creates_a_department_officer_account_bound_to_the_department()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, _) = await CreateInvitedSuperAdminAsync(app, superAdmin);
        var (departmentId, adminEmail) = await CreateDepartmentAsync(invitedSuperAdmin);
        var tempPassword = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == adminEmail).Payload;
        var departmentAdmin = app.CreateSession();
        (await departmentAdmin.LoginAsync(adminEmail, tempPassword)).EnsureSuccessStatusCode();

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var create = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer/accounts", new { email = officerEmail });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);

        var officerPassword = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == officerEmail).Payload;
        var officer = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK, (await officer.LoginAsync(officerEmail, officerPassword)).StatusCode);

        // The invited super admin sees the department officer's department binding.
        var users = await invitedSuperAdmin.GetAsync("/api/user");
        var userList = await users.Content.ReadFromJsonAsync<JsonElement>();
        var created = userList.EnumerateArray().Single(u => u.GetProperty("email").GetString() == officerEmail);
        Assert.Equal(departmentId, created.GetProperty("departmentId").GetInt32());
    }

    [Fact]
    public async Task A_department_admin_promotes_a_student_to_department_officer_in_their_department()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (invitedSuperAdmin, schoolId) = await CreateInvitedSuperAdminAsync(app, superAdmin);
        var (departmentId, adminEmail) = await CreateDepartmentAsync(invitedSuperAdmin);
        var tempPassword = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == adminEmail).Payload;
        var departmentAdmin = app.CreateSession();
        (await departmentAdmin.LoginAsync(adminEmail, tempPassword)).EnsureSuccessStatusCode();

        // A student account in the same school (the super admin creates it here;
        // students are admitted through applications, not direct creation).
        var studentEmail = $"stu-{Guid.NewGuid():N}@test.local";
        var createStudent = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = studentEmail,
            password = AdminPassword,
            role = Roles.Student,
            schoolId
        });
        createStudent.EnsureSuccessStatusCode();
        var users = await invitedSuperAdmin.GetAsync("/api/user");
        var studentId = (await users.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(u => u.GetProperty("email").GetString() == studentEmail)
            .GetProperty("id").GetInt32();

        var promote = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer", new { userId = studentId });
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);

        var after = await invitedSuperAdmin.GetAsync("/api/user");
        var promoted = (await after.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(u => u.GetProperty("id").GetInt32() == studentId);
        Assert.Equal(departmentId, promoted.GetProperty("departmentId").GetInt32());
        Assert.Equal(Roles.DepartmentOfficer, promoted.GetProperty("role").GetString());
    }
}
