using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// The coordinated four-role release journey (SeamsApp#49), walked end to end in one
/// fresh database through the real HTTP doors: seeded Super Admin → department +
/// admin → event + session → invited Department Officer displays the QR → a student
/// with a non-institutional email applies, verifies by OTP, is approved by the Super
/// Admin, logs in and scans to a present record grouped by the staging department →
/// Super Admin deactivate/reactivate and self-deactivation refusal → Department
/// Admin removes the officer and re-invites the same email. Legacy school,
/// subscription, and domain endpoints must answer 404 throughout.
/// </summary>
public class ReleaseJourneyTests
{
    [Fact]
    public async Task Fresh_database_four_role_journey_works_end_to_end()
    {
        var factory = new SeamsWebApplicationFactory();
        using var app = factory;
        await app.InitializeAsync();

        // 1. Seeded Super Admin (from configuration) logs in.
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var myId = (await (await superAdmin.GetAsync("/api/auth/me"))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetInt32();
        var me = await superAdmin.GetAsync("/api/auth/me");
        Assert.Equal(Roles.SuperAdmin,
            (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString());

        // 2. Super Admin registers a department and its admin in one step.
        const string departmentName = "Journey Department";
        var departmentAdminEmail = $"journey-da-{Guid.NewGuid():N}@test.local";
        var createDepartment = await superAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name = departmentName,
            adminEmail = departmentAdminEmail
        });
        createDepartment.EnsureSuccessStatusCode();
        var departmentId = (await createDepartment.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("departmentId").GetInt32();
        Assert.True(departmentId > 0);

        // 3. Department Admin logs in with the emailed temporary password.
        var departmentAdminTemp = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == departmentAdminEmail).Payload;
        var departmentAdmin = app.CreateSession();
        (await departmentAdmin.LoginAsync(departmentAdminEmail, departmentAdminTemp))
            .EnsureSuccessStatusCode();

        // 4. Department Admin creates an event and an open session.
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, SessionTimeUtility.PhilippineTime);
        const string eventTitle = "Journey Event";
        (await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title = eventTitle,
            targetYearLevels = Array.Empty<int>()
        })).EnsureSuccessStatusCode();
        var eventId = (await (await departmentAdmin.GetAsync("/api/event"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(e => e.GetProperty("title").GetString() == eventTitle)
            .GetProperty("eventId").GetInt32();

        const string sessionTitle = "Journey session";
        (await departmentAdmin.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title = sessionTitle,
            date = now.ToString("yyyy-MM-dd"),
            session = "Morning",
            logType = "IN",
            startTime = now.AddMinutes(-5).ToString("HH:mm"),
            endTime = now.AddMinutes(30).ToString("HH:mm")
        })).EnsureSuccessStatusCode();
        var attendanceId = (await (await departmentAdmin.GetAsync($"/api/attendance/event/{eventId}"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(s => s.GetProperty("title").GetString() == sessionTitle)
            .GetProperty("attendanceId").GetInt32();

        // 5. Department Admin invites a Department Officer by email.
        var officerEmail = $"journey-officer-{Guid.NewGuid():N}@test.local";
        var invite = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer/accounts", new { email = officerEmail });
        invite.EnsureSuccessStatusCode();
        var officerId = await invite.Content.ReadFromJsonAsync<int>();
        var officerTemp = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == officerEmail).Payload;
        var officer = app.CreateSession();
        (await officer.LoginAsync(officerEmail, officerTemp)).EnsureSuccessStatusCode();

        // 6. The officer displays the session QR.
        var qr = await officer.GetAsync($"/api/attendance/{attendanceId}/qr");
        Assert.Equal(HttpStatusCode.OK, qr.StatusCode);
        var token = (await qr.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));

        // 7. A student applies with a non-institutional email, verifies by OTP,
        //    and is approved by the Super Admin.
        var studentEmail = $"journey-student-{Guid.NewGuid():N}@totally-unregistered.example";
        var digits = string.Concat(Guid.NewGuid().ToString("N").Where(char.IsDigit));
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin);
        (await app.CreateSession().PostAsJsonAsync("/api/student-application/signup", new
        {
            firstName = "Journey",
            lastName = "Student",
            email = studentEmail,
            schoolStudentId = $"{digits[..4]}-{digits.Substring(4, 4)}",
            yearLevelId,
            programId
        })).EnsureSuccessStatusCode();

        var otp = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.Otp && e.To == studentEmail).Payload;
        (await app.CreateSession().PostAsJsonAsync("/api/auth/verify-email",
            new { email = studentEmail, code = otp })).EnsureSuccessStatusCode();

        var applicationId = (await (await superAdmin.GetAsync(
                "/api/student-application/pending-applications"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(a => a.GetProperty("email").GetString() == studentEmail)
            .GetProperty("applicationId").GetInt32();
        (await superAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null))
            .EnsureSuccessStatusCode();

        // 8. The approved student logs in and scans the officer's QR to present.
        var studentTemp = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.ApplicationApproved && e.To == studentEmail).Payload;
        var student = app.CreateSession();
        (await student.LoginAsync(studentEmail, studentTemp)).EnsureSuccessStatusCode();
        var scan = await student.Client.PostAsJsonAsync(
            "/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.OK, scan.StatusCode);

        // 9. History shows the present record grouped by the staging department.
        var history = (await (await student.GetAsync("/api/attendance-record/me"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        var journeyGroup = Assert.Single(history,
            g => g.GetProperty("departmentName").GetString() == departmentName);
        var journeySession = Assert.Single(
            journeyGroup.GetProperty("sessions").EnumerateArray(),
            s => s.GetProperty("attendanceId").GetInt32() == attendanceId);
        Assert.Equal(1, journeySession.GetProperty("status").GetInt32()); // 1 = present

        // 10. Super Admin deactivates and reactivates another account (the officer),
        //     and is refused deactivating itself.
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateSession().LoginAsync(officerEmail, officerTemp)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await app.CreateSession().LoginAsync(officerEmail, officerTemp)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{myId}/status", new { active = 0 })).StatusCode);

        // 11. Department Admin removes the officer; the old login is denied and the
        //     same email can be invited afresh.
        Assert.Equal(HttpStatusCode.OK,
            (await departmentAdmin.Client.DeleteAsync($"/api/officer/{officerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateSession().LoginAsync(officerEmail, officerTemp)).StatusCode);

        var reinvite = await departmentAdmin.Client.PostAsJsonAsync(
            "/api/officer/accounts", new { email = officerEmail });
        reinvite.EnsureSuccessStatusCode();
        var newOfficerId = await reinvite.Content.ReadFromJsonAsync<int>();
        Assert.NotEqual(officerId, newOfficerId);
        var newOfficerTemp = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == officerEmail).Payload;
        Assert.Equal(HttpStatusCode.OK,
            (await app.CreateSession().LoginAsync(officerEmail, newOfficerTemp)).StatusCode);

        // 12. No school, subscription, or domain endpoint remains reachable.
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.GetAsync("/api/school")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.GetAsync("/api/school/1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.Client.PostAsJsonAsync("/api/school", new
        {
            name = "Nope",
            emailDomains = new[] { "nope.local" },
            adminEmail = $"nope-{Guid.NewGuid():N}@test.local"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.Client.PatchAsJsonAsync(
            "/api/school/1/subscription", new { status = "suspended" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.Client.PatchAsJsonAsync(
            "/api/school/1/active", new { active = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.Client.PostAsJsonAsync(
            "/api/school/1/invitation", new { email = $"nope-{Guid.NewGuid():N}@test.local" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.GetAsync("/api/subscription")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.GetAsync("/api/school-email-domain")).StatusCode);
    }
}
