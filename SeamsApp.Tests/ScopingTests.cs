using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SeamsApp.Data;
using SeamsApp.Models;
using SeamsApp.Models.Base;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Department scoping for staff surfaces, the narrowed department officer surface,
/// and the platform-wide student view: students see every department's events and
/// may scan any department's session. Fresh factory per test.
/// </summary>
public class ScopingTests
{
    private sealed record DepartmentWorld(
        ApiSession SuperAdmin,
        ApiSession DepartmentAdmin,
        int DepartmentId,
        string DepartmentName);

    /// <summary>One department with its admin, registered by the super admin through the real flow.</summary>
    private static async Task<DepartmentWorld> CreateDepartmentWorldAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin, string departmentName)
    {
        var departmentAdminEmail = $"da-{Guid.NewGuid():N}@test.local";
        var create = await superAdmin.Client.PostAsJsonAsync("/api/department", new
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

        return new DepartmentWorld(superAdmin, departmentAdmin, departmentId, departmentName);
    }

    private static async Task<(int EventId, int AttendanceId)> CreateEventWithOpenSessionAsync(
        SeamsWebApplicationFactory app, ApiSession departmentAdmin, string title)
    {
        // The SPA sends Philippine Time date + HH:mm wall-clock times, so the fixture does too.
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, SessionTimeUtility.PhilippineTime);
        var eventResponse = await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title,
            targetYearLevels = Array.Empty<int>()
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
            date = now.ToString("yyyy-MM-dd"),
            session = "Morning",
            logType = "IN",
            startTime = now.AddMinutes(-5).ToString("HH:mm"),
            endTime = now.AddMinutes(30).ToString("HH:mm")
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

    /// <summary>Full student path: signup with any email domain, OTP verify, approve, temp-password login.</summary>
    private static async Task<ApiSession> CreateStudentAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin)
    {
        var email = $"stu-{Guid.NewGuid():N}@any-domain.example";
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin);
        var signup = await app.CreateSession().PostAsJsonAsync("/api/student-application/signup", new
        {
            firstName = "Test",
            lastName = "Student",
            email,
            schoolStudentId = $"{Random.Shared.Next(1000, 9999)}-{Random.Shared.Next(1000, 9999)}",
            yearLevelId,
            programId
        });
        signup.EnsureSuccessStatusCode();

        var otp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.Otp && e.To == email).Payload;
        (await app.CreateSession().PostAsJsonAsync("/api/auth/verify-email", new { email, code = otp }))
            .EnsureSuccessStatusCode();

        var pending = await superAdmin.GetAsync("/api/student-application/pending-applications");
        var applicationId = (await pending.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(a => a.GetProperty("email").GetString() == email)
            .GetProperty("applicationId").GetInt32();

        (await superAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null)).EnsureSuccessStatusCode();

        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.ApplicationApproved && e.To == email).Payload;
        var session = app.CreateSession();
        (await session.LoginAsync(email, temp)).EnsureSuccessStatusCode();
        return session;
    }

    [Fact]
    public async Task Department_staff_only_see_their_own_departments_events()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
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
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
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
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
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
    public async Task A_student_sees_every_department_event_groups_history_by_department_and_scans_any_of_them()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var worldA = await CreateDepartmentWorldAsync(app, superAdmin, "Dept One");
        var worldB = await CreateDepartmentWorldAsync(app, superAdmin, "Dept Two");
        var (_, sessionA) = await CreateEventWithOpenSessionAsync(app, worldA.DepartmentAdmin, "Event One");
        var (_, sessionB) = await CreateEventWithOpenSessionAsync(app, worldB.DepartmentAdmin, "Event Two");

        var student = await CreateStudentAsync(app, superAdmin);

        // Platform-wide visibility: both departments' events appear.
        var myEvents = await student.GetAsync("/api/event/my-events");
        var eventTitles = (await myEvents.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Select(e => e.GetProperty("title").GetString()).ToList();
        Assert.Contains("Event One", eventTitles);
        Assert.Contains("Event Two", eventTitles);

        // Scanning works, and history groups by the staging department.
        var qr = await worldA.DepartmentAdmin.GetAsync($"/api/attendance/{sessionA}/qr");
        var token = (await qr.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var scan = await student.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.OK, scan.StatusCode);

        var history = await student.GetAsync("/api/attendance-record/me");
        var groups = (await history.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Contains(groups, g => g.GetProperty("departmentName").GetString() == "Dept One");

        // A session staged by any other department scans the same way.
        var otherQr = await worldB.DepartmentAdmin.GetAsync($"/api/attendance/{sessionB}/qr");
        var otherToken = (await otherQr.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var otherScan = await student.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token = otherToken });
        Assert.Equal(HttpStatusCode.OK, otherScan.StatusCode);
    }

    [Fact]
    public async Task Department_less_events_never_reach_students_and_refuse_at_scan()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"Bound-{Guid.NewGuid():N}");
        await CreateEventWithOpenSessionAsync(app, world.DepartmentAdmin, "Bound Event");

        // No API door creates a department-less event/session; seed one directly
        // (legacy/corrupt shape) to prove students can neither see nor scan it.
        int departmentLessAttendanceId;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
            var now = DateTime.Now;
            var orphan = new Event
            {
                Title = "Orphan Event",
                Status = 1,
                CreatedBy = 1,
                DepartmentId = null
            };
            db.Events.Add(orphan);
            await db.SaveChangesAsync();
            var session = new Attendance
            {
                EventId = orphan.EventId,
                Title = "Orphan session",
                Date = DateOnly.FromDateTime(now),
                Session = "Morning",
                LogType = "IN",
                StartTime = TimeOnly.FromDateTime(now.AddMinutes(-5)),
                EndTime = TimeOnly.FromDateTime(now.AddMinutes(30)),
                Status = 1,
                CreatedBy = 1
            };
            db.Attendances.Add(session);
            await db.SaveChangesAsync();
            departmentLessAttendanceId = session.AttendanceId;
        }

        var student = await CreateStudentAsync(app, superAdmin);

        // Student-facing listing includes only department-bound events.
        var myEvents = await student.GetAsync("/api/event/my-events");
        var eventTitles = (await myEvents.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Select(e => e.GetProperty("title").GetString()).ToList();
        Assert.Contains("Bound Event", eventTitles);
        Assert.DoesNotContain("Orphan Event", eventTitles);

        // Scanning a department-less session is refused like an unavailable one.
        var token = AttendanceQrTokenUtility.CreateToken(
            departmentLessAttendanceId,
            "test-attendance-qr-signing-key",
            AttendanceQrTokenUtility.DefaultRotationSeconds);
        var scan = await student.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.Conflict, scan.StatusCode);
        Assert.Contains("Attendance session is not available.",
            await scan.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_session_inside_its_time_window_is_ongoing_in_the_students_history()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"Live-{Guid.NewGuid():N}");

        // The SPA sends Philippine Time date + HH:mm wall-clock times, so mirror that exactly.
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, SessionTimeUtility.PhilippineTime);
        (await world.DepartmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title = "Live Event",
            targetYearLevels = Array.Empty<int>()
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
            startTime = now.AddMinutes(-10).ToString("HH:mm"),
            endTime = now.AddMinutes(30).ToString("HH:mm")
        })).EnsureSuccessStatusCode();

        var student = await CreateStudentAsync(app, superAdmin);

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
