using SeamsApp.DTOs.YearLevel;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IYearLevelService
    {
        Task<IEnumerable<YearLevelResponse>> GetAllAsync();
        Task<IEnumerable<YearLevelResponse>> GetActiveAsync();
        Task<YearLevelResponse> CreateAsync(YearLevelRequest request);
        Task<YearLevelResponse?> UpdateAsync(int yearLevelId, YearLevelRequest request);
        Task<YearLevelResponse?> SetActiveAsync(int yearLevelId, bool isActive);
    }
}
