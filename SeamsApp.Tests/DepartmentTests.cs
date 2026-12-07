using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Department registration by the super admin: the department and its single admin
/// account are created atomically, email collisions are refused without creating
/// anything, and department deletion stays refused while the department is in use.
/// Fresh factory per test.
/// </summary>
public class DepartmentTests
{
    private const string Password = "Test-User123!";

    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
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

    private static async Task<List<JsonElement>> DepartmentsAsync(ApiSession superAdmin)
    {
        var list = await superAdmin.GetAsync("/api/department");
        list.EnsureSuccessStatusCode();
        var body = await list.Content.ReadFromJsonAsync<JsonElement>();
        return body.EnumerateArray().ToList();
    }

    [Fact]
    public async Task The_super_admin_registers_a_department_and_its_admin_can_log_in()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var (departmentId, adminEmail) = await CreateDepartmentAsync(superAdmin);

        var departments = await DepartmentsAsync(superAdmin);
        var department = departments.Single(d => d.GetProperty("departmentId").GetInt32() == departmentId);
        Assert.Equal(adminEmail.ToLowerInvariant(), department.GetProperty("adminEmail").GetString());
        Assert.False(department.TryGetProperty("schoolId", out _));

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
    public async Task Registering_a_department_with_an_existing_accounts_email_is_refused_and_creates_nothing()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // An existing account (here: a first department's admin) cannot be reused as
        // another department's admin — the account is never silently converted.
        var (_, takenEmail) = await CreateDepartmentAsync(superAdmin, "First");

        var refusedName = $"Second-{Guid.NewGuid():N}";
        var refused = await superAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name = refusedName,
            adminEmail = takenEmail
        });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

        var departments = await DepartmentsAsync(superAdmin);
        Assert.DoesNotContain(departments, d => d.GetProperty("name").GetString() == refusedName);
    }

    [Fact]
    public async Task A_department_name_cannot_be_registered_twice()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var name = $"Dup-{Guid.NewGuid():N}";
        await CreateDepartmentAsync(superAdmin, name);

        var second = await superAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name,
            adminEmail = $"da-{Guid.NewGuid():N}@test.local"
        });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task A_department_cannot_have_a_second_admin()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (departmentId, _) = await CreateDepartmentAsync(superAdmin);

        var second = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = $"second-{Guid.NewGuid():N}@test.local",
            password = Password,
            role = Roles.DepartmentAdmin,
            departmentId
        });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task A_department_with_an_admin_cannot_be_deleted_but_can_be_deactivated()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (departmentId, _) = await CreateDepartmentAsync(superAdmin);

        var delete = await superAdmin.Client.DeleteAsync($"/api/department/{departmentId}");
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);

        var deactivate = await superAdmin.Client.PatchAsJsonAsync(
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
        var (departmentId, adminEmail) = await CreateDepartmentAsync(superAdmin);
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

        // The super admin sees the department officer's department binding.
        var users = await superAdmin.GetAsync("/api/user");
        var userList = await users.Content.ReadFromJsonAsync<JsonElement>();
        var created = userList.EnumerateArray().Single(u => u.GetProperty("email").GetString() == officerEmail);
        Assert.Equal(departmentId, created.GetProperty("departmentId").GetInt32());
        Assert.False(created.TryGetProperty("schoolId", out _));
    }

    [Fact]
    public async Task A_department_admin_promotes_a_student_to_department_officer_in_their_department()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (departmentId, adminEmail) = await CreateDepartmentAsync(superAdmin);
        var tempPassword = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == adminEmail).Payload;
        var departmentAdmin = app.CreateSession();
        (await departmentAdmin.LoginAsync(adminEmail, tempPassword)).EnsureSuccessStatusCode();

        // A student-role account (the super admin creates it here; students are
        // admitted through applications, not direct creation).
        var studentEmail = $"stu-{Guid.NewGuid():N}@test.local";
        var createStudent = await superAdmin.Client.PostAsJsonAsync("/api/user", new
        {
            email = studentEmail,
            password = Password,
            role = Roles.Student
        });
        createStudent.EnsureSuccessStatusCode();
        var users = await superAdmin.GetAsync("/api/user");
        var studentId = (await users.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(u => u.GetProperty("email").GetString() == studentEmail)
            .GetProperty("id").GetInt32();

        var promote = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer", new { userId = studentId });
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);

        var after = await superAdmin.GetAsync("/api/user");
        var promoted = (await after.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(u => u.GetProperty("id").GetInt32() == studentId);
        Assert.Equal(departmentId, promoted.GetProperty("departmentId").GetInt32());
        Assert.Equal(Roles.DepartmentOfficer, promoted.GetProperty("role").GetString());
    }
}
