using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.Officer;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class OfficerService : IOfficerService
    {
        private readonly SeamsDbContext _dbContext;
        private readonly UserManager<User> _userManager;

        public OfficerService(SeamsDbContext dbContext, UserManager<User> userManager)
        {
            _dbContext = dbContext;
            _userManager = userManager;
        }

        public async Task<int> CreateOfficerAsync(int userId)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
                return 0;

            if (await _userManager.IsInRoleAsync(user, Roles.Officer))
                return user.Id;

            // Single-role app: promoting replaces any existing role (e.g. student).
            await IdentityRoleUtility.ReplaceRoleAsync(_userManager, user, Roles.Officer);

            return user.Id;
        }

        public async Task<int> RemoveOfficerAsync(int userId)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
                return 0;

            if (!await _userManager.IsInRoleAsync(user, Roles.Officer))
                return 0;

            // Demoted officers fall back to the student role.
            await IdentityRoleUtility.ReplaceRoleAsync(_userManager, user, Roles.Student);

            return user.Id;
        }

        public async Task<IEnumerable<OfficerResponse>> GetAllOfficers()
        {
            var users = await _userManager.GetUsersInRoleAsync(Roles.Officer);
            if (users.Count == 0)
                return Enumerable.Empty<OfficerResponse>();

            var userIds = users.Select(u => u.Id).ToList();
            var students = await _dbContext.Students
                .Where(s => userIds.Contains(s.UserId))
                .ToDictionaryAsync(s => s.UserId);

            return users.Select(user =>
            {
                students.TryGetValue(user.Id, out var student);
                return new OfficerResponse
                {
                    UserId = user.Id,
                    Email = user.Email ?? string.Empty,
                    FirstName = student?.FirstName ?? string.Empty,
                    MiddleName = student?.MiddleName ?? string.Empty,
                    LastName = student?.LastName ?? string.Empty,
                    Suffix = student?.Suffix ?? string.Empty,
                    SchoolStudentId = student?.SchoolStudentId ?? string.Empty,
                    YearLevel = student?.YearLevel ?? string.Empty,
                    Course = student?.Course ?? string.Empty,
                    PhotoUrl = student?.PhotoUrl ?? string.Empty
                };
            }).ToList();
        }
    }
}

