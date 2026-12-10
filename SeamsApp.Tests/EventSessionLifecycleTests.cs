using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SeamsApp.Data;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Session date/time contract: a session carries a calendar <c>Date</c> and
/// <c>StartTime</c>/<c>EndTime</c> times-of-day in Philippine Time (Asia/Manila,
/// UTC+8). The server converts them to UTC instants, so status and scans must
/// not depend on the server machine's timezone. Events carry no dates.
/// Payloads mirror the SPA exactly: <c>date = "yyyy-MM-dd"</c>,
/// <c>startTime/endTime = "HH:mm"</c>.
/// </summary>
public class EventSessionLifecycleTests
{
    [Fact]
    public async Task Sessions_can_be_added_on_any_date_but_end_must_follow_start()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var eventId = await CreateEventAsync(departmentAdmin, "Dateless event");

        // No event end date exists to guard against: past and future sessions are allowed.
        var past = await CreateSessionAsync(departmentAdmin, eventId, "Past session", "2020-01-01", "08:00", "09:00");
        var future = await CreateSessionAsync(departmentAdmin, eventId, "Future session", "2030-01-01", "08:00", "09:00");
        Assert.NotEqual(past, future);
        Assert.Equal(2, (await SessionsForEventAsync(departmentAdmin, eventId)).Count);

        // End time must be after start time on the same date.
        var rejected = await CreateSessionRequestAsync(departmentAdmin, eventId, "Bad session", "2026-06-15", "10:00", "10:00");
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(2, (await SessionsForEventAsync(departmentAdmin, eventId)).Count);
    }

    [Fact]
    public async Task Sessions_carry_no_period_property_on_create_update_qr_or_history_payloads()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var eventId = await CreateEventAsync(departmentAdmin, "Period-free event");
        var student = await app.LoginAsRoleAsync(Roles.Student);

        // Pin the clock inside the session window (09:00 Manila = 01:00 UTC)
        // so the QR code issues and the history mark reads as ongoing.
        app.Clock.SetUtcTime(new DateTimeOffset(2026, 6, 15, 1, 0, 0, TimeSpan.Zero));

        // Create WITHOUT any period field: must succeed, and Log Type (separate
        // operational state) still round-trips.
        var createResponse = await departmentAdmin.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title = "Day 1 Morning Registration",
            date = "2026-06-15",
            logType = "IN",
            startTime = "08:00",
            endTime = "10:00"
        });
        createResponse.EnsureSuccessStatusCode();
        var created = await createResponse.Content.ReadFromJsonAsync<JsonElement>();
        AssertNoPeriodProperty(created);
        Assert.Equal("IN", created.GetProperty("logType").GetString());

        var listed = (await SessionsForEventAsync(departmentAdmin, eventId))
            .Single(s => s.GetProperty("title").GetString() == "Day 1 Morning Registration");
        AssertNoPeriodProperty(listed);
        Assert.Equal("IN", listed.GetProperty("logType").GetString());
        var sessionId = listed.GetProperty("attendanceId").GetInt32();

        // Update also carries no period field and answers period-free.
        var updateResponse = await departmentAdmin.Client.PutAsJsonAsync($"/api/attendance/{sessionId}", new
        {
            title = "Day 1 Morning Registration (edited)",
            date = "2026-06-15",
            logType = "IN",
            startTime = "08:00",
            endTime = "10:00"
        });
        updateResponse.EnsureSuccessStatusCode();
        var updated = await updateResponse.Content.ReadFromJsonAsync<JsonElement>();
        AssertNoPeriodProperty(updated);
        Assert.Equal("IN", updated.GetProperty("logType").GetString());

        // QR payload carries no period.
        var qrResponse = await departmentAdmin.GetAsync($"/api/attendance/{sessionId}/qr");
        qrResponse.EnsureSuccessStatusCode();
        AssertNoPeriodProperty(await qrResponse.Content.ReadFromJsonAsync<JsonElement>());

        // Student history session mark carries no period and still reads ongoing.
        var historyResponse = await student.GetAsync("/api/attendance-record/me");
        historyResponse.EnsureSuccessStatusCode();
        var mark = (await historyResponse.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .SelectMany(group => group.GetProperty("sessions").EnumerateArray())
            .Single(s => s.GetProperty("attendanceId").GetInt32() == sessionId);
        AssertNoPeriodProperty(mark);
        Assert.Equal(3, mark.GetProperty("status").GetInt32()); // 3 = ongoing
    }

    private static void AssertNoPeriodProperty(JsonElement payload) =>
        Assert.False(
            payload.EnumerateObject().Any(p =>
                string.Equals(p.Name, "session", StringComparison.OrdinalIgnoreCase)),
            "payload still carries a period ('session') property");

    [Fact]
    public async Task Student_status_qr_and_scans_follow_philippine_wall_clock_not_server_timezone()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var eventId = await CreateEventAsync(departmentAdmin, "Timed event");
        var student = await app.LoginAsRoleAsync(Roles.Student);

        const string date = "2026-06-15";
        // 09:00 in Manila (UTC+8) is 01:00 UTC. Pinning the server clock to UTC
        // reproduces a UTC-configured host: wall-clock payloads must still be
        // read as Manila times, so the 08:00-10:00 session is ongoing.
        app.Clock.SetUtcTime(new DateTimeOffset(2026, 6, 15, 1, 0, 0, TimeSpan.Zero));

        var recordedSession = await CreateSessionAsync(departmentAdmin, eventId, "Recorded", date, "08:00", "10:00");
        var endingSession = await CreateSessionAsync(departmentAdmin, eventId, "Ends at nine", date, "07:00", "09:00");
        var startsNowSession = await CreateSessionAsync(departmentAdmin, eventId, "Starts at nine", date, "09:00", "11:00");
        var upcomingSession = await CreateSessionAsync(departmentAdmin, eventId, "Later", date, "12:00", "13:00");

        // A token for the ending session, minted while it is still ongoing;
        // it must stop working for scans once the end arrives.
        app.Clock.SetUtcTime(new DateTimeOffset(2026, 6, 15, 0, 59, 30, TimeSpan.Zero)); // 08:59:30 Manila
        var endingToken = await QrTokenAsync(departmentAdmin, endingSession);

        app.Clock.SetUtcTime(new DateTimeOffset(2026, 6, 15, 1, 0, 0, TimeSpan.Zero)); // 09:00 Manila
        var recordedToken = await QrTokenAsync(departmentAdmin, recordedSession);
        var startsNowToken = await QrTokenAsync(departmentAdmin, startsNowSession);

        // Inclusive start, exclusive end for student status (2 upcoming, 3 ongoing, 0 absent).
        Assert.Equal(3, await StudentStatusAsync(student, recordedSession));
        Assert.Equal(0, await StudentStatusAsync(student, endingSession));
        Assert.Equal(3, await StudentStatusAsync(student, startsNowSession));
        Assert.Equal(2, await StudentStatusAsync(student, upcomingSession));

        // QR codes are only issued inside the session window.
        Assert.Equal(HttpStatusCode.NotFound,
            (await departmentAdmin.GetAsync($"/api/attendance/{upcomingSession}/qr")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await departmentAdmin.GetAsync($"/api/attendance/{endingSession}/qr")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await student.Client.PostAsJsonAsync(
            "/api/attendance-record/scan", new { token = recordedToken })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await student.Client.PostAsJsonAsync(
            "/api/attendance-record/scan", new { token = startsNowToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await student.Client.PostAsJsonAsync(
            "/api/attendance-record/scan", new { token = endingToken })).StatusCode);

        // The recorded session stays Present after it ends; ended ones stay visible to students.
        app.Clock.SetUtcTime(new DateTimeOffset(2026, 6, 15, 3, 0, 0, TimeSpan.Zero)); // 11:00 Manila
        Assert.Equal(1, await StudentStatusAsync(student, recordedSession));
        Assert.Equal(1, await StudentStatusAsync(student, startsNowSession));
    }

    [Fact]
    public async Task Sessionless_events_appear_in_student_history_with_no_sessions_and_no_date()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var student = await app.LoginAsRoleAsync(Roles.Student);

        var bareEventId = await CreateEventAsync(departmentAdmin, "Bare event");
        var datedEventId = await CreateEventAsync(departmentAdmin, "Dated event");
        await CreateSessionAsync(departmentAdmin, datedEventId, "Dated session", "2026-06-15", "08:00", "09:00");

        // A sessionless event targeted at a different year level stays hidden.
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var otherYearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        (await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title = "Other year level event",
            targetYearLevels = new[] { otherYearLevelId }
        })).EnsureSuccessStatusCode();

        var response = await student.GetAsync("/api/attendance-record/me");
        response.EnsureSuccessStatusCode();
        var groups = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();

        Assert.Equal(2, groups.Count);
        var titles = groups.Select(g => g.GetProperty("eventTitle").GetString()).ToList();
        Assert.Contains("Bare event", titles);
        Assert.DoesNotContain("Other year level event", titles);

        // Dated groups come first (newest first); the sessionless group is last.
        Assert.Equal("Dated event", groups[0].GetProperty("eventTitle").GetString());
        var datedSession = groups[0].GetProperty("sessions").EnumerateArray().Single();
        Assert.Equal("2026-06-15", datedSession.GetProperty("date").GetString());
        var bare = groups.Single(g => g.GetProperty("eventId").GetInt32() == bareEventId);
        Assert.Equal(JsonValueKind.Null, bare.GetProperty("date").ValueKind);
        Assert.Empty(bare.GetProperty("sessions").EnumerateArray());
    }

    [Fact]
    public async Task Empty_session_scan_feed_returns_empty_list_not_404()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var eventId = await CreateEventAsync(departmentAdmin, "Scanned event");
        var sessionId = await CreateSessionAsync(
            departmentAdmin, eventId, "Quiet session", "2026-06-15", "08:00", "10:00");

        // The officer monitor polls this feed every few seconds; a session
        // with no scans yet is a normal empty list, not a missing resource.
        var officer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);
        var response = await officer.GetAsync($"/api/attendance-record/attendance/{sessionId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var records = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray();
        Assert.Empty(records);
    }

    [Fact]
    public async Task Event_list_includes_session_count_without_expanding()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var countedId = await CreateEventAsync(departmentAdmin, "Counted event");
        await CreateSessionAsync(departmentAdmin, countedId, "First session", "2026-06-15", "08:00", "09:00");
        await CreateSessionAsync(departmentAdmin, countedId, "Second session", "2026-06-15", "10:00", "11:00");
        var emptyId = await CreateEventAsync(departmentAdmin, "Countless event");

        // The admin event list shows the count in the card header before any
        // drawer fetch, so list/detail payloads carry it.
        var events = (await (await departmentAdmin.GetAsync("/api/event"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();

        Assert.Equal(2, events.Single(e => e.GetProperty("eventId").GetInt32() == countedId)
            .GetProperty("sessionCount").GetInt32());
        Assert.Equal(0, events.Single(e => e.GetProperty("eventId").GetInt32() == emptyId)
            .GetProperty("sessionCount").GetInt32());
    }

    [Fact]
    public async Task Sessions_for_event_with_none_returns_empty_list_not_404()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var eventId = await CreateEventAsync(departmentAdmin, "Sessionless event");

        // The event drawer fetches sessions on expand; an event with no
        // sessions yet is a normal empty list, not a missing resource.
        var response = await departmentAdmin.GetAsync($"/api/attendance/event/{eventId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sessions = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray();
        Assert.Empty(sessions);

        // Control: an event WITH a session still returns it.
        await CreateSessionAsync(departmentAdmin, eventId, "Only session", "2026-06-15", "08:00", "10:00");
        var populated = await departmentAdmin.GetAsync($"/api/attendance/event/{eventId}");
        populated.EnsureSuccessStatusCode();
        var only = (await populated.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray();
        Assert.Single(only);
    }

    [Fact]
    public async Task Scan_timestamps_are_serialized_as_utc_instants()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var eventId = await CreateEventAsync(departmentAdmin, "Timed scans");
        var sessionId = await CreateSessionAsync(
            departmentAdmin, eventId, "Evening session", "2026-06-15", "08:00", "23:59");

        // A scan taken at 15:43 UTC (23:43 in Manila). SQL Server's datetime2
        // drops DateTime.Kind on roundtrip, so seed the shape production rows
        // actually have on read: an Unspecified-kind UTC wall clock.
        await app.LoginAsRoleAsync(Roles.Student);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
            db.AttendanceRecords.Add(new AttendanceRecord
            {
                AttendanceID = sessionId,
                SchoolStudentID = db.Students.Single().SchoolStudentId,
                Status = 1,
                Timestamp = new DateTime(2026, 6, 15, 15, 43, 0, DateTimeKind.Unspecified)
            });
            await db.SaveChangesAsync();
        }

        var response = await departmentAdmin.GetAsync($"/api/attendance-record/attendance/{sessionId}");
        response.EnsureSuccessStatusCode();
        var record = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single();
        var timestamp = record.GetProperty("timestamp").GetString()!;

        // The payload must carry its UTC zoning; a naive string is parsed by
        // browsers as local time and displays 8 hours early in Manila.
        Assert.True(
            timestamp.EndsWith("Z", StringComparison.Ordinal)
            || timestamp.EndsWith("+00:00", StringComparison.Ordinal),
            $"timestamp '{timestamp}' has no UTC designator");
        var parsed = DateTimeOffset.Parse(timestamp);
        Assert.Equal(TimeSpan.Zero, parsed.Offset);
        Assert.Equal(new DateTime(2026, 6, 15, 15, 43, 0, DateTimeKind.Utc), parsed.UtcDateTime);
    }

    private static async Task<int> CreateEventAsync(ApiSession departmentAdmin, string title)
    {
        (await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title,
            targetYearLevels = Array.Empty<int>()
        })).EnsureSuccessStatusCode();

        var events = (await (await departmentAdmin.GetAsync("/api/event"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray();
        return events.Single(e => e.GetProperty("title").GetString() == title)
            .GetProperty("eventId").GetInt32();
    }

    private static async Task<HttpResponseMessage> CreateSessionRequestAsync(
        ApiSession departmentAdmin,
        int eventId,
        string title,
        string date,
        string startTime,
        string endTime) =>
        await departmentAdmin.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title,
            date,
            logType = "IN",
            startTime,
            endTime
        });

    private static async Task<int> CreateSessionAsync(
        ApiSession departmentAdmin,
        int eventId,
        string title,
        string date,
        string startTime,
        string endTime)
    {
        (await CreateSessionRequestAsync(departmentAdmin, eventId, title, date, startTime, endTime))
            .EnsureSuccessStatusCode();
        var sessions = await SessionsForEventAsync(departmentAdmin, eventId);
        return GetAttendanceId(sessions.Single(s => s.GetProperty("title").GetString() == title));
    }

    private static async Task<List<JsonElement>> SessionsForEventAsync(
        ApiSession departmentAdmin, int eventId)
    {
        var response = await departmentAdmin.GetAsync($"/api/attendance/event/{eventId}");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
    }

    private static int GetAttendanceId(JsonElement session) =>
        session.GetProperty("attendanceId").GetInt32();

    private static async Task<string> QrTokenAsync(ApiSession departmentAdmin, int attendanceId)
    {
        var response = await departmentAdmin.GetAsync($"/api/attendance/{attendanceId}/qr");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
    }

    private static async Task<int> StudentStatusAsync(ApiSession student, int attendanceId)
    {
        var response = await student.GetAsync("/api/attendance-record/me");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .SelectMany(group => group.GetProperty("sessions").EnumerateArray())
            .Single(session => session.GetProperty("attendanceId").GetInt32() == attendanceId)
            .GetProperty("status").GetInt32();
    }
}
