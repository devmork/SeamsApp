using SeamsApp.DTOs.School;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface ISchoolService
    {
        Task<IEnumerable<SchoolResponse>> GetAllAsync();
        Task<SchoolResponse> RegisterAsync(RegisterSchoolRequest request);
        Task<SchoolResponse?> UpdateSubscriptionAsync(int schoolId, string status);
        Task<SchoolResponse?> SetActiveAsync(int schoolId, int active);
    }
}
