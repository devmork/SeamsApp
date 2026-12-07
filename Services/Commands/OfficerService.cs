using Microsoft.AspNetCore.Identity;
using SeamsApp.DTOs.Officer;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class OfficerService : IOfficerService
    {
        private readonly UserManager<User> _userManager;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IEmailService _emailService;

        public OfficerService(
            UserManager<User> userManager,
            IHttpContextAccessor httpContextAccessor,
            IEmailService emailService)
        {
            _userManager = userManager;
            _httpContextAccessor = httpContextAccessor;
            _emailService = emailService;
        }

        /// <summary>
        /// Invites a brand-new department officer account into the acting department
        /// admin's department, with an emailed temporary password. An email that already
        /// belongs to any account is refused — existing accounts are never converted,
        /// and no Student record is ever attached to an officer account.
        /// </summary>
        public async Task<int> CreateOfficerAccountAsync(string email)
        {
            var normalized = email.Trim().ToLowerInvariant();
            if (await _userManager.FindByEmailAsync(normalized) != null)
                throw new InvalidOperationException($"A user with email '{normalized}' already exists.");

            var actingId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);
            var acting = await _userManager.FindByIdAsync(actingId.ToString());
            if (acting?.DepartmentId == null)
                throw new InvalidOperationException("You are not assigned to a department.");

            var tempPassword = EmailUtility.GenerateTempPassword();
            var officer = new User
            {
                UserName = normalized,
                Email = normalized,
                EmailConfirmed = true,
                IsActive = 1,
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

        /// <summary>
        /// Removes a department officer outright: the user and role records are
        /// hard-deleted, so the officer can no longer authenticate and the email is
        /// reusable for a fresh invite. Only the officer's own department admin or a
        /// super admin may remove an officer; there is no demotion path.
        /// </summary>
        public async Task<int?> RemoveOfficerAsync(int userId)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
                return null;

            if (!await _userManager.IsInRoleAsync(user, Roles.DepartmentOfficer))
                throw new InvalidOperationException("This user is not a department officer.");

            var httpContext = _httpContextAccessor.HttpContext!;
            if (!httpContext.User.IsInRole(Roles.SuperAdmin))
            {
                // The acting department admin may only remove officers of their own department.
                var actingId = ClaimsUtility.GetUserIdFromClaims(httpContext);
                var acting = await _userManager.FindByIdAsync(actingId.ToString());
                if (acting?.DepartmentId == null || user.DepartmentId != acting.DepartmentId)
                    throw new InvalidOperationException(
                        "You can only remove department officers in your own department.");
            }

            var deleted = await _userManager.DeleteAsync(user);
            if (!deleted.Succeeded)
                throw new InvalidOperationException(
                    $"Failed to remove the officer: {string.Join("; ", deleted.Errors.Select(e => e.Description))}");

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

            // Officer accounts are standalone: they carry no Student record, so the
            // response is built from the account itself alone.
            return users.Select(user => new OfficerResponse
            {
                UserId = user.Id,
                Email = user.Email ?? string.Empty,
                FirstName = string.Empty,
                MiddleName = string.Empty,
                LastName = string.Empty,
                Suffix = string.Empty,
                SchoolStudentId = string.Empty,
                YearLevel = string.Empty,
                Course = string.Empty,
                PhotoUrl = string.Empty
            }).ToList();
        }
    }
}
