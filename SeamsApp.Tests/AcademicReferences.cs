using System.Net.Http.Json;
using System.Text.Json;

namespace SeamsApp.Tests;

/// <summary>
/// Creates and retires programs and year levels through the super admin's real
/// management endpoints, so tests can reference them by id.
/// </summary>
public static class AcademicReferences
{
    public static async Task<int> CreateYearLevelAsync(ApiSession superAdmin, string? name = null, int sortOrder = 1)
    {
        var response = await superAdmin.Client.PostAsJsonAsync("/api/year-level", new
        {
            name = name ?? $"Year-{Guid.NewGuid():N}",
            sortOrder
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("yearLevelId").GetInt32();
    }

    public static async Task<int> CreateProgramAsync(ApiSession superAdmin, string? name = null)
    {
        var response = await superAdmin.Client.PostAsJsonAsync("/api/program", new
        {
            name = name ?? $"Program-{Guid.NewGuid():N}"
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("programId").GetInt32();
    }

    public static async Task SetYearLevelActiveAsync(ApiSession superAdmin, int yearLevelId, bool isActive)
    {
        (await superAdmin.Client.PatchAsJsonAsync($"/api/year-level/{yearLevelId}/status", new { isActive }))
            .EnsureSuccessStatusCode();
    }

    public static async Task SetProgramActiveAsync(ApiSession superAdmin, int programId, bool isActive)
    {
        (await superAdmin.Client.PatchAsJsonAsync($"/api/program/{programId}/status", new { isActive }))
            .EnsureSuccessStatusCode();
    }
}
