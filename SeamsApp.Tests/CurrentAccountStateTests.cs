using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

public sealed class CurrentAccountStateTests
{
    [Fact]
    public async Task An_existing_token_is_rejected_after_the_account_is_deactivated()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var officer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var officerId = await GetCurrentUserIdAsync(officer);

        var deactivate = await superAdmin.Client.PatchAsJsonAsync(
            $"/api/user/{officerId}/status", new { active = 0 });
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        var me = await officer.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task An_existing_token_is_rejected_after_the_account_is_deleted()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var officer = await app.LoginAsRoleAsync(Roles.DepartmentOfficer);
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var officerId = await GetCurrentUserIdAsync(officer);

        var remove = await superAdmin.Client.DeleteAsync($"/api/officer/{officerId}");
        Assert.Equal(HttpStatusCode.OK, remove.StatusCode);

        var me = await officer.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task An_existing_token_cannot_keep_authority_after_the_database_role_changes()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var superAdminId = await GetCurrentUserIdAsync(superAdmin);

        await ChangeRoleAsync(app, superAdminId, Roles.Student);

        var users = await superAdmin.GetAsync("/api/user");
        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);

        var me = await superAdmin.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Roles.Student, body.GetProperty("role").GetString());
    }

    private static async Task<int> GetCurrentUserIdAsync(ApiSession session)
    {
        var response = await session.GetAsync("/api/auth/me");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("userId").GetInt32();
    }

    private static async Task ChangeRoleAsync(
        SeamsWebApplicationFactory app,
        int userId,
        string role)
    {
        using var scope = app.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        Assert.NotNull(user);

        var currentRoles = await userManager.GetRolesAsync(user);
        Assert.True((await userManager.RemoveFromRolesAsync(user, currentRoles)).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(user, role)).Succeeded);
    }
}
