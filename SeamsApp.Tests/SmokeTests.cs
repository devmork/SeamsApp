using System.Net;
using System.Net.Http.Json;
using SeamsApp.DTOs.Auth;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// The seam's first tests. Each drives the API over real HTTP and asserts on the
/// response contract only — no database reads, no service internals.
/// </summary>
public class SmokeTests : IClassFixture<SeamsWebApplicationFactory>
{
    private readonly SeamsWebApplicationFactory _factory;

    public SmokeTests(SeamsWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Seeded_super_admin_can_login_and_read_current_user()
    {
        await _factory.InitializeAsync();
        var session = _factory.CreateSession();

        var login = await session.LoginAsync(
            SeamsWebApplicationFactory.SuperAdminEmail,
            SeamsWebApplicationFactory.SuperAdminPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var me = await session.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var body = await me.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(body);
        Assert.Equal(Roles.SuperAdmin, body!.Role);
        Assert.Equal(SeamsWebApplicationFactory.SuperAdminEmail, body.Email);
    }

    [Theory]
    [InlineData(Roles.SuperAdmin)]
    [InlineData(Roles.DepartmentAdmin)]
    [InlineData(Roles.DepartmentOfficer)]
    [InlineData(Roles.Student)]
    public async Task Account_created_under_new_role_name_can_login_and_read_current_user(string role)
    {
        await _factory.InitializeAsync();

        var session = await _factory.LoginAsRoleAsync(role);

        var me = await session.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var body = await me.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(body);
        Assert.Equal(role, body!.Role);
    }
}
