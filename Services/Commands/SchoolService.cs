using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.School;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class SchoolService : ISchoolService
    {
        private readonly SeamsDbContext _dbContext;
        private readonly IInvitationService _invitationService;

        public SchoolService(SeamsDbContext dbContext, IInvitationService invitationService)
        {
            _dbContext = dbContext;
            _invitationService = invitationService;
        }

        public async Task<IEnumerable<SchoolResponse>> GetAllAsync()
        {
            var schools = await _dbContext.Schools
                .Include(s => s.Subscription)
                .Include(s => s.EmailDomains)
                .OrderBy(s => s.Name)
                .ToListAsync();

            var responses = new List<SchoolResponse>(schools.Count);
            foreach (var school in schools)
                responses.Add(await ToResponseAsync(school));
            return responses;
        }

        public async Task<SchoolResponse> RegisterAsync(RegisterSchoolRequest request)
        {
            var name = request.Name.Trim();
            if (name.Length == 0)
                throw new InvalidOperationException("School name is required.");

            var domains = request.EmailDomains
                .Select(d => d.Trim().ToLowerInvariant())
                .Where(d => d.Length > 0)
                .Distinct()
                .ToList();

            if (domains.Count == 0)
                throw new InvalidOperationException("At least one email domain is required.");

            var taken = await _dbContext.SchoolEmailDomains
                .Where(d => domains.Contains(d.Domain))
                .Select(d => d.Domain)
                .ToListAsync();
            if (taken.Count > 0)
                throw new InvalidOperationException(
                    $"Email domain(s) already used by another school: {string.Join(", ", taken)}.");

            var school = new School { Name = name, Active = 1 };
            school.Subscription = new Subscription
            {
                Status = SubscriptionStatuses.Active,
                StatusChangedAt = DateTime.UtcNow
            };
            school.EmailDomains = domains
                .Select(d => new SchoolEmailDomain { Domain = d })
                .ToList();

            // Registering a school is one atomic action: school + active subscription +
            // the school admin invitation. The invitation email goes out as the last step.
            using var transaction = await _dbContext.Database.BeginTransactionAsync();
            try
            {
                _dbContext.Schools.Add(school);
                await _dbContext.SaveChangesAsync();

                await _invitationService.IssueAsync(school, request.AdminEmail);

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }

            return await ToResponseAsync(school);
        }

        public async Task<SchoolResponse?> UpdateSubscriptionAsync(int schoolId, string status)
        {
            var normalized = status.Trim().ToLowerInvariant();
            if (!SubscriptionStatuses.IsValid(normalized))
                throw new InvalidOperationException(
                    $"Unknown subscription status '{status}'. Expected one of: {string.Join(", ", SubscriptionStatuses.All)}.");

            var school = await _dbContext.Schools
                .Include(s => s.Subscription)
                .Include(s => s.EmailDomains)
                .FirstOrDefaultAsync(s => s.SchoolId == schoolId);
            if (school == null) return null;

            if (school.Subscription == null)
            {
                school.Subscription = new Subscription { SchoolId = school.SchoolId };
                _dbContext.Subscriptions.Add(school.Subscription);
            }

            school.Subscription.Status = normalized;
            school.Subscription.StatusChangedAt = DateTime.UtcNow;
            school.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();

            return await ToResponseAsync(school);
        }

        public async Task<SchoolResponse?> SetActiveAsync(int schoolId, int active)
        {
            var school = await _dbContext.Schools
                .Include(s => s.Subscription)
                .Include(s => s.EmailDomains)
                .FirstOrDefaultAsync(s => s.SchoolId == schoolId);
            if (school == null) return null;

            school.Active = active;
            school.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();

            return await ToResponseAsync(school);
        }

        private async Task<SchoolResponse> ToResponseAsync(School school) => new()
        {
            SchoolId = school.SchoolId,
            Name = school.Name,
            EmailDomains = school.EmailDomains.Select(d => d.Domain).OrderBy(d => d).ToList(),
            Active = school.Active,
            AdminEmail = await GetAdminEmailAsync(school.SchoolId),
            SubscriptionStatus = school.Subscription?.Status ?? string.Empty,
            StatusChangedAt = school.Subscription?.StatusChangedAt
        };

        /// <summary>The accepted school admin's email, falling back to a pending invitation.</summary>
        private async Task<string?> GetAdminEmailAsync(int schoolId)
        {
            var adminEmail = await (from u in _dbContext.Users
                                    join ur in _dbContext.UserRoles on u.Id equals ur.UserId
                                    join r in _dbContext.Roles on ur.RoleId equals r.Id
                                    where u.SchoolId == schoolId && r.Name == Roles.SchoolAdmin
                                    select u.Email).FirstOrDefaultAsync();
            if (adminEmail != null) return adminEmail;

            return await _dbContext.SchoolAdminInvitations
                .Where(i => i.SchoolId == schoolId && i.AcceptedAt == null)
                .OrderByDescending(i => i.CreatedAt)
                .Select(i => i.Email)
                .FirstOrDefaultAsync();
        }
    }
}
