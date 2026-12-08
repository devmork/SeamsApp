using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// One-door account rules (#48): there is no generic user-creation endpoint —
/// students arrive only via approved applications, department admins only via
/// department registration, officers only via Department Admin invitation, and
/// the Super Admin seat is the single seeded account. Role assignment
/// is Super-Admin-only, leaves exactly one role via the replace mechanism, and
/// cannot reintroduce the deleted student↔officer transitions or convert an
/// existing account into another seat. Only the Super Admin deactivates or
/// reactivates accounts (any account except itself); a Department Admin
/// deactivates nobody.
/// </summary>
public class AccountRulesTests
{
    private const string Password = "Test-User123!";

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

    private static async Task<JsonElement> UserAsync(ApiSession superAdmin, string email)
    {
        var user = await UserByEmailAsync(superAdmin, email);
        Assert.NotNull(user);
        return user.Value;
    }

    private static async Task<int> UserIdByEmailAsync(ApiSession superAdmin, string email)
    {
        var user = await UserByEmailAsync(superAdmin, email);
        Assert.NotNull(user);
        return user.Value.GetProperty("id").GetInt32();
    }

    /// <summary>Registers a department through the real door; returns its admin's id and session.</summary>
    private static async Task<(int DepartmentId, string AdminEmail, ApiSession DepartmentAdmin)>
        CreateDepartmentAsync(SeamsWebApplicationFactory app, ApiSession superAdmin)
    {
        var adminEmail = $"da-{Guid.NewGuid():N}@test.local";
        var create = await superAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name = $"Dept-{Guid.NewGuid():N}",
            adminEmail
        });
        create.EnsureSuccessStatusCode();
        var departmentId = (await create.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("departmentId").GetInt32();

        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == adminEmail).Payload;
        var session = app.CreateSession();
        (await session.LoginAsync(adminEmail, temp)).EnsureSuccessStatusCode();
        return (departmentId, adminEmail, session);
    }

    /// <summary>Invites an officer through the real door; returns the officer id, email and temp password.</summary>
    private static async Task<(int OfficerId, string Email, string TempPassword)> InviteOfficerAsync(
        SeamsWebApplicationFactory app, ApiSession departmentAdmin)
    {
        var email = $"off-{Guid.NewGuid():N}@test.local";
        var invite = await departmentAdmin.Client.PostAsJsonAsync("/api/officer/accounts", new { email });
        invite.EnsureSuccessStatusCode();
        var officerId = await invite.Content.ReadFromJsonAsync<int>();
        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == email).Payload;
        return (officerId, email, temp);
    }

    /// <summary>Creates a real student through signup → OTP → Super Admin approval.</summary>
    private static async Task<(string Email, string TempPassword)> CreateStudentAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin)
    {
        var email = $"stu-{Guid.NewGuid():N}@any-domain.example";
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

        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.ApplicationApproved && e.To == email).Payload;
        return (email, temp);
    }

    [Fact]
    public async Task There_is_no_generic_user_creation_path_for_any_role()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (departmentId, _, _) = await CreateDepartmentAsync(app, superAdmin);

        var attempts = new[]
        {
            Roles.Student,
            Roles.DepartmentAdmin,
            Roles.DepartmentOfficer,
            Roles.SuperAdmin
        };

        foreach (var role in attempts)
        {
            var email = $"gen-{Guid.NewGuid():N}@test.local";
            var create = await superAdmin.Client.PostAsJsonAsync("/api/user", new
            {
                email,
                password = Password,
                role,
                departmentId
            });

            // The generic creation endpoint is gone: no door can mint these seats.
            Assert.Equal(HttpStatusCode.MethodNotAllowed, create.StatusCode);
            Assert.Null(await UserByEmailAsync(superAdmin, email));
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await app.CreateSession().LoginAsync(email, Password)).StatusCode);
        }
    }

    [Fact]
    public async Task The_super_admin_seat_cannot_be_assigned_or_stripped()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // No existing account can be given the super admin seat.
        var (studentEmail, _) = await CreateStudentAsync(app, superAdmin);
        var studentId = await UserIdByEmailAsync(superAdmin, studentEmail);
        var assignSeat = await superAdmin.Client.PostAsJsonAsync(
            $"/api/user/{studentId}/roles", new { role = Roles.SuperAdmin });
        Assert.Equal(HttpStatusCode.Conflict, assignSeat.StatusCode);
        Assert.Equal(Roles.Student,
            (await UserAsync(superAdmin, studentEmail)).GetProperty("role").GetString());

        // And no role assignment may strip the seat from the seeded account itself:
        // assigning an ordinary role to the super admin target is refused outright.
        var me = await superAdmin.GetAsync("/api/auth/me");
        var superAdminId = (await me.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("userId").GetInt32();
        var stripSeat = await superAdmin.Client.PostAsJsonAsync(
            $"/api/user/{superAdminId}/roles", new { role = Roles.Student });
        Assert.Equal(HttpStatusCode.Conflict, stripSeat.StatusCode);
        var body = await stripSeat.Content.ReadAsStringAsync();
        Assert.Contains("super admin", body, StringComparison.OrdinalIgnoreCase);

        // The seat survived: still listed as super admin and still able to administer.
        var users = await UsersAsync(superAdmin);
        Assert.Equal(Roles.SuperAdmin,
            users.Single(u => u.GetProperty("id").GetInt32() == superAdminId).GetProperty("role").GetString());
    }

    [Fact]
    public async Task Role_assignment_cannot_reintroduce_deleted_transitions()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (_, adminEmail, departmentAdmin) = await CreateDepartmentAsync(app, superAdmin);
        var departmentAdminId = await UserIdByEmailAsync(superAdmin, adminEmail);
        var (studentEmail, _) = await CreateStudentAsync(app, superAdmin);
        var studentId = await UserIdByEmailAsync(superAdmin, studentEmail);
        var (officerId, officerEmail, _) = await InviteOfficerAsync(app, departmentAdmin);

        async Task AssertAssignRefused(int userId, string role)
        {
            var assign = await superAdmin.Client.PostAsJsonAsync(
                $"/api/user/{userId}/roles", new { role });
            Assert.Equal(HttpStatusCode.Conflict, assign.StatusCode);
        }

        // No student↔officer promotion/demotion through the generic role endpoint.
        await AssertAssignRefused(studentId, Roles.DepartmentOfficer);
        await AssertAssignRefused(officerId, Roles.Student);

        // No conversion into a department admin (that seat is born only with a
        // department registration) and no other cross-seat conversion.
        await AssertAssignRefused(studentId, Roles.DepartmentAdmin);
        await AssertAssignRefused(departmentAdminId, Roles.Student);
        await AssertAssignRefused(departmentAdminId, Roles.DepartmentOfficer);

        // Every account kept its original single role.
        Assert.Equal(Roles.Student,
            (await UserAsync(superAdmin, studentEmail)).GetProperty("role").GetString());
        Assert.Equal(Roles.DepartmentOfficer,
            (await UserAsync(superAdmin, officerEmail)).GetProperty("role").GetString());
        Assert.Equal(Roles.DepartmentAdmin,
            (await UserAsync(superAdmin, adminEmail)).GetProperty("role").GetString());

        // Re-assigning an account its current role succeeds and still leaves
        // exactly that one role (the replace-role mechanism).
        var sameRole = await superAdmin.Client.PostAsJsonAsync(
            $"/api/user/{officerId}/roles", new { role = Roles.DepartmentOfficer });
        Assert.Equal(HttpStatusCode.OK, sameRole.StatusCode);
        Assert.Equal(Roles.DepartmentOfficer,
            (await UserAsync(superAdmin, officerEmail)).GetProperty("role").GetString());

        // Role removal no longer exists: attempting it cannot leave an account
        // role-less, and the assign side still refuses every conversion (each
        // seat has its own single creation door).
        var (secondStudentEmail, _) = await CreateStudentAsync(app, superAdmin);
        var secondStudentId = await UserIdByEmailAsync(superAdmin, secondStudentEmail);
        var remove = await superAdmin.Client.DeleteAsync(
            $"/api/user/{secondStudentId}/roles/{Roles.Student}");
        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        Assert.Equal(Roles.Student,
            (await UserAsync(superAdmin, secondStudentEmail)).GetProperty("role").GetString());

        await AssertAssignRefused(secondStudentId, Roles.DepartmentOfficer);

        // Re-assigning the account's current role remains the allowed no-op.
        var sameRoleStudent = await superAdmin.Client.PostAsJsonAsync(
            $"/api/user/{secondStudentId}/roles", new { role = Roles.Student });
        Assert.Equal(HttpStatusCode.OK, sameRoleStudent.StatusCode);
        Assert.Equal(Roles.Student,
            (await UserAsync(superAdmin, secondStudentEmail)).GetProperty("role").GetString());
    }

    [Fact]
    public async Task The_super_admin_deactivates_and_reactivates_any_account_except_itself()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // A student (created through the application door).
        var (studentEmail, studentPassword) = await CreateStudentAsync(app, superAdmin);
        var studentId = await UserIdByEmailAsync(superAdmin, studentEmail);

        var deactivateStudent = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{studentId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.OK, deactivateStudent.StatusCode);
        Assert.Equal(0, (await deactivateStudent.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("isActive").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateSession().LoginAsync(studentEmail, studentPassword)).StatusCode);

        var reactivateStudent = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{studentId}/status", new { active = 1 });
        Assert.Equal(HttpStatusCode.OK, reactivateStudent.StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await app.CreateSession().LoginAsync(studentEmail, studentPassword)).StatusCode);

        // A department admin (created through department registration).
        var (_, adminEmail, _) = await CreateDepartmentAsync(app, superAdmin);
        var adminPassword = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == adminEmail).Payload;
        var adminId = await UserIdByEmailAsync(superAdmin, adminEmail);

        Assert.Equal(HttpStatusCode.OK, (await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{adminId}/status", new { active = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateSession().LoginAsync(adminEmail, adminPassword)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{adminId}/status", new { active = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await app.CreateSession().LoginAsync(adminEmail, adminPassword)).StatusCode);
    }

    [Fact]
    public async Task The_super_admin_cannot_deactivate_itself_and_the_error_says_so()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var me = await superAdmin.GetAsync("/api/auth/me");
        var myId = (await me.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("userId").GetInt32();

        var self = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{myId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
        var body = await self.Content.ReadAsStringAsync();
        Assert.Contains("cannot deactivate your own", body, StringComparison.OrdinalIgnoreCase);

        // The seat is untouched and still administers.
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/user")).StatusCode);
    }

    [Fact]
    public async Task A_department_admin_cannot_deactivate_or_reactivate_any_account()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (_, _, departmentAdmin) = await CreateDepartmentAsync(app, superAdmin);

        var (studentEmail, studentPassword) = await CreateStudentAsync(app, superAdmin);
        var studentId = await UserIdByEmailAsync(superAdmin, studentEmail);

        // Deactivation is denied...
        var deniedDeactivate = await departmentAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{studentId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.Forbidden, deniedDeactivate.StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await app.CreateSession().LoginAsync(studentEmail, studentPassword)).StatusCode);

        // ...as is reactivation after the super admin deactivates the account.
        (await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{studentId}/status", new { active = 0 })).EnsureSuccessStatusCode();
        var deniedReactivate = await departmentAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{studentId}/status", new { active = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, deniedReactivate.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateSession().LoginAsync(studentEmail, studentPassword)).StatusCode);

        // The department admin cannot touch its own status or the super admin's either.
        var me = await departmentAdmin.GetAsync("/api/auth/me");
        var myId = (await me.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("userId").GetInt32();
        Assert.Equal(HttpStatusCode.Forbidden, (await departmentAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{myId}/status", new { active = 0 })).StatusCode);

        var superMe = await superAdmin.GetAsync("/api/auth/me");
        var superId = (await superMe.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("userId").GetInt32();
        Assert.Equal(HttpStatusCode.Forbidden, (await departmentAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{superId}/status", new { active = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync("/api/user")).StatusCode);
    }
}
