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

    public const string SuperAdminEmail = "super-admin@test.local";
    public const string SuperAdminPassword = "Super-Admin123!";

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

        builder.ConfigureServices(services =>
        {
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
        BaseAddress = new Uri("https://localhost")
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
    /// Creates a brand-new account with the given role and logs in as it. The super
    /// admin is the seeded account itself; a department admin only exists attached to
    /// a department, so one is stood up through department registration; every other
    /// role goes through the super admin's user-creation endpoint. Uses a unique email per call.
    /// </summary>
    public async Task<ApiSession> LoginAsRoleAsync(string role)
    {
        if (role == SeamsApp.Utilities.Roles.SuperAdmin)
            return await LoginAsSuperAdminAsync();

        var email = $"{role}-{Guid.NewGuid():N}@test.local";
        const string password = "Test-User123!";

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
        else
        {
            var superAdmin = await LoginAsSuperAdminAsync();
            var create = await superAdmin.Client.PostAsJsonAsync("/api/user", new { email, password, role });
            create.EnsureSuccessStatusCode();
        }

        var session = CreateSession();
        var login = await session.LoginAsync(email, password);
        login.EnsureSuccessStatusCode();
        return session;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection?.Dispose();
    }
}
