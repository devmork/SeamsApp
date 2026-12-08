using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Student signup with no school or domain machinery: any email domain may apply,
/// the OTP lifecycle (unverified → pending → approved/rejected) and the
/// email-availability check behave as before, and approval creates a school-less
/// Student account. Also pins that the school tier's endpoints are gone entirely.
/// Each test gets a fresh factory (fresh database).
/// </summary>
public class SignupFlowTests
{
    private static async Task<int> SignupAsync(
        SeamsWebApplicationFactory app, string email, string schoolStudentId)
    {
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin);
        var signup = await app.CreateSession().PostAsJsonAsync(
            "/api/student-application/signup", new
            {
                firstName = "Test",
                lastName = "Applicant",
                email,
                schoolStudentId,
                yearLevelId,
                programId
            });
        signup.EnsureSuccessStatusCode();
        var body = await signup.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("applicationId").GetInt32();
    }

    private static async Task VerifyOtpAsync(SeamsWebApplicationFactory app, string email)
    {
        var otp = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.Otp && e.To == email)
            .Payload;
        var verify = await app.CreateSession().PostAsJsonAsync(
            "/api/auth/verify-email", new { email, code = otp });
        verify.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Signup_with_an_arbitrary_email_domain_flows_through_otp_to_approval()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        // A domain nothing has ever registered: signup must not infer or consult a school.
        var email = $"applicant-{Guid.NewGuid():N}@totally-unregistered-{Guid.NewGuid():N}.example";
        var applicationId = await SignupAsync(app, email, "2024-1001");
        await VerifyOtpAsync(app, email);

        // Pending in the super admin's queue.
        var pending = await superAdmin.GetAsync("/api/student-application/pending-applications");
        var pendingIds = (await pending.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Select(a => a.GetProperty("applicationId").GetInt32())
            .ToList();
        Assert.Contains(applicationId, pendingIds);

        var approve = await superAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        // The temporary password was emailed; the student can log in with it.
        var approved = app.Email.Sent.Last(e => e.Kind == SentEmailKind.ApplicationApproved && e.To == email);
        var student = app.CreateSession();
        Assert.Equal(HttpStatusCode.OK, (await student.LoginAsync(email, approved.Payload)).StatusCode);
        var me = await student.GetAsync("/api/auth/me");
        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Roles.Student, body.GetProperty("role").GetString());

        // The created account carries no school binding.
        var users = await superAdmin.GetAsync("/api/user");
        var created = (await users.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Single(u => u.GetProperty("email").GetString() == email);
        Assert.Equal(Roles.Student, created.GetProperty("role").GetString());
        Assert.False(created.TryGetProperty("schoolId", out _));
    }

    [Fact]
    public async Task Check_availability_reports_free_then_taken_email_and_school_student_id()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();

        var email = $"avail-{Guid.NewGuid():N}@any-domain.example";
        const string schoolStudentId = "2024-1002";

        var free = await app.CreateSession().GetAsync(
            $"/api/student-application/check-availability?email={Uri.EscapeDataString(email)}&schoolStudentId={schoolStudentId}");
        Assert.Equal(HttpStatusCode.OK, free.StatusCode);
        var freeBody = await free.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(freeBody.GetProperty("isAvailable").GetBoolean());

        await SignupAsync(app, email, schoolStudentId);
        await VerifyOtpAsync(app, email);

        var taken = await app.CreateSession().GetAsync(
            $"/api/student-application/check-availability?email={Uri.EscapeDataString(email)}&schoolStudentId={schoolStudentId}");
        var takenBody = await taken.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(takenBody.GetProperty("emailPending").GetBoolean());
        Assert.True(takenBody.GetProperty("schoolStudentIdTaken").GetBoolean());
        Assert.False(takenBody.GetProperty("isAvailable").GetBoolean());
    }

    [Fact]
    public async Task Signup_with_an_existing_accounts_email_is_refused()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(superAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(superAdmin);

        var signup = await app.CreateSession().PostAsJsonAsync(
            "/api/student-application/signup", new
            {
                firstName = "Test",
                lastName = "Applicant",
                email = SeamsWebApplicationFactory.SuperAdminEmail,
                schoolStudentId = "2024-1003",
                yearLevelId,
                programId
            });

        Assert.Equal(HttpStatusCode.Conflict, signup.StatusCode);
    }

    [Fact]
    public async Task The_school_endpoints_and_school_invitation_acceptance_are_gone()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.GetAsync("/api/school")).StatusCode);

        var register = await superAdmin.Client.PostAsJsonAsync("/api/school", new
        {
            name = "Nope",
            emailDomains = new[] { "nope.local" },
            adminEmail = $"admin-{Guid.NewGuid():N}@test.local"
        });
        Assert.Equal(HttpStatusCode.NotFound, register.StatusCode);

        // No invitation flow exists that could mint another super admin.
        var accept = await app.CreateSession().PostAsJsonAsync(
            "/api/invitation/accept", new { token = "anything", password = "Test-User123!" });
        Assert.Equal(HttpStatusCode.NotFound, accept.StatusCode);
    }
}
