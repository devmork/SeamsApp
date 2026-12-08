using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SeamsApp.Utilities;

namespace SeamsApp.Tests;

/// <summary>
/// Program and year-level management by the super admin: unique names across active and
/// deactivated rows, deactivation hides items from pickers without touching their ids,
/// and only the super admin may manage them. Fresh factory per test.
/// </summary>
public class ProgramYearLevelTests
{
    private static async Task<List<JsonElement>> ListAsync(ApiSession session, string url)
    {
        var response = await session.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
    }

    private static async Task<JsonElement> CreateProgramAsync(ApiSession superAdmin, string name)
    {
        var response = await superAdmin.Client.PostAsJsonAsync("/api/program", new { name });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> CreateYearLevelAsync(ApiSession superAdmin, string name, int sortOrder)
    {
        var response = await superAdmin.Client.PostAsJsonAsync("/api/year-level", new { name, sortOrder });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpStatusCode> SetProgramActiveAsync(ApiSession superAdmin, int programId, bool isActive) =>
        (await superAdmin.Client.PatchAsJsonAsync($"/api/program/{programId}/status", new { isActive })).StatusCode;

    private static async Task<HttpStatusCode> SetYearLevelActiveAsync(ApiSession superAdmin, int yearLevelId, bool isActive) =>
        (await superAdmin.Client.PatchAsJsonAsync($"/api/year-level/{yearLevelId}/status", new { isActive })).StatusCode;

    [Fact]
    public async Task A_fresh_database_has_no_programs_or_year_levels()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        Assert.Empty(await ListAsync(superAdmin, "/api/program"));
        Assert.Empty(await ListAsync(superAdmin, "/api/year-level"));
        Assert.Empty(await ListAsync(superAdmin, "/api/program/active"));
        Assert.Empty(await ListAsync(superAdmin, "/api/year-level/active"));
    }

    [Fact]
    public async Task A_program_has_only_a_name()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var created = await superAdmin.Client.PostAsJsonAsync("/api/program", new
        {
            name = $"BSIT-{Guid.NewGuid():N}",
            description = "ignored",
            code = "ignored"
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.TryGetProperty("description", out _));
        Assert.False(body.TryGetProperty("code", out _));
    }

    [Fact]
    public async Task The_super_admin_creates_renames_deactivates_and_reactivates_a_program()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var name = $"BSIT-{Guid.NewGuid():N}";
        var created = await CreateProgramAsync(superAdmin, name);
        var programId = created.GetProperty("programId").GetInt32();
        Assert.False(created.GetProperty("isDeactivated").GetBoolean());

        var renamedName = $"BSCS-{Guid.NewGuid():N}";
        var renamed = await superAdmin.Client.PutAsJsonAsync($"/api/program/{programId}", new { name = renamedName });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(renamedName, (await renamed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString());

        Assert.Equal(HttpStatusCode.OK, await SetProgramActiveAsync(superAdmin, programId, false));
        Assert.Contains(await ListAsync(superAdmin, "/api/program"),
            p => p.GetProperty("programId").GetInt32() == programId && p.GetProperty("isDeactivated").GetBoolean());
        Assert.DoesNotContain(await ListAsync(superAdmin, "/api/program/active"),
            p => p.GetProperty("programId").GetInt32() == programId);

        Assert.Equal(HttpStatusCode.OK, await SetProgramActiveAsync(superAdmin, programId, true));
        Assert.Contains(await ListAsync(superAdmin, "/api/program/active"),
            p => p.GetProperty("programId").GetInt32() == programId);
    }

    [Fact]
    public async Task The_super_admin_creates_renames_deactivates_and_reactivates_a_year_level()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var created = await CreateYearLevelAsync(superAdmin, $"Y-{Guid.NewGuid():N}", 3);
        var yearLevelId = created.GetProperty("yearLevelId").GetInt32();
        Assert.Equal(3, created.GetProperty("sortOrder").GetInt32());

        var renamedName = $"Y-renamed-{Guid.NewGuid():N}";
        var updated = await superAdmin.Client.PutAsJsonAsync(
            $"/api/year-level/{yearLevelId}", new { name = renamedName, sortOrder = 7 });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(renamedName, updatedBody.GetProperty("name").GetString());
        Assert.Equal(7, updatedBody.GetProperty("sortOrder").GetInt32());

        Assert.Equal(HttpStatusCode.OK, await SetYearLevelActiveAsync(superAdmin, yearLevelId, false));
        Assert.Contains(await ListAsync(superAdmin, "/api/year-level"),
            y => y.GetProperty("yearLevelId").GetInt32() == yearLevelId && y.GetProperty("isDeactivated").GetBoolean());
        Assert.DoesNotContain(await ListAsync(superAdmin, "/api/year-level/active"),
            y => y.GetProperty("yearLevelId").GetInt32() == yearLevelId);

        Assert.Equal(HttpStatusCode.OK, await SetYearLevelActiveAsync(superAdmin, yearLevelId, true));
        Assert.Contains(await ListAsync(superAdmin, "/api/year-level/active"),
            y => y.GetProperty("yearLevelId").GetInt32() == yearLevelId);
    }

    [Fact]
    public async Task Picker_reads_return_only_active_year_levels_ordered_by_sort_order()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var third = await CreateYearLevelAsync(superAdmin, $"Third-{Guid.NewGuid():N}", 30);
        var first = await CreateYearLevelAsync(superAdmin, $"First-{Guid.NewGuid():N}", 10);
        var second = await CreateYearLevelAsync(superAdmin, $"Second-{Guid.NewGuid():N}", 20);
        var retiredId = (await CreateYearLevelAsync(superAdmin, $"Retired-{Guid.NewGuid():N}", 5))
            .GetProperty("yearLevelId").GetInt32();
        await SetYearLevelActiveAsync(superAdmin, retiredId, false);

        var picker = await ListAsync(superAdmin, "/api/year-level/active");
        Assert.Equal(
            new[]
            {
                first.GetProperty("yearLevelId").GetInt32(),
                second.GetProperty("yearLevelId").GetInt32(),
                third.GetProperty("yearLevelId").GetInt32()
            },
            picker.Select(y => y.GetProperty("yearLevelId").GetInt32()));
    }

    [Fact]
    public async Task A_program_name_cannot_be_reused_even_after_deactivation()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var name = $"Dup-{Guid.NewGuid():N}";
        var programId = (await CreateProgramAsync(superAdmin, name)).GetProperty("programId").GetInt32();

        var duplicate = await superAdmin.Client.PostAsJsonAsync("/api/program", new { name });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(
            (await duplicate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()));

        await SetProgramActiveAsync(superAdmin, programId, false);
        var afterDeactivation = await superAdmin.Client.PostAsJsonAsync("/api/program", new { name });
        Assert.Equal(HttpStatusCode.Conflict, afterDeactivation.StatusCode);

        var other = (await CreateProgramAsync(superAdmin, $"Other-{Guid.NewGuid():N}"))
            .GetProperty("programId").GetInt32();
        var renameToTaken = await superAdmin.Client.PutAsJsonAsync($"/api/program/{other}", new { name });
        Assert.Equal(HttpStatusCode.Conflict, renameToTaken.StatusCode);
    }

    [Fact]
    public async Task A_year_level_name_cannot_be_reused_even_after_deactivation()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        var name = $"Dup-{Guid.NewGuid():N}";
        var yearLevelId = (await CreateYearLevelAsync(superAdmin, name, 1)).GetProperty("yearLevelId").GetInt32();

        var duplicate = await superAdmin.Client.PostAsJsonAsync("/api/year-level", new { name, sortOrder = 2 });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        await SetYearLevelActiveAsync(superAdmin, yearLevelId, false);
        var afterDeactivation = await superAdmin.Client.PostAsJsonAsync("/api/year-level", new { name, sortOrder = 2 });
        Assert.Equal(HttpStatusCode.Conflict, afterDeactivation.StatusCode);

        var other = (await CreateYearLevelAsync(superAdmin, $"Other-{Guid.NewGuid():N}", 2))
            .GetProperty("yearLevelId").GetInt32();
        var renameToTaken = await superAdmin.Client.PutAsJsonAsync(
            $"/api/year-level/{other}", new { name, sortOrder = 2 });
        Assert.Equal(HttpStatusCode.Conflict, renameToTaken.StatusCode);
    }

    [Fact]
    public async Task Names_are_required()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await superAdmin.Client.PostAsJsonAsync("/api/program", new { name = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await superAdmin.Client.PostAsJsonAsync("/api/year-level", new { name = " ", sortOrder = 1 })).StatusCode);
    }

    [Fact]
    public async Task Updating_or_changing_the_status_of_a_missing_item_is_not_found()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        const int missingId = 999_999;

        Assert.Equal(HttpStatusCode.NotFound,
            (await superAdmin.Client.PutAsJsonAsync($"/api/program/{missingId}", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await SetProgramActiveAsync(superAdmin, missingId, false));
        Assert.Equal(HttpStatusCode.NotFound,
            (await superAdmin.Client.PutAsJsonAsync($"/api/year-level/{missingId}", new { name = "X", sortOrder = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await SetYearLevelActiveAsync(superAdmin, missingId, false));
    }

    [Theory]
    [InlineData(Roles.DepartmentAdmin)]
    [InlineData(Roles.DepartmentOfficer)]
    [InlineData(Roles.Student)]
    public async Task Only_the_super_admin_manages_programs_and_year_levels(string role)
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var programId = (await CreateProgramAsync(superAdmin, $"P-{Guid.NewGuid():N}")).GetProperty("programId").GetInt32();
        var yearLevelId = (await CreateYearLevelAsync(superAdmin, $"Y-{Guid.NewGuid():N}", 1)).GetProperty("yearLevelId").GetInt32();

        var session = await app.LoginAsRoleAsync(role);

        Assert.Equal(HttpStatusCode.Forbidden, (await session.GetAsync("/api/program")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await session.Client.PostAsJsonAsync("/api/program", new { name = $"X-{Guid.NewGuid():N}" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await session.Client.PutAsJsonAsync($"/api/program/{programId}", new { name = $"X-{Guid.NewGuid():N}" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await SetProgramActiveAsync(session, programId, false));

        Assert.Equal(HttpStatusCode.Forbidden, (await session.GetAsync("/api/year-level")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await session.Client.PostAsJsonAsync("/api/year-level", new { name = $"X-{Guid.NewGuid():N}", sortOrder = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await session.Client.PutAsJsonAsync($"/api/year-level/{yearLevelId}", new { name = $"X-{Guid.NewGuid():N}", sortOrder = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await SetYearLevelActiveAsync(session, yearLevelId, false));

        var still = await ListAsync(superAdmin, "/api/program");
        Assert.False(still.Single(p => p.GetProperty("programId").GetInt32() == programId)
            .GetProperty("isDeactivated").GetBoolean());
    }

    [Fact]
    public async Task Management_endpoints_require_authentication()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var anonymous = app.CreateSession();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/program")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.Client.PostAsJsonAsync("/api/program", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/year-level")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.Client.PostAsJsonAsync("/api/year-level", new { name = "X", sortOrder = 1 })).StatusCode);
    }

    [Fact]
    public async Task Picker_reads_are_open_to_signup_and_return_only_active_items()
    {
        using var app = await SeamsWebApplicationFactory.CreateInitializedAsync();
        var superAdmin = await app.LoginAsSuperAdminAsync();
        var retiredProgram = (await CreateProgramAsync(superAdmin, $"Retired-{Guid.NewGuid():N}"))
            .GetProperty("programId").GetInt32();
        var activeProgramName = $"Active-{Guid.NewGuid():N}";
        await CreateProgramAsync(superAdmin, activeProgramName);
        await SetProgramActiveAsync(superAdmin, retiredProgram, false);

        var anonymous = app.CreateSession();
        var response = await anonymous.GetAsync("/api/program/active");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var programs = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Contains(programs, p => p.GetProperty("name").GetString() == activeProgramName);
        Assert.DoesNotContain(programs, p => p.GetProperty("programId").GetInt32() == retiredProgram);

        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/year-level/active")).StatusCode);
    }
}
