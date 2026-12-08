using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Department Officer is a standalone invitational account: a Department Admin invites
/// a brand-new account by email (never a converted student, no Student record attached),
/// email collisions are refused without converting anything, there is no promote/demote
/// path, and removal by the officer's own Department Admin or by the Super Admin
/// hard-deletes the account so the email can be invited afresh.
/// Fresh factory per test.
/// </summary>
public class OfficerTests
{
    private sealed record DepartmentWorld(
        ApiSession SuperAdmin,
        ApiSession DepartmentAdmin,
        int DepartmentId,
        string AdminEmail);

    /// <summary>One department with its admin logged in, registered by the super admin through the real flow.</summary>
    private static async Task<DepartmentWorld> CreateDepartmentWorldAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin, string departmentName)
    {
        var adminEmail = $"da-{Guid.NewGuid():N}@test.local";
        var create = await superAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name = departmentName,
            adminEmail
        });
        create.EnsureSuccessStatusCode();
        var departmentId = (await create.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("departmentId").GetInt32();

        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == adminEmail).Payload;
        var departmentAdmin = app.CreateSession();
        (await departmentAdmin.LoginAsync(adminEmail, temp)).EnsureSuccessStatusCode();

        return new DepartmentWorld(superAdmin, departmentAdmin, departmentId, adminEmail);
    }

    private static string TempPasswordFor(SeamsWebApplicationFactory app, string email) =>
        app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == email).Payload;

    private static async Task<int> InviteOfficerAsync(
        SeamsWebApplicationFactory app, ApiSession departmentAdmin, string officerEmail)
    {
        var invite = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer/accounts", new { email = officerEmail });
        invite.EnsureSuccessStatusCode();
        return await invite.Content.ReadFromJsonAsync<int>();
    }

    /// <summary>Creates a real student account with the given email through signup → OTP → approval.</summary>
    private static async Task<string> CreateStudentAccountAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin, string email)
    {
        var digits = string.Concat(Guid.NewGuid().ToString("N").Where(char.IsDigit));
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin);
        var signup = await app.CreateSession().PostAsJsonAsync("/api/student-application/signup", new
        {
            firstName = "Test",
            lastName = "Student",
            email,
            schoolStudentId = $"{digits[..4]}-{digits.Substring(4, 4)}",
            yearLevelId,
            programId
        });
        signup.EnsureSuccessStatusCode();

        var otp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.Otp && e.To == email).Payload;
        (await app.CreateSession().PostAsJsonAsync("/api/auth/verify-email",
            new { email, code = otp })).EnsureSuccessStatusCode();

        var pending = await superAdmin.GetAsync("/api/student-application/pending-applications");
        var applicationId = (await pending.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(a => a.GetProperty("email").GetString() == email)
            .GetProperty("applicationId").GetInt32();
        (await superAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null))
            .EnsureSuccessStatusCode();

        return app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.ApplicationApproved && e.To == email).Payload;
    }

    private static async Task<List<JsonElement>> UsersAsync(ApiSession superAdmin)
    {
        var users = await superAdmin.GetAsync("/api/user");
        users.EnsureSuccessStatusCode();
        return (await users.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
    }

    private static async Task<JsonElement?> UserByEmailAsync(ApiSession superAdmin, string email)
    {
        var users = await UsersAsync(superAdmin);
        foreach (var user in users)
        {
            if (user.GetProperty("email").GetString() == email)
                return user;
        }
        return null;
    }

    private static async Task<ApiSession> LoginAsOfficerAsync(
        SeamsWebApplicationFactory app, string officerEmail)
    {
        var officer = app.CreateSession();
        var login = await officer.LoginAsync(officerEmail, TempPasswordFor(app, officerEmail));
        login.EnsureSuccessStatusCode();
        return officer;
    }

    [Fact]
    public async Task A_department_admin_invites_a_standalone_officer_with_no_student_record()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"Inv-{Guid.NewGuid():N}");

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var officerId = await InviteOfficerAsync(app, world.DepartmentAdmin, officerEmail);

        // The emailed credentials log the officer in as a department officer...
        var officer = await LoginAsOfficerAsync(app, officerEmail);
        var me = await officer.GetAsync("/api/auth/me");
        var meBody = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Roles.DepartmentOfficer, meBody.GetProperty("role").GetString());

        // ...bound to the inviting admin's department...
        var user = await UserByEmailAsync(superAdmin, officerEmail);
        Assert.NotNull(user);
        Assert.Equal(world.DepartmentId, user.Value.GetProperty("departmentId").GetInt32());
        Assert.Equal(Roles.DepartmentOfficer, user.Value.GetProperty("role").GetString());

        // ...and no Student record is attached to the officer account.
        var students = await superAdmin.GetAsync("/api/student");
        students.EnsureSuccessStatusCode();
        var studentList = (await students.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.DoesNotContain(studentList, s => s.GetProperty("userId").GetInt32() == officerId);
        Assert.DoesNotContain(studentList, s => s.GetProperty("email").GetString() == officerEmail);

        // The officer shows up in the department's officer list.
        var officers = await world.DepartmentAdmin.GetAsync("/api/officer");
        officers.EnsureSuccessStatusCode();
        var officerList = (await officers.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Contains(officerList, o => o.GetProperty("email").GetString() == officerEmail);

        // Standalone officers carry no retained student fields on the wire.
        var listedOfficer = officerList.Single(o => o.GetProperty("email").GetString() == officerEmail);
        Assert.False(listedOfficer.TryGetProperty("firstName", out _));
        Assert.False(listedOfficer.TryGetProperty("middleName", out _));
        Assert.False(listedOfficer.TryGetProperty("lastName", out _));
        Assert.False(listedOfficer.TryGetProperty("suffix", out _));
        Assert.False(listedOfficer.TryGetProperty("schoolStudentId", out _));
        Assert.False(listedOfficer.TryGetProperty("yearLevel", out _));
        Assert.False(listedOfficer.TryGetProperty("course", out _));
        Assert.False(listedOfficer.TryGetProperty("photoUrl", out _));
    }

    [Fact]
    public async Task Inviting_an_email_that_already_belongs_to_an_account_is_refused_and_converts_nothing()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"Col-{Guid.NewGuid():N}");

        // An existing student account (arrived through the approved-application door)...
        var studentEmail = $"stu-{Guid.NewGuid():N}@test.local";
        await CreateStudentAccountAsync(app, superAdmin, studentEmail);

        // ...cannot be invited as an officer: the collision is refused...
        var refused = await world.DepartmentAdmin.Client.PostAsJsonAsync(
            "/api/officer/accounts", new { email = studentEmail });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

        // ...and the existing account is untouched (still a student, still department-less).
        var user = await UserByEmailAsync(superAdmin, studentEmail);
        Assert.NotNull(user);
        Assert.Equal(Roles.Student, user.Value.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, user.Value.GetProperty("departmentId").ValueKind);
    }

    [Fact]
    public async Task The_promote_and_demote_officer_endpoints_no_longer_exist()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"PD-{Guid.NewGuid():N}");

        // A student-role account the promote endpoint used to convert.
        var studentEmail = $"stu-{Guid.NewGuid():N}@test.local";
        await CreateStudentAccountAsync(app, superAdmin, studentEmail);
        var studentUser = await UserByEmailAsync(superAdmin, studentEmail);
        Assert.NotNull(studentUser);
        var studentId = studentUser.Value.GetProperty("id").GetInt32();

        // Promotion of an existing user is gone...
        var promote = await world.DepartmentAdmin.Client.PostAsJsonAsync(
            "/api/officer", new { userId = studentId });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, promote.StatusCode);
        var studentAfter = await UserByEmailAsync(superAdmin, studentEmail);
        Assert.NotNull(studentAfter);
        Assert.Equal(Roles.Student, studentAfter.Value.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, studentAfter.Value.GetProperty("departmentId").ValueKind);

        // ...and so is demotion of an officer back to student.
        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var officerId = await InviteOfficerAsync(app, world.DepartmentAdmin, officerEmail);
        var demote = await world.DepartmentAdmin.Client.PatchAsync($"/api/officer/{officerId}", null);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, demote.StatusCode);
        var officerAfter = await UserByEmailAsync(superAdmin, officerEmail);
        Assert.NotNull(officerAfter);
        Assert.Equal(Roles.DepartmentOfficer, officerAfter.Value.GetProperty("role").GetString());
        Assert.Equal(world.DepartmentId, officerAfter.Value.GetProperty("departmentId").GetInt32());
    }

    [Fact]
    public async Task A_department_admin_cannot_remove_another_departments_officer()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var worldA = await CreateDepartmentWorldAsync(app, superAdmin, $"A-{Guid.NewGuid():N}");
        var worldB = await CreateDepartmentWorldAsync(app, superAdmin, $"B-{Guid.NewGuid():N}");

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var officerId = await InviteOfficerAsync(app, worldA.DepartmentAdmin, officerEmail);

        // Department B's admin holds no power over department A's officer.
        var denied = await worldB.DepartmentAdmin.Client.DeleteAsync($"/api/officer/{officerId}");
        Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);

        // The officer account is untouched and can still sign in.
        var user = await UserByEmailAsync(superAdmin, officerEmail);
        Assert.NotNull(user);
        Assert.Equal(Roles.DepartmentOfficer, user.Value.GetProperty("role").GetString());
        Assert.Equal(worldA.DepartmentId, user.Value.GetProperty("departmentId").GetInt32());
        await LoginAsOfficerAsync(app, officerEmail);
    }

    [Fact]
    public async Task Removal_hard_deletes_the_officer_so_login_is_denied_and_the_email_can_be_reinvited()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"Rem-{Guid.NewGuid():N}");

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var officerId = await InviteOfficerAsync(app, world.DepartmentAdmin, officerEmail);
        var oldPassword = TempPasswordFor(app, officerEmail);
        await LoginAsOfficerAsync(app, officerEmail);

        var remove = await world.DepartmentAdmin.Client.DeleteAsync($"/api/officer/{officerId}");
        Assert.Equal(HttpStatusCode.OK, remove.StatusCode);
        Assert.Equal(officerId, await remove.Content.ReadFromJsonAsync<int>());

        // The removed officer can no longer authenticate...
        var refused = app.CreateSession();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await refused.LoginAsync(officerEmail, oldPassword)).StatusCode);

        // ...the account is gone outright (there is nothing to demote/reactivate)...
        Assert.Null(await UserByEmailAsync(superAdmin, officerEmail));
        var officers = await world.DepartmentAdmin.GetAsync("/api/officer");
        var officerList = (await officers.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.DoesNotContain(officerList, o => o.GetProperty("email").GetString() == officerEmail);

        // ...a second removal finds nobody...
        var again = await world.DepartmentAdmin.Client.DeleteAsync($"/api/officer/{officerId}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        // ...and the same email can be invited afresh as a brand-new account.
        var newOfficerId = await InviteOfficerAsync(app, world.DepartmentAdmin, officerEmail);
        Assert.NotEqual(officerId, newOfficerId);

        var newPassword = TempPasswordFor(app, officerEmail);
        Assert.NotEqual(oldPassword, newPassword);
        var officer = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK, (await officer.LoginAsync(officerEmail, newPassword)).StatusCode);

        var user = await UserByEmailAsync(superAdmin, officerEmail);
        Assert.NotNull(user);
        Assert.Equal(newOfficerId, user.Value.GetProperty("id").GetInt32());
        Assert.Equal(Roles.DepartmentOfficer, user.Value.GetProperty("role").GetString());
        Assert.Equal(world.DepartmentId, user.Value.GetProperty("departmentId").GetInt32());
    }

    [Fact]
    public async Task The_super_admin_can_remove_a_department_officer_from_any_department()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"SA-{Guid.NewGuid():N}");

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var officerId = await InviteOfficerAsync(app, world.DepartmentAdmin, officerEmail);

        var remove = await superAdmin.Client.DeleteAsync($"/api/officer/{officerId}");
        Assert.Equal(HttpStatusCode.OK, remove.StatusCode);
        Assert.Null(await UserByEmailAsync(superAdmin, officerEmail));
    }

    [Fact]
    public async Task Removal_refuses_non_officer_accounts_and_callers_outside_the_admin_seats()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"Deny-{Guid.NewGuid():N}");

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        var officerId = await InviteOfficerAsync(app, world.DepartmentAdmin, officerEmail);

        // A student account is not removable through the officer door, even by the super admin.
        var studentEmail = $"stu-{Guid.NewGuid():N}@test.local";
        var studentPassword = await CreateStudentAccountAsync(app, superAdmin, studentEmail);
        var studentUser = await UserByEmailAsync(superAdmin, studentEmail);
        Assert.NotNull(studentUser);
        var studentId = studentUser.Value.GetProperty("id").GetInt32();

        var notOfficer = await superAdmin.Client.DeleteAsync($"/api/officer/{studentId}");
        Assert.Equal(HttpStatusCode.Conflict, notOfficer.StatusCode);
        var studentAfter = await UserByEmailAsync(superAdmin, studentEmail);
        Assert.NotNull(studentAfter);
        Assert.Equal(Roles.Student, studentAfter.Value.GetProperty("role").GetString());

        // Nor may the department's own admin remove a non-officer account this way.
        var notOfficerByAdmin = await world.DepartmentAdmin.Client.DeleteAsync($"/api/officer/{studentId}");
        Assert.Equal(HttpStatusCode.Conflict, notOfficerByAdmin.StatusCode);

        // Seats below department admin never reach the operation at all.
        var officer = await LoginAsOfficerAsync(app, officerEmail);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await officer.Client.DeleteAsync($"/api/officer/{officerId}")).StatusCode);

        var student = app.CreateSession();
        (await student.LoginAsync(studentEmail, studentPassword)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await student.Client.DeleteAsync($"/api/officer/{officerId}")).StatusCode);

        // The officer survived every refused attempt.
        var user = await UserByEmailAsync(superAdmin, officerEmail);
        Assert.NotNull(user);
        Assert.Equal(Roles.DepartmentOfficer, user.Value.GetProperty("role").GetString());
    }
}
