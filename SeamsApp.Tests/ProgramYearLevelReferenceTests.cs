using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Students, applicants, and event year-level targets store program and year-level ids.
/// New records reject deactivated ids; existing records keep their ids and resolve to the
/// current name; event targeting filters students by year-level id. Fresh factory per test.
/// </summary>
public class ProgramYearLevelReferenceTests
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

    private static async Task<(string Email, int ApplicationId)> SignupAndVerifyAsync(
        SeamsWebApplicationFactory app, int yearLevelId, int programId)
    {
        var email = NewEmail();
        var signup = await SignupAsync(app, email, yearLevelId, programId);
        signup.EnsureSuccessStatusCode();
        var applicationId = (await signup.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("applicationId").GetInt32();

        var otp = app.Email.Sent.Last(e => e.Kind == SentEmailKind.Otp && e.To == email).Payload;
        (await app.CreateSession().PostAsJsonAsync("/api/auth/verify-email", new { email, code = otp }))
            .EnsureSuccessStatusCode();
        return (email, applicationId);
    }

    private static async Task<int> CountStudentsAsync(ApiSession superAdmin)
    {
        var list = await superAdmin.GetAsync("/api/student");
        list.EnsureSuccessStatusCode();
        return (await list.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength();
    }

    private static async Task<JsonElement> FindStudentAsync(ApiSession superAdmin, int studentId)
    {
        var list = await superAdmin.GetAsync("/api/student");
        list.EnsureSuccessStatusCode();
        return (await list.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(s => s.GetProperty("studentId").GetInt32() == studentId);
    }

    private static async Task<JsonElement> FindEventAsync(ApiSession session, int eventId)
    {
        var list = await session.GetAsync("/api/event");
        list.EnsureSuccessStatusCode();
        return (await list.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(e => e.GetProperty("eventId").GetInt32() == eventId);
    }

    private static async Task<int> CreateEventAsync(ApiSession departmentAdmin, string title, params int[] targetYearLevels)
    {
        var now = DateTime.Now;
        var response = await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title,
            startDate = now.AddDays(-1),
            endDate = now.AddDays(1),
            targetYearLevels
        });
        response.EnsureSuccessStatusCode();
        var list = await (await departmentAdmin.GetAsync("/api/event")).Content.ReadFromJsonAsync<JsonElement>();
        return list.EnumerateArray().Single(e => e.GetProperty("title").GetString() == title)
            .GetProperty("eventId").GetInt32();
    }

    [Fact]
    public async Task Signup_with_a_deactivated_or_unknown_year_level_or_program_is_a_validation_error()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin);
        var retiredYearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var retiredProgramId = await AcademicReferences.CreateProgramAsync(superAdmin);
        await AcademicReferences.SetYearLevelActiveAsync(superAdmin, retiredYearLevelId, false);
        await AcademicReferences.SetProgramActiveAsync(superAdmin, retiredProgramId, false);

        var retiredYearLevel = await SignupAsync(app, NewEmail(), retiredYearLevelId, programId);
        Assert.Equal(HttpStatusCode.BadRequest, retiredYearLevel.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(
            (await retiredYearLevel.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()));

        Assert.Equal(HttpStatusCode.BadRequest,
            (await SignupAsync(app, NewEmail(), yearLevelId, retiredProgramId)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SignupAsync(app, NewEmail(), 999_999, programId)).StatusCode);

        Assert.True((await SignupAsync(app, NewEmail(), yearLevelId, programId)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Applicants_store_ids_and_show_the_current_names_after_a_rename()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Year 1");
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSIT");
        var email = NewEmail();

        var signup = await SignupAsync(app, email, yearLevelId, programId);
        signup.EnsureSuccessStatusCode();
        var created = await signup.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(yearLevelId, created.GetProperty("yearLevelId").GetInt32());
        Assert.Equal("Year 1", created.GetProperty("yearLevel").GetString());
        Assert.Equal(programId, created.GetProperty("programId").GetInt32());
        Assert.Equal("BSIT", created.GetProperty("course").GetString());

        await superAdmin.Client.PutAsJsonAsync($"/api/year-level/{yearLevelId}", new { name = "First Year", sortOrder = 1 });
        await superAdmin.Client.PutAsJsonAsync($"/api/program/{programId}", new { name = "BS Information Technology" });

        var applications = (await (await superAdmin.GetAsync("/api/student-application/all-applications"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(a => a.GetProperty("email").GetString() == email);
        Assert.Equal(yearLevelId, applications.GetProperty("yearLevelId").GetInt32());
        Assert.Equal("First Year", applications.GetProperty("yearLevel").GetString());
        Assert.Equal(programId, applications.GetProperty("programId").GetInt32());
        Assert.Equal("BS Information Technology", applications.GetProperty("course").GetString());
    }

    [Fact]
    public async Task Student_edits_reject_a_newly_chosen_deactivated_id_but_keep_an_unchanged_one()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin);
        var (_, studentId) = await SignupApproveAndLoginAsync(app, superAdmin, yearLevelId, programId);

        var retiredProgramId = await AcademicReferences.CreateProgramAsync(superAdmin);
        await AcademicReferences.SetProgramActiveAsync(superAdmin, retiredProgramId, false);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await superAdmin.Client.PutAsJsonAsync($"/api/student/{studentId}", new { programId = retiredProgramId })).StatusCode);

        var retiredYearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        await AcademicReferences.SetYearLevelActiveAsync(superAdmin, retiredYearLevelId, false);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await superAdmin.Client.PutAsJsonAsync($"/api/student/{studentId}", new { yearLevelId = retiredYearLevelId })).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await superAdmin.Client.PutAsJsonAsync($"/api/student/{studentId}", new { firstName = "Renamed" })).StatusCode);

        await AcademicReferences.SetYearLevelActiveAsync(superAdmin, yearLevelId, false);
        Assert.Equal(HttpStatusCode.OK,
            (await superAdmin.Client.PutAsJsonAsync($"/api/student/{studentId}", new { firstName = "Again", yearLevelId })).StatusCode);

        var student = await FindStudentAsync(superAdmin, studentId);
        Assert.Equal("Again", student.GetProperty("firstName").GetString());
        Assert.Equal(yearLevelId, student.GetProperty("yearLevelId").GetInt32());
        Assert.Equal(programId, student.GetProperty("programId").GetInt32());
    }

    [Fact]
    public async Task Existing_students_keep_their_ids_and_resolve_to_current_names_after_deactivation()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Year 2");
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSCS");
        var (student, studentId) = await SignupApproveAndLoginAsync(app, superAdmin, yearLevelId, programId);

        await superAdmin.Client.PutAsJsonAsync($"/api/year-level/{yearLevelId}", new { name = "Second Year", sortOrder = 2 });
        await AcademicReferences.SetYearLevelActiveAsync(superAdmin, yearLevelId, false);
        await AcademicReferences.SetProgramActiveAsync(superAdmin, programId, false);

        var listed = await FindStudentAsync(superAdmin, studentId);
        Assert.Equal(yearLevelId, listed.GetProperty("yearLevelId").GetInt32());
        Assert.Equal("Second Year", listed.GetProperty("yearLevel").GetString());
        Assert.Equal(programId, listed.GetProperty("programId").GetInt32());
        Assert.Equal("BSCS", listed.GetProperty("course").GetString());

        var profile = await student.GetAsync("/api/student/me");
        profile.EnsureSuccessStatusCode();
        var me = await profile.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(yearLevelId, me.GetProperty("yearLevelId").GetInt32());
        Assert.Equal("Second Year", me.GetProperty("yearLevel").GetString());
    }

    [Fact]
    public async Task Approval_is_blocked_when_the_applicant_program_or_year_level_is_deactivated()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin);
        var studentsBefore = await CountStudentsAsync(superAdmin);

        var (programEmail, programApplicationId) = await SignupAndVerifyAsync(app, yearLevelId, programId);
        await AcademicReferences.SetProgramActiveAsync(superAdmin, programId, false);
        var programApprove = await superAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{programApplicationId}", null);
        Assert.Equal(HttpStatusCode.BadRequest, programApprove.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(
            (await programApprove.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()));

        var (yearEmail, yearApplicationId) = await SignupAndVerifyAsync(app, yearLevelId, await AcademicReferences.CreateProgramAsync(superAdmin));
        await AcademicReferences.SetYearLevelActiveAsync(superAdmin, yearLevelId, false);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await superAdmin.Client.PatchAsync(
                $"/api/student-application/approve-application/{yearApplicationId}", null)).StatusCode);

        var pending = (await (await superAdmin.GetAsync("/api/student-application/pending-applications"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Select(a => a.GetProperty("email").GetString()).ToList();
        Assert.Contains(programEmail, pending);
        Assert.Contains(yearEmail, pending);
        Assert.Equal(studentsBefore, await CountStudentsAsync(superAdmin));
        Assert.DoesNotContain(app.Email.Sent, e => e.Kind == SentEmailKind.ApplicationApproved && (e.To == programEmail || e.To == yearEmail));
    }

    [Fact]
    public async Task Approval_succeeds_when_the_applicant_program_and_year_level_are_active()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin);
        var studentsBefore = await CountStudentsAsync(superAdmin);

        var (email, applicationId) = await SignupAndVerifyAsync(app, yearLevelId, programId);
        var approve = await superAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null);
        approve.EnsureSuccessStatusCode();

        Assert.Equal(studentsBefore + 1, await CountStudentsAsync(superAdmin));
        Assert.Contains(app.Email.Sent, e => e.Kind == SentEmailKind.ApplicationApproved && e.To == email);
    }

    [Fact]
    public async Task Event_creation_rejects_a_deactivated_target_year_level()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var activeId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Active Level");
        var retiredId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Retired Level");
        await AcademicReferences.SetYearLevelActiveAsync(superAdmin, retiredId, false);

        var now = DateTime.Now;
        var rejected = await departmentAdmin.Client.PostAsJsonAsync("/api/event", new
        {
            title = "Rejected Event",
            startDate = now.AddDays(-1),
            endDate = now.AddDays(1),
            targetYearLevels = new[] { activeId, retiredId }
        });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        var eventId = await CreateEventAsync(departmentAdmin, "Scoped Event", activeId);
        var listed = await FindEventAsync(departmentAdmin, eventId);
        Assert.Equal(new[] { activeId }, listed.GetProperty("targetYearLevels").EnumerateArray().Select(v => v.GetInt32()));
        Assert.Equal(new[] { "Active Level" }, listed.GetProperty("targetYearLevelNames").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public async Task Event_targets_keep_their_ids_when_a_year_level_is_deactivated_but_new_targets_are_checked()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var targetedId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Targeted Level");
        var laterId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Later Level");
        var eventId = await CreateEventAsync(departmentAdmin, "Keeps Targets", targetedId);

        await AcademicReferences.SetYearLevelActiveAsync(superAdmin, targetedId, false);
        var afterDeactivation = await FindEventAsync(departmentAdmin, eventId);
        Assert.Equal(new[] { targetedId }, afterDeactivation.GetProperty("targetYearLevels").EnumerateArray().Select(v => v.GetInt32()));
        Assert.Equal(new[] { "Targeted Level" }, afterDeactivation.GetProperty("targetYearLevelNames").EnumerateArray().Select(v => v.GetString()));

        var now = DateTime.Now;
        Assert.Equal(HttpStatusCode.OK, (await departmentAdmin.Client.PutAsJsonAsync($"/api/event/{eventId}", new
        {
            title = "Keeps Targets",
            startDate = now.AddDays(-1),
            endDate = now.AddDays(1),
            targetYearLevels = new[] { targetedId }
        })).StatusCode);

        await AcademicReferences.SetYearLevelActiveAsync(superAdmin, laterId, false);
        Assert.Equal(HttpStatusCode.BadRequest, (await departmentAdmin.Client.PutAsJsonAsync($"/api/event/{eventId}", new
        {
            title = "Keeps Targets",
            startDate = now.AddDays(-1),
            endDate = now.AddDays(1),
            targetYearLevels = new[] { targetedId, laterId }
        })).StatusCode);
    }

    [Fact]
    public async Task Event_targeting_filters_students_by_year_level_id()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var departmentAdmin = await app.LoginAsRoleAsync(Roles.DepartmentAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin, "BSN");
        var targetedId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Targeted");
        var otherId = await AcademicReferences.CreateYearLevelAsync(superAdmin, "Other");
        var eventId = await CreateEventAsync(departmentAdmin, "Targeted Event", targetedId);

        var attendanceId = await OpenSessionAsync(departmentAdmin, eventId);
        var token = await QrTokenAsync(departmentAdmin, attendanceId);

        var (targetedStudent, _) = await SignupApproveAndLoginAsync(app, superAdmin, targetedId, programId);
        var (otherStudent, _) = await SignupApproveAndLoginAsync(app, superAdmin, otherId, programId);

        var refused = await otherStudent.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("not open to your year level", await refused.Content.ReadAsStringAsync());

        var scanned = await targetedStudent.Client.PostAsJsonAsync("/api/attendance-record/scan", new { token });
        Assert.Equal(HttpStatusCode.OK, scanned.StatusCode);

        var records = (await (await departmentAdmin.GetAsync($"/api/attendance-record/attendance/{attendanceId}"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        var record = Assert.Single(records);
        Assert.Equal("Targeted", record.GetProperty("yearLevel").GetString());
        Assert.Equal("BSN", record.GetProperty("course").GetString());

        await AcademicReferences.SetYearLevelActiveAsync(superAdmin, targetedId, false);
        var history = (await (await targetedStudent.GetAsync("/api/attendance-record/me"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Single(history);
        var otherHistory = (await (await otherStudent.GetAsync("/api/attendance-record/me"))
            .Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Empty(otherHistory);
    }

    private static async Task<int> OpenSessionAsync(ApiSession departmentAdmin, int eventId)
    {
        var now = DateTime.Now;
        (await departmentAdmin.Client.PostAsJsonAsync($"/api/attendance/{eventId}", new
        {
            title = "Session",
            date = now.ToString("yyyy-MM-dd"),
            session = "Morning",
            logType = "IN",
            startTime = now.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm:ss"),
            endTime = now.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm:ss")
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
}
