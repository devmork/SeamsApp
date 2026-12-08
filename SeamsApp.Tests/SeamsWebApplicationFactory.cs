using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SeamsApp.Data;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Seeders;

namespace SeamsApp.Tests;

/// <summary>
/// The single integration-test seam for the Seams API. Hosts the real application
/// in-process against a disposable in-memory SQLite database, swaps the email
/// transport for an in-memory fake, and exposes helpers to log in as each seat.
/// Tests assert on HTTP status codes and response contracts only.
/// </summary>
public class SeamsWebApplicationFactory : WebApplicationFactory<Program>
{
    private SqliteConnection? _connection;
    private bool _initialized;

    public MutableTimeProvider Clock { get; } = new();

    public const string SuperAdminEmail = "super-admin@test.local";
    public const string SuperAdminPassword = "Super-Admin123!";

    /// <summary>Hermetic JWT issuer/audience/signing key for the suite (see ConfigureWebHost).</summary>
    public const string JwtIssuer = "seams-tests";
    public const string JwtAudience = "seams-tests";
    public const string JwtKey = "test-jwt-signing-key-at-least-32-bytes-long!";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development keeps a startup seeding failure (schema not yet created) non-fatal;
        // we create the schema and re-run the seeder explicitly in InitializeAsync.
        builder.UseEnvironment("Development");
        builder.UseSetting("Seed:superAdminEmail", SuperAdminEmail);
        builder.UseSetting("Seed:superAdminPassword", SuperAdminPassword);
        // Hermetic QR signing key: the suite must not depend on a local
        // (gitignored) appsettings.json providing AttendanceQr:SigningKey/Jwt:Key.
        builder.UseSetting("AttendanceQr:SigningKey", "test-attendance-qr-signing-key");
        // Hermetic bearer access-token configuration: startup refuses a missing or
        // short signing key, so the suite provides its own 32+ byte key.
        builder.UseSetting("Jwt:Issuer", JwtIssuer);
        builder.UseSetting("Jwt:Audience", JwtAudience);
        builder.UseSetting("Jwt:Key", JwtKey);

        builder.ConfigureServices(services =>
        {
            var timeProvider = services.SingleOrDefault(d => d.ServiceType == typeof(TimeProvider));
            if (timeProvider is not null) services.Remove(timeProvider);
            services.AddSingleton<TimeProvider>(Clock);

            // Replace the SQL Server DbContext with a shared in-memory SQLite database.
            // EF Core 9 keeps provider configuration in IDbContextOptionsConfiguration<T>,
            // so removing only DbContextOptions<T> leaves the SqlServer provider behind.
            var toRemove = services
                .Where(d => d.ServiceType == typeof(DbContextOptions<SeamsDbContext>)
                         || d.ServiceType == typeof(DbContextOptions)
                         || (d.ServiceType.IsGenericType
                             && d.ServiceType.GetGenericTypeDefinition().Name == "IDbContextOptionsConfiguration`1"))
                .ToList();
            foreach (var d in toRemove) services.Remove(d);

            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
            services.AddDbContext<SeamsDbContext>(options => options.UseSqlite(_connection));

            // Replace the real email transport with the in-memory fake.
            var emailDescriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(IEmailService));
            if (emailDescriptor is not null) services.Remove(emailDescriptor);

            var fake = new InMemoryEmailService();
            services.AddSingleton<IEmailService>(fake);
            services.AddSingleton(fake);
        });
    }

    /// <summary>Outbox of emails the app has sent, for assertions without network.</summary>
    public InMemoryEmailService Email => Services.GetRequiredService<InMemoryEmailService>();

    /// <summary>Creates a factory and initializes its disposable database and seeded identity.</summary>
    public static async Task<SeamsWebApplicationFactory> CreateInitializedAsync()
    {
        var factory = new SeamsWebApplicationFactory();
        await factory.InitializeAsync();
        return factory;
    }

    /// <summary>
    /// Builds the host (running Program.cs), creates the database schema, and re-runs the
    /// identity seeder now that the schema exists. Safe to call from every test; only the
    /// first call does work.
    /// </summary>
    public async Task InitializeAsync()
    {
        if (_initialized) return;

        _ = Server; // force host creation so Program.cs runs end-to-end

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeamsDbContext>();
        await db.Database.EnsureCreatedAsync();
        await IdentitySeeder.SeedAsync(scope.ServiceProvider);

        _initialized = true;
    }

    /// <summary>Creates a fresh, unauthenticated session.</summary>
    public ApiSession CreateSession() => new(CreateClient(new WebApplicationFactoryClientOptions
    {
        // https avoids the UseHttpsRedirection hop; TestServer does not perform real TLS.
        BaseAddress = new Uri("https://localhost"),
        // The session manages its own credentials (the bearer header explicitly)
        // so a request can never be authenticated by an ambient cookie jar.
        // This keeps the bearer tests honest.
        HandleCookies = false
    }));

    /// <summary>Logs in as the seeded super admin and returns the authenticated session.</summary>
    public async Task<ApiSession> LoginAsSuperAdminAsync()
    {
        var session = CreateSession();
        var response = await session.LoginAsync(SuperAdminEmail, SuperAdminPassword);
        response.EnsureSuccessStatusCode();
        return session;
    }

    /// <summary>
    /// Creates a brand-new account with the given role through that role's single
    /// creation door and logs in as it. The super admin is the seeded account
    /// itself; a department admin only exists attached to a department, so one is
    /// stood up through department registration; a department officer is invited
    /// by a department admin; a student arrives via signup → OTP → approval.
    /// Uses a unique email per call.
    /// </summary>
    public async Task<ApiSession> LoginAsRoleAsync(string role)
    {
        if (role == SeamsApp.Utilities.Roles.SuperAdmin)
            return await LoginAsSuperAdminAsync();

        var email = $"{role}-{Guid.NewGuid():N}@test.local";

        if (role == SeamsApp.Utilities.Roles.DepartmentAdmin)
        {
            // The super admin registers a department with this admin email, then the
            // department admin logs in with the emailed temporary password.
            var superAdmin = await LoginAsSuperAdminAsync();

            var department = await superAdmin.Client.PostAsJsonAsync("/api/department", new
            {
                name = $"Dept {Guid.NewGuid():N}",
                adminEmail = email
            });
            department.EnsureSuccessStatusCode();

            var tempPassword = Email.Sent
                .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == email)
                .Payload;
            var departmentAdmin = CreateSession();
            (await departmentAdmin.LoginAsync(email, tempPassword)).EnsureSuccessStatusCode();
            return departmentAdmin;
        }

        if (role == SeamsApp.Utilities.Roles.DepartmentOfficer)
        {
            // A department admin invites the officer account by email.
            var superAdmin = await LoginAsSuperAdminAsync();
            var adminEmail = $"da-{Guid.NewGuid():N}@test.local";
            var department = await superAdmin.Client.PostAsJsonAsync("/api/department", new
            {
                name = $"Dept {Guid.NewGuid():N}",
                adminEmail
            });
            department.EnsureSuccessStatusCode();

            var adminTemp = Email.Sent
                .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == adminEmail)
                .Payload;
            var departmentAdmin = CreateSession();
            (await departmentAdmin.LoginAsync(adminEmail, adminTemp)).EnsureSuccessStatusCode();

            var invite = await departmentAdmin.Client.PostAsJsonAsync(
                "/api/officer/accounts", new { email });
            invite.EnsureSuccessStatusCode();

            var tempPassword = Email.Sent
                .Last(e => e.Kind == SentEmailKind.AccountCreated && e.To == email)
                .Payload;
            var officer = CreateSession();
            (await officer.LoginAsync(email, tempPassword)).EnsureSuccessStatusCode();
            return officer;
        }

        // Student: signup with any email domain, OTP verification, then the
        // super admin approves the pending application.
        var approvingSuperAdmin = await LoginAsSuperAdminAsync();
        var digits = string.Concat(Guid.NewGuid().ToString("N").Where(char.IsDigit));
        var yearLevelId = await AcademicReferences.CreateYearLevelAsync(approvingSuperAdmin);
        var programId = await AcademicReferences.CreateProgramAsync(approvingSuperAdmin);
        var signup = await CreateSession().PostAsJsonAsync("/api/student-application/signup", new
        {
            firstName = "Test",
            lastName = "Student",
            email,
            schoolStudentId = $"{digits[..4]}-{digits.Substring(4, 4)}",
            yearLevelId,
            programId
        });
        signup.EnsureSuccessStatusCode();

        var otp = Email.Sent.Last(e => e.Kind == SentEmailKind.Otp && e.To == email).Payload;
        (await CreateSession().PostAsJsonAsync("/api/auth/verify-email",
            new { email, code = otp })).EnsureSuccessStatusCode();

        var pending = await approvingSuperAdmin.GetAsync("/api/student-application/pending-applications");
        var applicationId = (await pending.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>())
            .EnumerateArray().Single(a => a.GetProperty("email").GetString() == email)
            .GetProperty("applicationId").GetInt32();
        (await approvingSuperAdmin.Client.PatchAsync(
            $"/api/student-application/approve-application/{applicationId}", null))
            .EnsureSuccessStatusCode();

        var studentTemp = Email.Sent
            .Last(e => e.Kind == SentEmailKind.ApplicationApproved && e.To == email)
            .Payload;
        var student = CreateSession();
        (await student.LoginAsync(email, studentTemp)).EnsureSuccessStatusCode();
        return student;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection?.Dispose();
    }
}
