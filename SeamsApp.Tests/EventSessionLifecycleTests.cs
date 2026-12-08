using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

public class EventSessionLifecycleTests
{
    [Fact]
    public async Task Sessions_can_be_added_through_the_inclusive_end_date_but_not_after_it()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var eventId = await CreateEventAsync(departmentAdmin, "Lifecycle event", DateTime.Today);

        var existingSession = await CreateSessionAsync(
            departmentAdmin, eventId, "Existing session", DateTime.Now.AddHours(1), DateTime.Now.AddHours(2));

        await UpdateEventEndDateAsync(departmentAdmin, eventId, DateTime.Today.AddDays(-1));
        var rejected = await CreateSessionRequestAsync(
            departmentAdmin, eventId, "Rejected session", DateTime.Now.AddHours(1), DateTime.Now.AddHours(2));

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("end date", await rejected.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var sessionsAfterRejection = await SessionsForEventAsync(departmentAdmin, eventId);
        Assert.Equal(new[] { existingSession }, sessionsAfterRejection.Select(GetAttendanceId));

        await UpdateEventEndDateAsync(departmentAdmin, eventId, DateTime.Today.AddDays(1));
        var allowedAgain = await CreateSessionAsync(
            departmentAdmin, eventId, "Added after extension", DateTime.Now.AddHours(1), DateTime.Now.AddHours(2));

        Assert.Equal(2, (await SessionsForEventAsync(departmentAdmin, eventId)).Count);
        Assert.NotEqual(existingSession, allowedAgain);
    }

    [Fact]
    public async Task Student_status_and_scans_observe_inclusive_start_and_exclusive_end_boundaries()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var eventId = await CreateEventAsync(departmentAdmin, "Timed event", DateTime.Today.AddDays(1));
        var student = await app.LoginAsRoleAsync(Roles.Student);

        var start = new DateTime(2026, 6, 15, 9, 0, 0, DateTimeKind.Unspecified);
        var end = start.AddHours(1);
        app.Clock.SetLocalTime(start);

        var recordedSession = await CreateSessionAsync(departmentAdmin, eventId, "Recorded", start, end);
        var endedSession = await CreateSessionAsync(departmentAdmin, eventId, "Ended", start.AddMinutes(-1), end);
        var startsAtEndSession = await CreateSessionAsync(
            departmentAdmin, eventId, "Starts at end", end, end.AddHours(1));

        var recordedToken = await QrTokenAsync(departmentAdmin, recordedSession);
        var endedToken = await QrTokenAsync(departmentAdmin, endedSession);
        var startsAtEndToken = await QrTokenAsync(departmentAdmin, startsAtEndSession);

        Assert.Equal(3, await StudentStatusAsync(student, recordedSession));
        Assert.Equal(3, await StudentStatusAsync(student, endedSession));
        Assert.Equal(2, await StudentStatusAsync(student, startsAtEndSession));
        Assert.Equal(HttpStatusCode.OK, (await student.Client.PostAsJsonAsync(
            "/api/attendance-record/scan", new { token = recordedToken })).StatusCode);

        app.Clock.SetLocalTime(end);

        Assert.Equal(1, await StudentStatusAsync(student, recordedSession));
        Assert.Equal(0, await StudentStatusAsync(student, endedSession));
        Assert.Equal(3, await StudentStatusAsync(student, startsAtEndSession));
        Assert.Equal(HttpStatusCode.Conflict, (await student.Client.PostAsJsonAsync(
            "/api/attendance-record/scan", new { token = endedToken })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await student.Client.PostAsJsonAsync(
            "/api/attendance-record/scan", new { token = startsAtEndToken })).StatusCode);
    }

    private static async Task<int> CreateEventAsync(
        ApiSession departmentAdmin, string title, DateTime endDate)
    {
        var startDate = DateTime.Today;
        (await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title,
            startDate,
            endDate,
            targetYearLevels = Array.Empty<int>()
        })).EnsureSuccessStatusCode();

        var events = (await (await departmentAdmin.GetAsync("/api/event"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray();
        return events.Single(e => e.GetProperty("title").GetString() == title)
            .GetProperty("eventId").GetInt32();
    }

    private static async Task UpdateEventEndDateAsync(
        ApiSession departmentAdmin, int eventId, DateTime endDate)
    {
        var response = await departmentAdmin.Client.PutAsJsonAsync($"/api/event/{eventId}", new
        {
            title = "Lifecycle event",
            startDate = DateTime.Today,
            endDate,
            targetYearLevels = Array.Empty<int>()
        });
        response.EnsureSuccessStatusCode();
    }

    private static async Task<HttpResponseMessage> CreateSessionRequestAsync(
        ApiSession departmentAdmin,
        int eventId,
        string title,
        DateTime startTime,
        DateTime endTime) =>
        await departmentAdmin.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title,
            date = startTime.Date,
            session = "Morning",
            logType = "IN",
            startTime,
            endTime
        });

    private static async Task<int> CreateSessionAsync(
        ApiSession departmentAdmin,
        int eventId,
        string title,
        DateTime startTime,
        DateTime endTime)
    {
        (await CreateSessionRequestAsync(departmentAdmin, eventId, title, startTime, endTime))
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
