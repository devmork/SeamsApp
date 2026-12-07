using SeamsApp.DTOs.Officer;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IOfficerService
    {
        Task<int> CreateOfficerAccountAsync(string email);

        /// <summary>
        /// Hard-deletes a department officer account (user + role). Returns the removed
        /// user's id, or null when no such user exists. Throws
        /// <see cref="InvalidOperationException"/> when the target is not a department
        /// officer or the acting department admin does not own the officer's department.
        /// </summary>
        Task<int?> RemoveOfficerAsync(int userId);

        Task<IEnumerable<OfficerResponse>> GetAllOfficers();
    }
}
