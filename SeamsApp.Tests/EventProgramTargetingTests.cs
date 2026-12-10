using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SeamsApp.Data;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Events carry Program targets alongside Year Level targets. A student matches
/// iff both dimensions match (empty list = unrestricted in that dimension; a
/// student with no value in a restricted dimension never matches). Mirrors the
/// year-level targeting tests in <see cref="ProgramYearLevelReferenceTests"/>.
/// </summary>
public class EventProgramTargetingTests
{
    private static string NewEmail() => $"applicant-{Guid.NewGuid():N}@any-domain.example";

    private static async Task<HttpResponseMessage> SignupAsync(
        SeamsWebApplicationFactory app, string email, int yearLevelId, int programId)
    {
        var digits = string.Concat(Guid.NewGuid().ToString("N").Where(char.IsDigit));
        return await app.CreateSession().PostAsJsonAsync("/api/student-application/signup", new
        {
            firstName = "Test",
            lastName = "Applicant",
            email,
            schoolStudentId = $"{digits[..4]}-{digits.Substring(4, 4)}",
            yearLevelId,
            programId
        });
    }

    private static async Task<(ApiSession Student, int StudentId)> SignupApproveAndLoginAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin, int yearLevelId, int programId)
    {
        var email = NewEmail();
        var signup = await SignupAsync(app, email, yearLevelId, programId);
        signup.EnsureSuccessStatusCode();
        var applicationId = (await signup.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("applicationId").GetInt32();

        var otp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.Otp && e.To == email).Payload;
        (await app.CreateSession().PostAsJsonAsync("/api/auth/verify-email", new { email, code = otp }))
            .EnsureSuccessStatusCode();

        var approve = await superAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null);
        approve.EnsureSuccessStatusCode();
        var studentId = await approve.Content.ReadFromJsonAsync<int>();

        var temp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.ApplicationApproved && e.To == email).Payload;
        var student = app.CreateSession();
        (await student.LoginAsync(email, temp)).EnsureSuccessStatusCode();
        return (student, studentId);
    }

    private static async Task<JsonElement> FindEventAsync(ApiSession session, int eventId)
    {
        var list = await session.GetAsync("/api/event");
        list.EnsureSuccessStatusCode();
        return (await list.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(e => e.GetProperty("eventId").GetInt32() == eventId);
    }

    private static async Task<int> OpenSessionAsync(ApiSession departmentAdmin, int eventId)
    {
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, SessionTimeUtility.PhilippineTime);
        (await departmentAdmin.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title = "Session",
            date = now.ToString("yyyy-MM-dd"),
            session = "Morning",
            logType = "IN",
            startTime = now.AddMinutes(-10).ToString("HH:mm"),
            endTime = now.AddMinutes(30).ToString("HH:mm")
        })).EnsureSuccessStatusCode();

        var sessions = (await (await departmentAdmin.GetAsync($"/api/attendance/event/{eventId}"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        return sessions.Single().GetProperty("attendanceId").GetInt32();
    }

    private static async Task<string> QrTokenAsync(ApiSession departmentAdmin, int attendanceId)
    {
        var qr = await departmentAdmin.GetAsync($"/api/attendance/{attendanceId}/qr");
        qr.EnsureSuccessStatusCode();
        return (await qr.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private static async Task<List<JsonElement>> HistoryTitlesAsync(ApiSession student)
    {
        var response = await student.GetAsync("/api/attendance-record/me");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
    }

    private static async Task<List<string?>> MyEventTitlesAsync(ApiSession student)
    {
        var response = await student.GetAsync("/api/event/my-events");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Select(e => e.GetProperty("title").GetString()).ToList();
    }

    [Fact]
    public async Task Event_create_and_edit_round_trip_target_programs()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSIT");
        var otherProgramId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSCS");

        var created = await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title = "Program Targeted Event",
            targetYearLevels = Array.Empty<int>(),
            targetPrograms = new[] { programId }
        });
        created.EnsureSuccessStatusCode();
        var createdEvent = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { programId },
            createdEvent.GetProperty("targetPrograms").EnumerateArray().Select(v => v.GetInt32()));

        var eventId = (await (await departmentAdmin.GetAsync("/api/event"))
                .Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(e => e.GetProperty("title").GetString() == "Program Targeted Event")
            .GetProperty("eventId").GetInt32();
        var listed = await FindEventAsync(departmentAdmin, eventId);
        Assert.Equal(new[] { programId },
            listed.GetProperty("targetPrograms").EnumerateArray().Select(v => v.GetInt32()));

        var detail = await departmentAdmin.GetAsync($"/api/event/{eventId}");
        detail.EnsureSuccessStatusCode();
        Assert.Equal(new[] { programId },
            (await detail.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("targetPrograms").EnumerateArray().Select(v => v.GetInt32()));

        var edited = await departmentAdmin.Client.PutAsJsonAsync($"/api/event/{eventId}", new
        {
            title = "Program Targeted Event",
            targetYearLevels = Array.Empty<int>(),
            targetPrograms = new[] { otherProgramId }
        });
        edited.EnsureSuccessStatusCode();

        var afterEdit = await FindEventAsync(departmentAdmin, eventId);
        Assert.Equal(new[] { otherProgramId },
            afterEdit.GetProperty("targetPrograms").EnumerateArray().Select(v => v.GetInt32()));
    }

    private static async Task<int> CreateTargetedEventAsync(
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

    [Fact]
    public async Task Event_creation_and_edit_reject_an_unavailable_added_program()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var activeId = await AcademicReferences.CreateProgramAsync(superAdmin, "Active Program");
        var retiredId = await AcademicReferences.CreateProgramAsync(superAdmin, "Retired Program");
        await AcademicReferences.SetProgramActiveAsync(superAdmin, retiredId, false);

        var rejectedCreate = await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title = "Rejected Program Event",
            targetYearLevels = Array.Empty<int>(),
            targetPrograms = new[] { activeId, retiredId }
        });
        Assert.Equal(HttpStatusCode.BadRequest, rejectedCreate.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(
            (await rejectedCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()));

        Assert.Equal(HttpStatusCode.BadRequest, (await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title = "Unknown Program Event",
            targetYearLevels = Array.Empty<int>(),
            targetPrograms = new[] { 999_999 }
        })).StatusCode);

        var eventId = await CreateTargetedEventAsync(
            departmentAdmin, "Scoped Program Event", new[] { activeId }, Array.Empty<int>());

        var rejectedEdit = await departmentAdmin.Client.PutAsJsonAsync($"/api/event/{eventId}", new
        {
            title = "Scoped Program Event",
            targetYearLevels = Array.Empty<int>(),
            targetPrograms = new[] { activeId, retiredId }
        });
        Assert.Equal(HttpStatusCode.BadRequest, rejectedEdit.StatusCode);

        var listed = await FindEventAsync(departmentAdmin, eventId);
        Assert.Equal(new[] { activeId },
            listed.GetProperty("targetPrograms").EnumerateArray().Select(v => v.GetInt32()));
    }

    [Fact]
    public async Task Event_program_targets_keep_their_ids_when_a_program_is_deactivated_but_new_targets_are_checked()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var targetedId = await AcademicReferences.CreateProgramAsync(superAdmin, "Targeted Program");
        var laterId = await AcademicReferences.CreateProgramAsync(superAdmin, "Later Program");
        var eventId = await CreateTargetedEventAsync(
            departmentAdmin, "Keeps Program Targets", new[] { targetedId }, Array.Empty<int>());

        await AcademicReferences.SetProgramActiveAsync(superAdmin, targetedId, false);
        var afterDeactivation = await FindEventAsync(departmentAdmin, eventId);
        Assert.Equal(new[] { targetedId },
            afterDeactivation.GetProperty("targetPrograms").EnumerateArray().Select(v => v.GetInt32()));

        // Still-selected deactivated target is preserved on edit.
        Assert.Equal(HttpStatusCode.OK, (await departmentAdmin.Client.PutAsJsonAsync($"/api/event/{eventId}", new
        {
            title = "Keeps Program Targets",
            targetYearLevels = Array.Empty<int>(),
            targetPrograms = new[] { targetedId }
        })).StatusCode);
        Assert.Equal(new[] { targetedId },
            (await FindEventAsync(departmentAdmin, eventId)).GetProperty("targetPrograms")
                .EnumerateArray().Select(v => v.GetInt32()));

        // Adding a newly deactivated program is rejected.
        await AcademicReferences.SetProgramActiveAsync(superAdmin, laterId, false);
        Assert.Equal(HttpStatusCode.BadRequest, (await departmentAdmin.Client.PutAsJsonAsync($"/api/event/{eventId}", new
        {
            title = "Keeps Program Targets",
            targetYearLevels = Array.Empty<int>(),
            targetPrograms = new[] { targetedId, laterId }
        })).StatusCode);

        // Removals still apply: dropping the target clears the restriction.
        Assert.Equal(HttpStatusCode.OK, (await departmentAdmin.Client.PutAsJsonAsync($"/api/event/{eventId}", new
        {
            title = "Keeps Program Targets",
            targetYearLevels = Array.Empty<int>(),
            targetPrograms = Array.Empty<int>()
        })).StatusCode);
        Assert.Empty((await FindEventAsync(departmentAdmin, eventId)).GetProperty("targetPrograms").EnumerateArray());
    }

    [Fact]
    public async Task Event_targeting_filters_students_by_program_id()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Freshman");
        var targetedProgramId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSIT");
        var otherProgramId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSCS");
        var eventId = await CreateTargetedEventAsync(
            departmentAdmin, "BSIT Only Event", new[] { targetedProgramId }, Array.Empty<int>());

        var attendanceId = await OpenSessionAsync(departmentAdmin, eventId);
        var token = await QrTokenAsync(departmentAdmin, attendanceId);

        var (targetedStudent, _) = await SignupApproveAndLoginAsync(app, superAdmin, yearLevelId, targetedProgramId);
        var (otherStudent, _) = await SignupApproveAndLoginAsync(app, superAdmin, yearLevelId, otherProgramId);

        var refused = await otherStudent.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("not open to your program", await refused.Content.ReadAsStringAsync());

        var scanned = await targetedStudent.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.OK, scanned.StatusCode);

        var records = (await (await departmentAdmin.GetAsync($"/api/attendance-record/attendance/{attendanceId}"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        var record = Assert.Single(records);
        Assert.Equal("BSIT", record.GetProperty("course").GetString());

        var targetedHistory = await HistoryTitlesAsync(targetedStudent);
        Assert.Contains(targetedHistory, g => g.GetProperty("eventTitle").GetString() == "BSIT Only Event");
        var otherHistory = await HistoryTitlesAsync(otherStudent);
        Assert.DoesNotContain(otherHistory, g => g.GetProperty("eventTitle").GetString() == "BSIT Only Event");
    }

    [Fact]
    public async Task Event_targeting_requires_both_program_and_year_level_to_match()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var targetedProgramId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSIT");
        var otherProgramId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSCS");
        var targetedYearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "3rd Year");
        var otherYearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "1st Year");
        var eventId = await CreateTargetedEventAsync(
            departmentAdmin, "BSIT Third Years Only",
            new[] { targetedProgramId }, new[] { targetedYearLevelId });

        var attendanceId = await OpenSessionAsync(departmentAdmin, eventId);
        var token = await QrTokenAsync(departmentAdmin, attendanceId);

        var (bothMatch, _) = await SignupApproveAndLoginAsync(app, superAdmin, targetedYearLevelId, targetedProgramId);
        var (wrongYear, _) = await SignupApproveAndLoginAsync(app, superAdmin, otherYearLevelId, targetedProgramId);
        var (wrongProgram, _) = await SignupApproveAndLoginAsync(app, superAdmin, targetedYearLevelId, otherProgramId);
        var (bothWrong, _) = await SignupApproveAndLoginAsync(app, superAdmin, otherYearLevelId, otherProgramId);

        // Program matches, year level does not: refused at the year-level gate.
        var wrongYearRefusal = await wrongYear.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.Conflict, wrongYearRefusal.StatusCode);
        Assert.Contains("not open to your year level", await wrongYearRefusal.Content.ReadAsStringAsync());

        // Year level matches, program does not: refused at the program gate.
        var wrongProgramRefusal = await wrongProgram.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.Conflict, wrongProgramRefusal.StatusCode);
        Assert.Contains("not open to your program", await wrongProgramRefusal.Content.ReadAsStringAsync());

        // Both wrong: the program reason is reported first.
        var bothWrongRefusal = await bothWrong.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.Conflict, bothWrongRefusal.StatusCode);
        Assert.Contains("not open to your program", await bothWrongRefusal.Content.ReadAsStringAsync());

        var scanned = await bothMatch.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.OK, scanned.StatusCode);

        Assert.Contains((await HistoryTitlesAsync(bothMatch)),
            g => g.GetProperty("eventTitle").GetString() == "BSIT Third Years Only");
        Assert.DoesNotContain((await HistoryTitlesAsync(wrongYear)),
            g => g.GetProperty("eventTitle").GetString() == "BSIT Third Years Only");
        Assert.DoesNotContain((await HistoryTitlesAsync(wrongProgram)),
            g => g.GetProperty("eventTitle").GetString() == "BSIT Third Years Only");
        Assert.DoesNotContain((await HistoryTitlesAsync(bothWrong)),
            g => g.GetProperty("eventTitle").GetString() == "BSIT Third Years Only");
    }

    [Fact]
    public async Task Student_with_no_program_does_not_match_a_program_restricted_event()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Freshman");
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSIT");
        var restrictedEventId = await CreateTargetedEventAsync(
            departmentAdmin, "Restricted Program Event", new[] { programId }, Array.Empty<int>());
        var openEventId = await CreateTargetedEventAsync(
            departmentAdmin, "Open Program Event", Array.Empty<int>(), Array.Empty<int>());

        var attendanceId = await OpenSessionAsync(departmentAdmin, restrictedEventId);
        var token = await QrTokenAsync(departmentAdmin, attendanceId);

        var (student, studentId) = await SignupApproveAndLoginAsync(app, superAdmin, yearLevelId, programId);

        // Legacy student with no program on record.
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
            var record = await db.Students.FindAsync(studentId);
            Assert.NotNull(record);
            record!.ProgramId = null;
            await db.SaveChangesAsync();
        }

        var refused = await student.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("not open to your program", await refused.Content.ReadAsStringAsync());

        var titles = (await HistoryTitlesAsync(student))
            .Select(g => g.GetProperty("eventTitle").GetString()).ToList();
        Assert.DoesNotContain("Restricted Program Event", titles);
        Assert.Contains("Open Program Event", titles);
    }

    [Fact]
    public async Task My_events_apply_program_and_year_level_targeting()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var targetedProgramId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSIT");
        var otherProgramId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSCS");
        var targetedYearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "3rd Year");
        var otherYearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "1st Year");

        await CreateTargetedEventAsync(departmentAdmin, "Matching Event",
            new[] { targetedProgramId }, new[] { targetedYearLevelId });
        await CreateTargetedEventAsync(departmentAdmin, "Other Program Event",
            new[] { otherProgramId }, Array.Empty<int>());
        await CreateTargetedEventAsync(departmentAdmin, "Other Year Level Event",
            Array.Empty<int>(), new[] { otherYearLevelId });
        await CreateTargetedEventAsync(departmentAdmin, "Unrestricted Event",
            Array.Empty<int>(), Array.Empty<int>());

        var (student, studentId) = await SignupApproveAndLoginAsync(
            app, superAdmin, targetedYearLevelId, targetedProgramId);

        var titles = await MyEventTitlesAsync(student);
        Assert.Contains("Matching Event", titles);
        Assert.Contains("Unrestricted Event", titles);
        Assert.DoesNotContain("Other Program Event", titles);
        Assert.DoesNotContain("Other Year Level Event", titles);

        // Legacy student with no program on record never matches a
        // program-restricted event, but unrestricted events stay visible.
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
            var record = await db.Students.FindAsync(studentId);
            Assert.NotNull(record);
            record!.ProgramId = null;
            await db.SaveChangesAsync();
        }

        var titlesWithoutProgram = await MyEventTitlesAsync(student);
        Assert.DoesNotContain("Matching Event", titlesWithoutProgram);
        Assert.Contains("Unrestricted Event", titlesWithoutProgram);
    }
}
