using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Applications belong to the school inferred from the applicant's email domain,
/// and a school-bound super admin only ever sees and reviews their own school's
/// applications. Each test gets a fresh factory (fresh database).
/// </summary>
public class SchoolScopeTests
{
    private static async Task<SeamsWebApplicationFactory> NewAppAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    /// <summary>
    /// Registers a school and accepts its invitation (the only way a school-bound
    /// super admin is born, interim until #46). Returns the logged-in admin, the
    /// school id, and the school's domain.
    /// </summary>
    private static async Task<(ApiSession Admin, int SchoolId, string Domain)> CreateSchoolWithSuperAdminAsync(
        SeamsWebApplicationFactory app, ApiSession superAdmin)
    {
        var domain = $"s{Guid.NewGuid():N}.local";
        var adminEmail = $"sa-{Guid.NewGuid():N}@{domain}";
        const string password = "Test-User123!";

        var response = await superAdmin.Client.PostAsJsonAsync("/api/school", new
        {
            name = $"School {Guid.NewGuid():N}",
            emailDomains = new[] { domain },
            adminEmail
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var schoolId = body.GetProperty("schoolId").GetInt32();

        var link = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.SchoolAdminInvitation
                    && e.To == adminEmail.ToLowerInvariant())
            .Payload;
        var token = Uri.UnescapeDataString(link.Split("token=")[1]);

        var accept = await app.CreateSession().PostAsJsonAsync(
            "/api/invitation/accept", new { token, password });
        accept.EnsureSuccessStatusCode();

        var session = app.CreateSession();
        (await session.LoginAsync(adminEmail, password)).EnsureSuccessStatusCode();
        return (session, schoolId, domain);
    }

    /// <summary>Signs up an applicant with the given domain and verifies the OTP. Returns the application id.</summary>
    private static async Task<int> SignupAsync(
        SeamsWebApplicationFactory app, string domain, string schoolStudentId)
    {
        var email = $"applicant-{Guid.NewGuid():N}@{domain}";
        var signup = await app.CreateSession().PostAsJsonAsync(
            "/api/student-application/signup", new
            {
                firstName = "Test",
                lastName = "Applicant",
                email,
                schoolStudentId,
                yearLevel = "1",
                course = "BSIT"
            });
        signup.EnsureSuccessStatusCode();
        var body = await signup.Content.ReadFromJsonAsync<JsonElement>();
        var applicationId = body.GetProperty("applicationId").GetInt32();

        var otp = app.Email.Sent
            .Last(e => e.Kind == SentEmailKind.Otp && e.To == email)
            .Payload;
        var verify = await app.CreateSession().PostAsJsonAsync(
            "/api/auth/verify-email", new { email, code = otp });
        verify.EnsureSuccessStatusCode();

        return applicationId;
    }

    private static async Task<List<int>> PendingIdsAsync(ApiSession admin)
    {
        var response = await admin.GetAsync("/api/student-application/pending-applications");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.EnumerateArray()
            .Select(a => a.GetProperty("applicationId").GetInt32())
            .ToList();
    }

    [Fact]
    public async Task Signup_is_refused_for_a_domain_no_school_allows()
    {
        using var app = await NewAppAsync();

        var signup = await app.CreateSession().PostAsJsonAsync(
            "/api/student-application/signup", new
            {
                firstName = "Test",
                lastName = "Applicant",
                email = $"nobody-{Guid.NewGuid():N}@unregistered.local",
                schoolStudentId = "2024-0001",
                yearLevel = "1",
                course = "BSIT"
            });

        Assert.Equal(HttpStatusCode.Conflict, signup.StatusCode);
    }

    [Fact]
    public async Task An_application_is_visible_only_in_its_schools_queue()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var (adminA, _, domainA) = await CreateSchoolWithSuperAdminAsync(app, superAdmin);
        var (adminB, _, _) = await CreateSchoolWithSuperAdminAsync(app, superAdmin);

        var applicationId = await SignupAsync(app, domainA, "2024-0002");

        Assert.Contains(applicationId, await PendingIdsAsync(adminA));
        Assert.DoesNotContain(applicationId, await PendingIdsAsync(adminB));
    }

    [Fact]
    public async Task Approving_creates_a_student_user_bound_to_the_school()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (admin, _, domain) = await CreateSchoolWithSuperAdminAsync(app, superAdmin);

        var applicationId = await SignupAsync(app, domain, "2024-0003");

        var approve = await admin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        // The temporary password was emailed; the student can log in with it.
        var approved = app.Email.Sent.Last(e => e.Kind == SentEmailKind.ApplicationApproved);
        var student = app.CreateSession();
        var login = await student.LoginAsync(approved.To, approved.Payload);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var me = await student.GetAsync("/api/auth/me");
        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Roles.Student, body.GetProperty("role").GetString());
    }

    [Fact]
    public async Task A_school_bound_super_admin_cannot_approve_another_schools_application()
    {
        using var app = await NewAppAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var (_, _, domainA) = await CreateSchoolWithSuperAdminAsync(app, superAdmin);
        var (adminB, _, _) = await CreateSchoolWithSuperAdminAsync(app, superAdmin);

        var applicationId = await SignupAsync(app, domainA, "2024-0004");

        var approve = await adminB.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null);
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);
    }
}
