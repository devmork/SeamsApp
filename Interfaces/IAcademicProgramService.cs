using SeamsApp.DTOs.AcademicProgram;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IAcademicProgramService
    {
        Task<IEnumerable<AcademicProgramResponse>> GetAllAsync();
        Task<IEnumerable<AcademicProgramResponse>> GetActiveAsync();
        Task<AcademicProgramResponse> CreateAsync(AcademicProgramRequest request);
        Task<AcademicProgramResponse?> UpdateAsync(int programId, AcademicProgramRequest request);
        Task<AcademicProgramResponse?> SetActiveAsync(int programId, bool isActive);
    }
}
