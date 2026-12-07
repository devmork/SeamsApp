using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Department scoping for staff surfaces, the narrowed department officer surface,
/// and the school-wide student view with school-scoped scanning. Fresh factory per test.
/// </summary>
public class ScopingTests
{
    private const string Password = "Test-User123!";

    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    private sealed record DepartmentWorld(
        ApiSession SuperAdmin,
        ApiSession DepartmentAdmin,
        int SchoolId,
        int DepartmentId,
        string DepartmentName);

    /// <summary>
    /// School + one department with its admin, all through the real flows. Pass an
    /// existing world to attach the department to the same school instead.
    /// </summary>
    private static async Task<DepartmentWorld> CreateDepartmentWorldAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin, string departmentName,
        DepartmentWorld? sameSchoolAs = null)
    {
        int schoolId;
        ApiSession invitedSuperAdmin;
        if (sameSchoolAs != null)
        {
            schoolId = sameSchoolAs.SchoolId;
            invitedSuperAdmin = sameSchoolAs.SuperAdmin;
        }
        else
        {
            var invitedSuperAdminEmail = $"sa-{Guid.NewGuid():N}@test.local";
            schoolId = await app.CreateInvitedSuperAdminAsync(superAdmin, invitedSuperAdminEmail, Password);
            invitedSuperAdmin = app.CreateSession();
            (await invitedSuperAdmin.LoginAsync(invitedSuperAdminEmail, Password)).EnsureSuccessStatusCode();
        }

        var departmentAdminEmail = $"da-{Guid.NewGuid():N}@test.local";
        var create = await invitedSuperAdmin.Client.PostAsJsonAsync("/api/department", new
        {
            name = departmentName,
            adminEmail = departmentAdminEmail
        });
        create.EnsureSuccessStatusCode();
        var departmentId = (await create.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("departmentId").GetInt32();

        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == departmentAdminEmail).Payload;
        var departmentAdmin = app.CreateSession();
        (await departmentAdmin.LoginAsync(departmentAdminEmail, temp)).EnsureSuccessStatusCode();

        return new DepartmentWorld(invitedSuperAdmin, departmentAdmin, schoolId, departmentId, departmentName);
    }

    private static async Task<(int EventId, int AttendanceId)> CreateEventWithOpenSessionAsync(
        SeamsWebApplicationFactory app, ApiSession departmentAdmin, string title)
    {
        // The SPA sends naive local wall-clock times, so the fixture does too.
        var now = DateTime.Now;
        var eventResponse = await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title,
            startDate = now.AddDays(-1),
            endDate = now.AddDays(1),
            targetYearLevels = Array.Empty<string>()
        });
        eventResponse.EnsureSuccessStatusCode();

        // The create response mirrors the request DTO (no id), so read the id from the list.
        var list = await departmentAdmin.GetAsync("/api/event");
        var eventId = (await list.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(e => e.GetProperty("title").GetString() == title)
            .GetProperty("eventId").GetInt32();

        var sessionTitle = $"{title} session";
        var sessionResponse = await departmentAdmin.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title = sessionTitle,
            date = now,
            session = "Morning",
            logType = "IN",
            startTime = now.AddMinutes(-5),
            endTime = now.AddMinutes(30)
        });
        sessionResponse.EnsureSuccessStatusCode();

        // Same story: read the session id back from the event's session list.
        var sessions = await departmentAdmin.GetAsync($"/api/attendance/event/{eventId}");
        var attendanceId = (await sessions.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(s => s.GetProperty("title").GetString() == sessionTitle)
            .GetProperty("attendanceId").GetInt32();
        return (eventId, attendanceId);
    }

    /// <summary>Full student path: signup, OTP verify, approve, temp-password login.</summary>
    private static async Task<ApiSession> CreateStudentAsync(
        SeamsWebApplicationFactory app, string domain, ApiSession invitedSuperAdmin)
    {
        var email = $"stu-{Guid.NewGuid():N}@{domain}";
        var signup = await app.CreateSession().PostAsJsonAsync("/api/student-application/signup", new
        {
            firstName = "Test",
            lastName = "Student",
            email,
            schoolStudentId = $"{Random.Shared.Next(1000, 9999)}-{Random.Shared.Next(1000, 9999)}",
            yearLevel = "1",
            course = "BSIT"
        });
        signup.EnsureSuccessStatusCode();

        var otp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.Otp && e.To == email).Payload;
        (await app.CreateSession().PostAsJsonAsync("/api/auth/verify-email", new { email, code = otp }))
            .EnsureSuccessStatusCode();

        var pending = await invitedSuperAdmin.GetAsync("/api/student-application/pending-applications");
        var applicationId = (await pending.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(a => a.GetProperty("email").GetString() == email)
            .GetProperty("applicationId").GetInt32();

        (await invitedSuperAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null)).EnsureSuccessStatusCode();

        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.ApplicationApproved && e.To == email).Payload;
        var session = app.CreateSession();
        (await session.LoginAsync(email, temp)).EnsureSuccessStatusCode();
        return session;
    }

    [Fact]
    public async Task Department_staff_only_see_their_own_departments_events()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var worldA = await CreateDepartmentWorldAsync(app, superAdmin, $"A-{Guid.NewGuid():N}");
        var worldB = await CreateDepartmentWorldAsync(app, superAdmin, $"B-{Guid.NewGuid():N}");

        await CreateEventWithOpenSessionAsync(app, worldA.DepartmentAdmin, "Event A");

        var listA = await worldA.DepartmentAdmin.GetAsync("/api/event");
        var eventsA = await listA.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(eventsA.EnumerateArray(), e => e.GetProperty("title").GetString() == "Event A");

        var listB = await worldB.DepartmentAdmin.GetAsync("/api/event");
        var eventsB = await listB.Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(eventsB.EnumerateArray(), e => e.GetProperty("title").GetString() == "Event A");
    }

    [Fact]
    public async Task A_department_officer_can_list_the_sessions_of_their_departments_event()
    {
        // The reported bug: the department officer's session picker is empty although the event
        // shows in its combobox.
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"Picker-{Guid.NewGuid():N}");
        var (eventId, _) = await CreateEventWithOpenSessionAsync(app, world.DepartmentAdmin, "Picker Event");

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        (await world.DepartmentAdmin.Client.PostAsJsonAsync("/api/officer/accounts", new { email = officerEmail }))
            .EnsureSuccessStatusCode();
        var officerPassword = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == officerEmail).Payload;
        var officer = app.CreateSession();
        (await officer.LoginAsync(officerEmail, officerPassword)).EnsureSuccessStatusCode();

        // The event is visible...
        var events = await officer.GetAsync("/api/event");
        Assert.Equal(HttpStatusCode.OK, events.StatusCode);

        // ...and its sessions must be too (the QR screen's picker reads this).
        var sessions = await officer.GetAsync($"/api/attendance/event/{eventId}");
        Assert.Equal(HttpStatusCode.OK, sessions.StatusCode);
        Assert.NotEmpty((await sessions.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
    }

    [Fact]
    public async Task A_department_officer_can_display_the_qr_but_cannot_write_records_or_read_students()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"O-{Guid.NewGuid():N}");
        var (_, attendanceId) = await CreateEventWithOpenSessionAsync(app, world.DepartmentAdmin, "Officer Event");

        var officerEmail = $"off-{Guid.NewGuid():N}@test.local";
        (await world.DepartmentAdmin.Client.PostAsJsonAsync("/api/officer/accounts", new { email = officerEmail }))
            .EnsureSuccessStatusCode();
        var officerPassword = app.Email.Sent.Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == officerEmail).Payload;
        var officer = app.CreateSession();
        (await officer.LoginAsync(officerEmail, officerPassword)).EnsureSuccessStatusCode();

        // Display-only: the QR is reachable...
        Assert.Equal(HttpStatusCode.OK, (await officer.GetAsync($"/api/attendance/{attendanceId}/qr")).StatusCode);
        // ...but writes and student data are not.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await officer.Client.PostAsJsonAsync("/api/attendance-record", new { attendanceID = attendanceId, schoolStudentID = "0000-0000", status = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync("/api/student")).StatusCode);
    }

    [Fact]
    public async Task A_student_sees_every_school_event_groups_history_by_department_and_scans_only_their_school()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var worldA = await CreateDepartmentWorldAsync(app, superAdmin, "Dept One");
        var worldB = await CreateDepartmentWorldAsync(app, superAdmin, "Dept Two", sameSchoolAs: worldA);
        var (_, sessionA) = await CreateEventWithOpenSessionAsync(app, worldA.DepartmentAdmin, "Event One");
        var (_, sessionB) = await CreateEventWithOpenSessionAsync(app, worldB.DepartmentAdmin, "Event Two");

        // The two departments share one school; the student is in it.
        var schoolId = worldA.SchoolId;
        var schools = await (await superAdmin.GetAsync("/api/school"))
            .Content.ReadFromJsonAsync<JsonElement>();
        var domain = schools
            .EnumerateArray().Single(s => s.GetProperty("schoolId").GetInt32() == schoolId)
            .GetProperty("emailDomains").EnumerateArray().First().GetString()!;
        var student = await CreateStudentAsync(app, domain, worldA.SuperAdmin);

        // School-wide visibility: both departments' events appear.
        var myEvents = await student.GetAsync("/api/event/my-events");
        var eventTitles = (await myEvents.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Select(e => e.GetProperty("title").GetString()).ToList();
        Assert.Contains("Event One", eventTitles);
        Assert.Contains("Event Two", eventTitles);

        // Scanning within the school works and history groups by staging department.
        var qr = await worldA.DepartmentAdmin.GetAsync($"/api/attendance/{sessionA}/qr");
        var token = (await qr.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var scan = await student.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.OK, scan.StatusCode);

        var history = await student.GetAsync("/api/attendance-record/me");
        var groups = (await history.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Contains(groups, g => g.GetProperty("departmentName").GetString() == "Dept One");

        // A session from another school is refused.
        var other = await CreateDepartmentWorldAsync(app, superAdmin, $"Other-{Guid.NewGuid():N}");
        var (_, otherSession) = await CreateEventWithOpenSessionAsync(app, other.DepartmentAdmin, "Other Event");
        var otherQr = await other.DepartmentAdmin.GetAsync($"/api/attendance/{otherSession}/qr");
        var otherToken = (await otherQr.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var foreignScan = await student.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token = otherToken });
        Assert.Equal(HttpStatusCode.Conflict, foreignScan.StatusCode);
    }

    [Fact]
    public async Task A_session_inside_its_time_window_is_ongoing_in_the_students_history()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"Live-{Guid.NewGuid():N}");

        // The SPA sends naive local wall-clock times (no offset), so mirror that exactly.
        var now = DateTime.Now;
        (await world.DepartmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title = "Live Event",
            startDate = now.AddDays(-1),
            endDate = now.AddDays(1),
            targetYearLevels = Array.Empty<string>()
        })).EnsureSuccessStatusCode();
        var eventId = (await (await world.DepartmentAdmin.GetAsync("/api/event")).Content
                .ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(e => e.GetProperty("title").GetString() == "Live Event")
            .GetProperty("eventId").GetInt32();

        (await world.DepartmentAdmin.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title = "Live session",
            date = now.ToString("yyyy-MM-dd"),
            session = "Morning",
            logType = "IN",
            startTime = now.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm:ss"),
            endTime = now.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm:ss")
        })).EnsureSuccessStatusCode();

        var schools = await (await superAdmin.GetAsync("/api/school"))
            .Content.ReadFromJsonAsync<JsonElement>();
        var domain = schools
            .EnumerateArray().Single(s => s.GetProperty("schoolId").GetInt32() == world.SchoolId)
            .GetProperty("emailDomains").EnumerateArray().First().GetString()!;
        var student = await CreateStudentAsync(app, domain, world.SuperAdmin);

        var history = await student.GetAsync("/api/attendance-record/me");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var sessions = (await history.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .SelectMany(g => g.GetProperty("sessions").EnumerateArray())
            .ToList();
        var live = Assert.Single(sessions);
        Assert.Equal(3, live.GetProperty("status").GetInt32()); // 3 = ongoing
    }
}
