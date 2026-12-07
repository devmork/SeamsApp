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
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IEmailService _emailService;

        public OfficerService(
            SeamsDbContext dbContext,
            UserManager<User> userManager,
            IHttpContextAccessor httpContextAccessor,
            IEmailService emailService)
        {
            _dbContext = dbContext;
            _userManager = userManager;
            _httpContextAccessor = httpContextAccessor;
            _emailService = emailService;
        }

        public async Task<int> CreateOfficerAccountAsync(string email)
        {
            var normalized = email.Trim().ToLowerInvariant();
            if (await _userManager.FindByEmailAsync(normalized) != null)
                throw new InvalidOperationException($"A user with email '{normalized}' already exists.");

            var actingId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);
            var acting = await _userManager.FindByIdAsync(actingId.ToString());
            if (acting?.DepartmentId == null || acting.SchoolId == null)
                throw new InvalidOperationException("You are not assigned to a department.");

            var tempPassword = EmailUtility.GenerateTempPassword();
            var officer = new User
            {
                UserName = normalized,
                Email = normalized,
                EmailConfirmed = true,
                IsActive = 1,
                SchoolId = acting.SchoolId,
                DepartmentId = acting.DepartmentId,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            var created = await _userManager.CreateAsync(officer, tempPassword);
            if (!created.Succeeded)
                throw new InvalidOperationException(
                    $"Failed to create the officer: {string.Join("; ", created.Errors.Select(e => e.Description))}");

            await IdentityRoleUtility.ReplaceRoleAsync(_userManager, officer, Roles.DepartmentOfficer);

            await _emailService.SendAccountCreatedEmailAsync(normalized, "department officer", tempPassword);

            return officer.Id;
        }

        public async Task<int> CreateOfficerAsync(int userId)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
                return 0;

            if (await _userManager.IsInRoleAsync(user, Roles.DepartmentOfficer))
                return user.Id;

            // Officers belong to the acting department admin's department. An officer is
            // never transferred: a user already bound elsewhere is refused.
            var actingId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);
            var acting = await _userManager.FindByIdAsync(actingId.ToString());
            if (acting?.DepartmentId is int departmentId)
            {
                if (user.DepartmentId != null && user.DepartmentId != departmentId)
                    throw new InvalidOperationException(
                        "This user belongs to another department; officers are not transferred.");
                user.DepartmentId = departmentId;
            }

            // Single-role app: promoting replaces any existing role (e.g. student).
            await IdentityRoleUtility.ReplaceRoleAsync(_userManager, user, Roles.DepartmentOfficer);

            return user.Id;
        }

        public async Task<int> RemoveOfficerAsync(int userId)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
                return 0;

            if (!await _userManager.IsInRoleAsync(user, Roles.DepartmentOfficer))
                return 0;

            // Demoted officers fall back to the student role and leave their department:
            // a student carries no department binding.
            user.DepartmentId = null;
            await IdentityRoleUtility.ReplaceRoleAsync(_userManager, user, Roles.Student);

            return user.Id;
        }

        public async Task<IEnumerable<OfficerResponse>> GetAllOfficers()
        {
            var actingId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);
            var acting = await _userManager.FindByIdAsync(actingId.ToString());
            var departmentId = acting?.DepartmentId;

            var users = await _userManager.GetUsersInRoleAsync(Roles.DepartmentOfficer);
            if (departmentId != null)
                users = users.Where(u => u.DepartmentId == departmentId).ToList();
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

