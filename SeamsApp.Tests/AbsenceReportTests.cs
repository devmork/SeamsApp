using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SeamsApp.Data;
using SeamsApp.Models;
using SeamsApp.Models.Base;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Department Admin absence report for one Event: one row per targeted
/// Student with Total Absences (ended active Sessions with no
/// AttendanceRecord), the counted Sessions, header data, and
/// Program/Year Level facets computed from the targeted roster before
/// admin filters. Driven over real HTTP at
/// GET /api/attendance-record/absence-report.
/// Clock is pinned to 10:00 Philippine Time on 2026-06-15
/// (02:00 UTC) for the seeded-sessions fixture.
/// </summary>
public class AbsenceReportTests
{
    private const string AliceSchoolId = "2026-0001";
    private const string BobSchoolId = "2026-0002";
    private const string CarolSchoolId = "2026-0003";
    private const string DaveSchoolId = "2026-0004";
    private const string EveSchoolId = "2026-0005";
    private const string FrankSchoolId = "2026-0006";

    private const string SessionDate = "2026-06-15";

    private sealed record DepartmentWorld(
        ApiSession SuperAdmin,
        ApiSession DepartmentAdmin,
        string DepartmentAdminEmail,
        int DepartmentId,
        string DepartmentName);

    private sealed record ReportWorld(
        ApiSession SuperAdmin,
        ApiSession DepartmentAdmin,
        string DepartmentName,
        int ProgramBsit,
        int ProgramBscs,
        int Year1,
        int Year3,
        int AliceStudentId,
        int BobStudentId,
        int CarolStudentId,
        int DaveStudentId,
        int EveStudentId,
        int FrankStudentId,
        int UnrestrictedEventId,
        int EndedOutSessionId,
        int EndedInSessionId);

    private static string ReportUrl(int eventId) =>
        $"/api/attendance-record/absence-report?eventId={eventId}";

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

        return new DepartmentWorld(superAdmin, departmentAdmin, departmentAdminEmail, departmentId, departmentName);
    }

    private static async Task<int> CreateEventAsync(
        ApiSession departmentAdmin, string title, int[] targetPrograms, int[] targetYearLevels)
    {
        (await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title,
            targetYearLevels,
            targetPrograms
        })).EnsureSuccessStatusCode();

        return (await (await departmentAdmin.GetAsync("/api/event"))
                .Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(e => e.GetProperty("title").GetString() == title)
            .GetProperty("eventId").GetInt32();
    }

    private static async Task<int> CreateSessionAsync(
        ApiSession departmentAdmin, int eventId, string title, string date,
        string? logType, string startTime, string endTime)
    {
        (await departmentAdmin.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title,
            date,
            logType,
            startTime,
            endTime
        })).EnsureSuccessStatusCode();

        var sessions = (await (await departmentAdmin.GetAsync($"/api/attendance/event/{eventId}"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        return sessions.Single(s => s.GetProperty("title").GetString() == title)
            .GetProperty("attendanceId").GetInt32();
    }

    private static async Task<int> CreateStudentAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin,
        string schoolStudentId, string firstName, string? middleName, string lastName, string? suffix,
        int programId, int yearLevelId)
    {
        var email = $"student-{Guid.NewGuid():N}@any-domain.example";
        var signup = await app.CreateSession().PostAsJsonAsync("/api/student-application/signup", new
        {
            firstName,
            middleName,
            lastName,
            suffix,
            email,
            schoolStudentId,
            yearLevelId,
            programId
        });
        signup.EnsureSuccessStatusCode();
        var applicationId = (await signup.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("applicationId").GetInt32();

        var otp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.Otp && e.To == email).Payload;
        (await app.CreateSession().PostAsJsonAsync("/api/auth/verify-email", new { email, code = otp }))
            .EnsureSuccessStatusCode();

        var approve = await superAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null);
        approve.EnsureSuccessStatusCode();
        return await approve.Content.ReadFromJsonAsync<int>();
    }

    private static async Task MutateStudentAsync(
        SeamsWebApplicationFactory app, int studentId, Action<Student> mutate)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var student = await db.Students.FindAsync(studentId);
        Assert.NotNull(student);
        mutate(student!);
        await db.SaveChangesAsync();
    }

    private static async Task MutateEventAsync(
        SeamsWebApplicationFactory app, int eventId, Action<Event> mutate)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var ev = await db.Events.FindAsync(eventId);
        Assert.NotNull(ev);
        mutate(ev!);
        await db.SaveChangesAsync();
    }

    private static async Task MutateSessionAsync(
        SeamsWebApplicationFactory app, int attendanceId, Action<Attendance> mutate)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        var session = await db.Attendances.FindAsync(attendanceId);
        Assert.NotNull(session);
        mutate(session!);
        await db.SaveChangesAsync();
    }

    private static async Task InsertRecordAsync(
        SeamsWebApplicationFactory app, int attendanceId, string schoolStudentId, int status, DateTime timestamp)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        db.AttendanceRecords.Add(new AttendanceRecord
        {
            AttendanceID = attendanceId,
            SchoolStudentID = schoolStudentId,
            Status = status,
            Timestamp = timestamp
        });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Six students over two Programs and two Year Levels (Eve has no Program,
    /// Frank has no Year Level), an unrestricted Event, and Sessions in every
    /// temporal state at the pinned clock (10:00 Manila, 2026-06-15):
    /// ended-out 06:00-07:00, ended-in 08:00-09:00, ongoing 09:30-10:30,
    /// upcoming 12:00-13:00, plus an inactive ended session. Eligible
    /// (ended, active) sessions: ended-out and ended-in (2).
    /// Alice is present in ended-in only (1 absence); Carol has a record in
    /// ended-out whose stored Status is 0 (still present by record
    /// existence, 1 absence); Dave is present in both (0 absences);
    /// Bob, Eve and Frank have no records (2 absences each).
    /// </summary>
    private static async Task<ReportWorld> BuildReportWorldAsync(SeamsWebApplicationFactory app)
    {
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentName = $"Absence Dept {Guid.NewGuid():N}";
        var world = await CreateDepartmentWorldAsync(app, superAdmin, departmentName);
        var admin = world.DepartmentAdmin;

        var programBsit = await AcademicReferences.CreateProgramAsync(superAdmin, "BSIT");
        var programBscs = await AcademicReferences.CreateProgramAsync(superAdmin, "BSCS");
        var year1 = await AcademicReferences.CreateYearLevelAsync(superAdmin, "1st Year", sortOrder: 1);
        var year3 = await AcademicReferences.CreateYearLevelAsync(superAdmin, "3rd Year", sortOrder: 3);

        var aliceId = await CreateStudentAsync(app, superAdmin, AliceSchoolId,
            "Alice", "Marie", "Smith", "Jr.", programBsit, year1);
        var bobId = await CreateStudentAsync(app, superAdmin, BobSchoolId,
            "Bob", null, "Jones", null, programBsit, year3);
        // Whitespace-only middle name must be skipped in the Full Name.
        await MutateStudentAsync(app, bobId, s => s.MiddleName = "   ");
        var carolId = await CreateStudentAsync(app, superAdmin, CarolSchoolId,
            "Carol", null, "Lee", null, programBscs, year1);
        var daveId = await CreateStudentAsync(app, superAdmin, DaveSchoolId,
            "Dave", "X", "Brown", null, programBscs, year3);
        var eveId = await CreateStudentAsync(app, superAdmin, EveSchoolId,
            "Eve", null, "Nullprog", null, programBsit, year1);
        await MutateStudentAsync(app, eveId, s => s.ProgramId = null);
        var frankId = await CreateStudentAsync(app, superAdmin, FrankSchoolId,
            "Frank", null, "Nullyear", null, programBsit, year1);
        await MutateStudentAsync(app, frankId, s => s.YearLevelId = null);

        var eventId = await CreateEventAsync(admin, "Unrestricted Event",
            Array.Empty<int>(), Array.Empty<int>());

        var endedOutId = await CreateSessionAsync(admin, eventId, "Ended Out", SessionDate, "Sign Out", "06:00", "07:00");
        var endedInId = await CreateSessionAsync(admin, eventId, "Ended In", SessionDate, "IN", "08:00", "09:00");
        await CreateSessionAsync(admin, eventId, "Ongoing", SessionDate, "IN", "09:30", "10:30");
        await CreateSessionAsync(admin, eventId, "Upcoming", SessionDate, "IN", "12:00", "13:00");
        var inactiveEndedId = await CreateSessionAsync(admin, eventId, "Inactive Ended", SessionDate, "IN", "05:00", "06:00");
        await MutateSessionAsync(app, inactiveEndedId, s => s.Status = 0);

        await InsertRecordAsync(app, endedInId, AliceSchoolId, status: 1,
            new DateTime(2026, 6, 15, 0, 30, 0, DateTimeKind.Utc));
        // Stored status 0 and an old timestamp: presence is record existence.
        await InsertRecordAsync(app, endedOutId, CarolSchoolId, status: 0,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await InsertRecordAsync(app, endedInId, DaveSchoolId, status: 1,
            new DateTime(2026, 6, 15, 0, 30, 0, DateTimeKind.Utc));
        await InsertRecordAsync(app, endedOutId, DaveSchoolId, status: 1,
            new DateTime(2026, 6, 14, 22, 30, 0, DateTimeKind.Utc));

        // 10:00 in Manila (UTC+8) is 02:00 UTC.
        app.Clock.SetUtcTime(new DateTimeOffset(2026, 6, 15, 2, 0, 0, TimeSpan.Zero));

        return new ReportWorld(
            superAdmin, admin, departmentName,
            programBsit, programBscs, year1, year3,
            aliceId, bobId, carolId, daveId, eveId, frankId,
            eventId, endedOutId, endedInId);
    }

    private static async Task<JsonElement> GetReportOkAsync(ApiSession session, string url)
    {
        var response = await session.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static List<JsonElement> Rows(JsonElement report) =>
        report.GetProperty("rows").EnumerateArray().ToList();

    private static JsonElement Row(JsonElement report, string schoolStudentId) =>
        Rows(report).Single(r => r.GetProperty("schoolStudentId").GetString() == schoolStudentId);

    private static List<string?> RowSchoolIds(JsonElement report) =>
        Rows(report).Select(r => r.GetProperty("schoolStudentId").GetString()).ToList();

    [Fact]
    public async Task Only_an_authenticated_department_admin_can_use_the_report_and_event_parameter_is_required()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var world = await CreateDepartmentWorldAsync(app, superAdmin, $"Auth Dept {Guid.NewGuid():N}");
        var eventId = await CreateEventAsync(world.DepartmentAdmin, "Auth Event",
            Array.Empty<int>(), Array.Empty<int>());

        var url = ReportUrl(eventId);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateSession().GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await superAdmin.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await (await app.LoginAsRoleAsync(Roles.DepartmentOfficer)).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await (await app.LoginAsRoleAsync(Roles.Student)).GetAsync(url)).StatusCode);

        // Missing or non-integer Event identifier: refused cleanly (400).
        Assert.Equal(HttpStatusCode.BadRequest,
            (await world.DepartmentAdmin.GetAsync("/api/attendance-record/absence-report")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await world.DepartmentAdmin.GetAsync("/api/attendance-record/absence-report?eventId=abc")).StatusCode);

        // Unknown or zero Event identifier: not found, no data leaked.
        Assert.Equal(HttpStatusCode.NotFound,
            (await world.DepartmentAdmin.GetAsync(ReportUrl(999_999))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await world.DepartmentAdmin.GetAsync(ReportUrl(0))).StatusCode);
    }

    [Fact]
    public async Task Another_departments_event_and_a_department_less_caller_are_not_found()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var worldA = await CreateDepartmentWorldAsync(app, superAdmin, $"Dept A {Guid.NewGuid():N}");
        var worldB = await CreateDepartmentWorldAsync(app, superAdmin, $"Dept B {Guid.NewGuid():N}");
        var eventId = await CreateEventAsync(worldA.DepartmentAdmin, "Dept A Event",
            Array.Empty<int>(), Array.Empty<int>());

        // The owning department can report; another department cannot (404).
        Assert.Equal(HttpStatusCode.OK,
            (await worldA.DepartmentAdmin.GetAsync(ReportUrl(eventId))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await worldB.DepartmentAdmin.GetAsync(ReportUrl(eventId))).StatusCode);

        // A Department Admin with no department on record must not fall
        // through unscoped: the report stays not-found.
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
            var caller = await db.Users.SingleAsync(u => u.Email == worldA.DepartmentAdminEmail);
            caller.DepartmentId = null;
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.NotFound,
            (await worldA.DepartmentAdmin.GetAsync(ReportUrl(eventId))).StatusCode);
    }

    [Fact]
    public async Task Report_counts_total_absences_over_ended_active_sessions_only()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var world = await BuildReportWorldAsync(app);

        var report = await GetReportOkAsync(world.DepartmentAdmin, ReportUrl(world.UnrestrictedEventId));

        // Header data.
        Assert.Equal(world.UnrestrictedEventId, report.GetProperty("eventId").GetInt32());
        Assert.Equal("Unrestricted Event", report.GetProperty("eventTitle").GetString());
        Assert.Equal(world.DepartmentName, report.GetProperty("departmentName").GetString());

        // Counted Sessions: the two ended active sessions, Date/StartTime order.
        // Ongoing, upcoming and inactive sessions never count (and have no Late outcome).
        var counted = report.GetProperty("countedSessions").EnumerateArray().ToList();
        Assert.Equal(2, counted.Count);
        Assert.Equal(world.EndedOutSessionId, counted[0].GetProperty("attendanceId").GetInt32());
        Assert.Equal("Ended Out", counted[0].GetProperty("title").GetString());
        Assert.Equal(SessionDate, counted[0].GetProperty("date").GetString());
        Assert.Equal("06:00:00", counted[0].GetProperty("startTime").GetString());
        Assert.Equal("07:00:00", counted[0].GetProperty("endTime").GetString());
        Assert.Equal("Sign Out", counted[0].GetProperty("logType").GetString());
        Assert.Equal(world.EndedInSessionId, counted[1].GetProperty("attendanceId").GetInt32());
        Assert.Equal("Ended In", counted[1].GetProperty("title").GetString());
        Assert.Equal("IN", counted[1].GetProperty("logType").GetString());

        // Roster: every targeted student, including zero absences.
        Assert.Equal(6, Rows(report).Count);

        var alice = Row(report, AliceSchoolId);
        Assert.Equal("Alice Marie Smith Jr.", alice.GetProperty("fullName").GetString());
        Assert.Equal(world.ProgramBsit, alice.GetProperty("programId").GetInt32());
        Assert.Equal("BSIT", alice.GetProperty("programName").GetString());
        Assert.Equal(world.Year1, alice.GetProperty("yearLevelId").GetInt32());
        Assert.Equal("1st Year", alice.GetProperty("yearLevelName").GetString());
        Assert.Equal(1, alice.GetProperty("yearLevelSortOrder").GetInt32());
        Assert.Equal(1, alice.GetProperty("totalAbsences").GetInt32());
        Assert.False(alice.TryGetProperty("status", out _));

        // Whitespace-only middle name is skipped; no Late outcome anywhere.
        var bob = Row(report, BobSchoolId);
        Assert.Equal("Bob Jones", bob.GetProperty("fullName").GetString());
        Assert.Equal(2, bob.GetProperty("totalAbsences").GetInt32());

        // A record counts as present regardless of Log Type, timestamp or stored status.
        Assert.Equal(1, Row(report, CarolSchoolId).GetProperty("totalAbsences").GetInt32());

        // Targeted student with zero absences is included.
        Assert.Equal(0, Row(report, DaveSchoolId).GetProperty("totalAbsences").GetInt32());

        // Null Program / Year Level identities and names are preserved.
        var eve = Row(report, EveSchoolId);
        Assert.Equal(JsonValueKind.Null, eve.GetProperty("programId").ValueKind);
        Assert.Equal(JsonValueKind.Null, eve.GetProperty("programName").ValueKind);
        Assert.Equal("1st Year", eve.GetProperty("yearLevelName").GetString());
        Assert.Equal(2, eve.GetProperty("totalAbsences").GetInt32());

        var frank = Row(report, FrankSchoolId);
        Assert.Equal(JsonValueKind.Null, frank.GetProperty("yearLevelId").ValueKind);
        Assert.Equal(JsonValueKind.Null, frank.GetProperty("yearLevelName").ValueKind);
        Assert.Equal(JsonValueKind.Null, frank.GetProperty("yearLevelSortOrder").ValueKind);
        Assert.Equal("BSIT", frank.GetProperty("programName").GetString());
        Assert.Equal(2, frank.GetProperty("totalAbsences").GetInt32());

        // Facets from the targeted roster (no admin filters applied here).
        var programs = report.GetProperty("programFacets").EnumerateArray().ToList();
        Assert.Equal(new[] { world.ProgramBsit, world.ProgramBscs },
            programs.Select(p => p.GetProperty("programId").GetInt32()).OrderBy(id => id));
        Assert.All(programs, p => Assert.False(p.GetProperty("isDeactivated").GetBoolean()));
        var years = report.GetProperty("yearLevelFacets").EnumerateArray().ToList();
        Assert.Equal(new[] { world.Year1, world.Year3 },
            years.Select(y => y.GetProperty("yearLevelId").GetInt32()).OrderBy(id => id));
        Assert.Equal(1, years.Single(y => y.GetProperty("yearLevelId").GetInt32() == world.Year1)
            .GetProperty("sortOrder").GetInt32());
        Assert.Equal(3, years.Single(y => y.GetProperty("yearLevelId").GetInt32() == world.Year3)
            .GetProperty("sortOrder").GetInt32());
    }

    [Fact]
    public async Task Roster_respects_event_targeting_in_both_dimensions()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var world = await BuildReportWorldAsync(app);

        var eventId = await CreateEventAsync(world.DepartmentAdmin, "BSIT First Year Event",
            new[] { world.ProgramBsit }, new[] { world.Year1 });
        var sessionId = await CreateSessionAsync(world.DepartmentAdmin, eventId, "Targeted Ended",
            SessionDate, "IN", "08:00", "09:00");
        Assert.NotEqual(0, sessionId);

        var report = await GetReportOkAsync(world.DepartmentAdmin, ReportUrl(eventId));

        // Only Alice matches both dimensions: Bob (wrong Year Level), Carol and
        // Dave (wrong Program), Eve (no Program) and Frank (no Year Level)
        // never match a restricted dimension they have no value in.
        var alice = Assert.Single(Rows(report));
        Assert.Equal(AliceSchoolId, alice.GetProperty("schoolStudentId").GetString());
        Assert.Equal(1, alice.GetProperty("totalAbsences").GetInt32());

        // Facets follow the targeted roster.
        var programs = report.GetProperty("programFacets").EnumerateArray().ToList();
        Assert.Equal(world.ProgramBsit, Assert.Single(programs).GetProperty("programId").GetInt32());
        var years = report.GetProperty("yearLevelFacets").EnumerateArray().ToList();
        Assert.Equal(world.Year1, Assert.Single(years).GetProperty("yearLevelId").GetInt32());
    }

    [Fact]
    public async Task Admin_filters_combine_or_within_and_across_and_facets_precede_filters()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var world = await BuildReportWorldAsync(app);
        var admin = world.DepartmentAdmin;
        var baseUrl = ReportUrl(world.UnrestrictedEventId);

        // Blank filters are unrestricted.
        var all = await GetReportOkAsync(admin, baseUrl);
        Assert.Equal(6, Rows(all).Count);

        // One Program: Eve (no Program) never matches a present filter.
        var bsitOnly = await GetReportOkAsync(admin, $"{baseUrl}&programIds={world.ProgramBsit}");
        Assert.Equal(new[] { AliceSchoolId, BobSchoolId, FrankSchoolId }.OrderBy(id => id),
            RowSchoolIds(bsitOnly).OrderBy(id => id));

        // One Year Level: Frank (no Year Level) never matches.
        var year1Only = await GetReportOkAsync(admin, $"{baseUrl}&yearLevelIds={world.Year1}");
        Assert.Equal(new[] { AliceSchoolId, CarolSchoolId, EveSchoolId }.OrderBy(id => id),
            RowSchoolIds(year1Only).OrderBy(id => id));

        // OR within the Program list, AND across Program and Year Level.
        var combined = await GetReportOkAsync(admin,
            $"{baseUrl}&programIds={world.ProgramBsit}&programIds={world.ProgramBscs}&yearLevelIds={world.Year3}");
        Assert.Equal(new[] { BobSchoolId, DaveSchoolId }.OrderBy(id => id),
            RowSchoolIds(combined).OrderBy(id => id));

        // Facets are computed before admin filters: filtering to BSIT does not
        // shrink the facet lists.
        var facetPrograms = bsitOnly.GetProperty("programFacets").EnumerateArray()
            .Select(p => p.GetProperty("programId").GetInt32()).OrderBy(id => id);
        Assert.Equal(new[] { world.ProgramBsit, world.ProgramBscs }.OrderBy(id => id), facetPrograms);
        var facetYears = bsitOnly.GetProperty("yearLevelFacets").EnumerateArray()
            .Select(y => y.GetProperty("yearLevelId").GetInt32()).OrderBy(id => id);
        Assert.Equal(new[] { world.Year1, world.Year3 }.OrderBy(id => id), facetYears);

        // An unknown filter value matches nobody but is not an error: the
        // counted Sessions and facets still come back.
        var none = await GetReportOkAsync(admin, $"{baseUrl}&programIds=999999");
        Assert.Empty(Rows(none));
        Assert.Equal(2, none.GetProperty("countedSessions").EnumerateArray().Count());
        Assert.Equal(2, none.GetProperty("programFacets").EnumerateArray().Count());
    }

    [Fact]
    public async Task Facets_flag_deactivated_programs_and_year_levels_in_the_targeted_roster()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var world = await BuildReportWorldAsync(app);

        await AcademicReferences.SetProgramActiveAsync(world.SuperAdmin, world.ProgramBscs, isActive: false);
        await AcademicReferences.SetYearLevelActiveAsync(world.SuperAdmin, world.Year3, isActive: false);

        var report = await GetReportOkAsync(world.DepartmentAdmin, ReportUrl(world.UnrestrictedEventId));

        var bscs = report.GetProperty("programFacets").EnumerateArray()
            .Single(p => p.GetProperty("programId").GetInt32() == world.ProgramBscs);
        Assert.Equal("BSCS", bscs.GetProperty("name").GetString());
        Assert.True(bscs.GetProperty("isDeactivated").GetBoolean());
        var bsit = report.GetProperty("programFacets").EnumerateArray()
            .Single(p => p.GetProperty("programId").GetInt32() == world.ProgramBsit);
        Assert.False(bsit.GetProperty("isDeactivated").GetBoolean());

        var year3 = report.GetProperty("yearLevelFacets").EnumerateArray()
            .Single(y => y.GetProperty("yearLevelId").GetInt32() == world.Year3);
        Assert.Equal("3rd Year", year3.GetProperty("name").GetString());
        Assert.True(year3.GetProperty("isDeactivated").GetBoolean());

        // Names still resolve on rows for deactivated values...
        Assert.Equal("BSCS", Row(report, CarolSchoolId).GetProperty("programName").GetString());
        Assert.Equal("3rd Year", Row(report, BobSchoolId).GetProperty("yearLevelName").GetString());

        // ...and deactivated values remain selectable as admin filters.
        var filtered = await GetReportOkAsync(world.DepartmentAdmin,
            $"{ReportUrl(world.UnrestrictedEventId)}&programIds={world.ProgramBscs}");
        Assert.Equal(new[] { CarolSchoolId, DaveSchoolId }.OrderBy(id => id),
            RowSchoolIds(filtered).OrderBy(id => id));
    }

    [Fact]
    public async Task Event_with_zero_ended_sessions_returns_the_roster_at_zero_absences()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var world = await BuildReportWorldAsync(app);

        var eventId = await CreateEventAsync(world.DepartmentAdmin, "Not Yet Ended Event",
            Array.Empty<int>(), Array.Empty<int>());
        await CreateSessionAsync(world.DepartmentAdmin, eventId, "Future Session",
            SessionDate, "IN", "12:00", "13:00");

        var report = await GetReportOkAsync(world.DepartmentAdmin, ReportUrl(eventId));

        Assert.Empty(report.GetProperty("countedSessions").EnumerateArray());
        Assert.Equal(6, Rows(report).Count);
        Assert.All(Rows(report), r => Assert.Equal(0, r.GetProperty("totalAbsences").GetInt32()));
    }

    [Fact]
    public async Task A_session_ending_exactly_now_counts_as_ended()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var world = await BuildReportWorldAsync(app);

        // The pinned clock is 10:00 Manila; this session ends at 10:00.
        var eventId = await CreateEventAsync(world.DepartmentAdmin, "Boundary Event",
            Array.Empty<int>(), Array.Empty<int>());
        var sessionId = await CreateSessionAsync(world.DepartmentAdmin, eventId, "Ends At Clock",
            SessionDate, "IN", "09:00", "10:00");

        var report = await GetReportOkAsync(world.DepartmentAdmin, ReportUrl(eventId));

        var counted = report.GetProperty("countedSessions").EnumerateArray().ToList();
        Assert.Equal(sessionId, Assert.Single(counted).GetProperty("attendanceId").GetInt32());
        Assert.All(Rows(report), r => Assert.Equal(1, r.GetProperty("totalAbsences").GetInt32()));
    }

    [Fact]
    public async Task Inactive_event_is_not_found_and_inactive_student_stays_in_the_roster()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var world = await BuildReportWorldAsync(app);

        // Mirroring student history (which never filters on Student status):
        // an inactive targeted student still appears in the roster.
        await MutateStudentAsync(app, world.AliceStudentId, s => s.Status = 0);
        var report = await GetReportOkAsync(world.DepartmentAdmin, ReportUrl(world.UnrestrictedEventId));
        Assert.Equal(1, Row(report, AliceSchoolId).GetProperty("totalAbsences").GetInt32());

        // An inactive (soft-deleted) Event is not reportable, matching the
        // Event reads and student history.
        await MutateEventAsync(app, world.UnrestrictedEventId, e => e.Status = 0);
        Assert.Equal(HttpStatusCode.NotFound,
            (await world.DepartmentAdmin.GetAsync(ReportUrl(world.UnrestrictedEventId))).StatusCode);
    }
}
