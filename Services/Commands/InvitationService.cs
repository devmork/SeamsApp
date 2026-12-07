using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class InvitationService : IInvitationService
    {
        private static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);

        private readonly SeamsDbContext _dbContext;
        private readonly UserManager<User> _userManager;
        private readonly IEmailService _emailService;
        private readonly IConfiguration _configuration;

        public InvitationService(
            SeamsDbContext dbContext,
            UserManager<User> userManager,
            IEmailService emailService,
            IConfiguration configuration)
        {
            _dbContext = dbContext;
            _userManager = userManager;
            _emailService = emailService;
            _configuration = configuration;
        }

        public async Task IssueAsync(School school, string email)
        {
            var normalized = email.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(normalized))
                throw new InvalidOperationException("Admin email is required.");
            if (await _userManager.FindByEmailAsync(normalized) != null)
                throw new InvalidOperationException($"A user with email '{normalized}' already exists.");

            // Re-inviting the same school+email replaces the outstanding token.
            var outstanding = await _dbContext.SchoolAdminInvitations
                .Where(i => i.SchoolId == school.SchoolId
                         && i.Email == normalized
                         && i.AcceptedAt == null)
                .ToListAsync();
            _dbContext.SchoolAdminInvitations.RemoveRange(outstanding);

            var token = GenerateToken();
            _dbContext.SchoolAdminInvitations.Add(new SchoolAdminInvitation
            {
                SchoolId = school.SchoolId,
                Email = normalized,
                TokenHash = Hash(token),
                ExpiresAt = DateTime.UtcNow.Add(InvitationLifetime)
            });
            await _dbContext.SaveChangesAsync();

            await _emailService.SendSchoolAdminInvitationEmailAsync(
                normalized, school.Name, BuildAcceptLink(token));
        }

        public async Task AcceptAsync(string token, string password)
        {
            var hash = Hash(token);
            var invitation = await _dbContext.SchoolAdminInvitations
                .Include(i => i.School)
                .FirstOrDefaultAsync(i => i.TokenHash == hash)
                ?? throw new InvalidOperationException("This invitation is invalid.");

            if (invitation.AcceptedAt != null)
                throw new InvalidOperationException("This invitation has already been used.");
            if (invitation.ExpiresAt < DateTime.UtcNow)
                throw new InvalidOperationException("This invitation has expired. Ask for a new one.");
            if (await _userManager.FindByEmailAsync(invitation.Email) != null)
                throw new InvalidOperationException("A user with this email already exists.");

            var user = new User
            {
                UserName = invitation.Email,
                Email = invitation.Email,
                EmailConfirmed = true,
                IsActive = 1,
                SchoolId = invitation.SchoolId,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            var result = await _userManager.CreateAsync(user, password);
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Failed to create the account: {string.Join("; ", result.Errors.Select(e => e.Description))}");

            // School invitations still exist until the School tier is deleted (#46); the
            // accepted account is a school-bound super admin in the interim.
            await IdentityRoleUtility.ReplaceRoleAsync(_userManager, user, Roles.SuperAdmin);

            invitation.AcceptedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();
        }

        public async Task ReissueAsync(int schoolId, string email)
        {
            var school = await _dbContext.Schools.FindAsync(schoolId)
                ?? throw new InvalidOperationException($"School '{schoolId}' does not exist.");
            await IssueAsync(school, email);
        }

        private string BuildAcceptLink(string token)
        {
            var baseUrl = _configuration["Frontend:BaseUrl"] ?? "http://localhost:5173";
            return $"{baseUrl.TrimEnd('/')}/accept-invitation?token={Uri.EscapeDataString(token)}";
        }

        private static string GenerateToken()
        {
            var bytes = RandomNumberGenerator.GetBytes(32);
            return Convert.ToBase64String(bytes)
                .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        private static string Hash(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }
}
