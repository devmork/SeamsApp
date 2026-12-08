using SeamsApp.DTOs.Department;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IDepartmentService
    {
        Task<IEnumerable<DepartmentResponse>> GetAllAsync();
        Task<DepartmentResponse> CreateAsync(CreateDepartmentRequest request);
        Task<DepartmentResponse?> UpdateAsync(int departmentId, UpdateDepartmentRequest request);
        Task DeleteAsync(int departmentId);
    }
}
