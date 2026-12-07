using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.Department;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class DepartmentService : IDepartmentService
    {
        private readonly SeamsDbContext _dbContext;
        private readonly UserManager<User> _userManager;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IEmailService _emailService;

        public DepartmentService(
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

        public async Task<IEnumerable<DepartmentResponse>> GetAllAsync()
        {
            // A school-bound super admin sees only their school's departments; the
            // seeded super admin (bound to no school) sees all of them. The school
            // scoping itself disappears with the School tier in #46.
            var schoolId = await GetCallerSchoolIdAsync();

            var query = _dbContext.Departments.AsQueryable();
            if (schoolId != null)
                query = query.Where(d => d.SchoolId == schoolId);

            var departments = await query
                .OrderBy(d => d.Name)
                .ToListAsync();

            var responses = new List<DepartmentResponse>(departments.Count);
            foreach (var department in departments)
                responses.Add(await ToResponseAsync(department));

            return responses;
        }

        public async Task<DepartmentResponse> CreateAsync(CreateDepartmentRequest request)
        {
            // The department belongs to the caller's school, or — for the school-less
            // seeded super admin — to the school named in the request (interim until
            // #46 drops Department.SchoolId).
            var schoolId = await GetCallerSchoolIdAsync() ?? request.SchoolId;
            if (schoolId is not > 0)
                throw new InvalidOperationException(
                    "SchoolId is required: the acting super admin is not assigned to a school.");
            if (!await _dbContext.Schools.AnyAsync(s => s.SchoolId == schoolId))
                throw new InvalidOperationException($"School '{schoolId}' does not exist.");

            var name = request.Name.Trim();
            if (name.Length == 0)
                throw new InvalidOperationException("Department name is required.");

            var adminEmail = request.AdminEmail.Trim().ToLowerInvariant();
            if (await _userManager.FindByEmailAsync(adminEmail) != null)
                throw new InvalidOperationException($"A user with email '{adminEmail}' already exists.");

            if (await _dbContext.Departments.AnyAsync(d => d.SchoolId == schoolId && d.Name == name))
                throw new InvalidOperationException($"A department named '{name}' already exists in this school.");

            var tempPassword = EmailUtility.GenerateTempPassword();

            using var transaction = await _dbContext.Database.BeginTransactionAsync();
            Department department;
            try
            {
                department = new Department
                {
                    SchoolId = schoolId.Value,
                    Name = name,
                    Description = request.Description?.Trim(),
                    Status = 1
                };
                _dbContext.Departments.Add(department);
                await _dbContext.SaveChangesAsync();

                var admin = new User
                {
                    UserName = adminEmail,
                    Email = adminEmail,
                    EmailConfirmed = true,
                    IsActive = 1,
                    SchoolId = schoolId,
                    DepartmentId = department.DepartmentId,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                var created = await _userManager.CreateAsync(admin, tempPassword);
                if (!created.Succeeded)
                    throw new InvalidOperationException(
                        $"Failed to create the department admin: {string.Join("; ", created.Errors.Select(e => e.Description))}");

                await IdentityRoleUtility.ReplaceRoleAsync(_userManager, admin, Roles.DepartmentAdmin);

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }

            // Email outside the transaction: a slow send must not roll back a good department.
            await _emailService.SendAccountCreatedEmailAsync(
                adminEmail, "department admin", tempPassword);

            return await ToResponseAsync(department);
        }

        public async Task<DepartmentResponse?> UpdateAsync(int departmentId, UpdateDepartmentRequest request)
        {
            var schoolId = await GetCallerSchoolIdAsync();
            var query = _dbContext.Departments.AsQueryable();
            if (schoolId != null)
                query = query.Where(d => d.SchoolId == schoolId);
            var department = await query
                .FirstOrDefaultAsync(d => d.DepartmentId == departmentId);
            if (department == null) return null;

            if (request.Name != null)
            {
                var name = request.Name.Trim();
                if (name.Length == 0)
                    throw new InvalidOperationException("Department name cannot be empty.");
                if (await _dbContext.Departments.AnyAsync(d =>
                        d.SchoolId == department.SchoolId && d.Name == name && d.DepartmentId != departmentId))
                    throw new InvalidOperationException($"A department named '{name}' already exists in this school.");
                department.Name = name;
            }
            if (request.Description != null) department.Description = request.Description.Trim();
            if (request.Status != null) department.Status = request.Status.Value;
            department.UpdatedAt = DateTime.UtcNow;

            await _dbContext.SaveChangesAsync();
            return await ToResponseAsync(department);
        }

        public async Task DeleteAsync(int departmentId)
        {
            var schoolId = await GetCallerSchoolIdAsync();
            var query = _dbContext.Departments.AsQueryable();
            if (schoolId != null)
                query = query.Where(d => d.SchoolId == schoolId);
            var department = await query
                .FirstOrDefaultAsync(d => d.DepartmentId == departmentId)
                ?? throw new InvalidOperationException($"Department '{departmentId}' does not exist.");

            var hasPeople = await _dbContext.Users.AnyAsync(u => u.DepartmentId == departmentId);
            var hasEvents = await _dbContext.Events.AnyAsync(e => e.DepartmentId == departmentId);
            if (hasPeople || hasEvents)
                throw new InvalidOperationException(
                    "This department still has an admin, officers, or events. Deactivate it instead.");

            _dbContext.Departments.Remove(department);
            await _dbContext.SaveChangesAsync();
        }

        private async Task<int?> GetCallerSchoolIdAsync()
        {
            var userId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);
            return await _dbContext.Users
                .Where(u => u.Id == userId)
                .Select(u => u.SchoolId)
                .FirstOrDefaultAsync();
        }

        private async Task<DepartmentResponse> ToResponseAsync(Department department)
        {
            var admin = await _dbContext.Users
                .Where(u => u.DepartmentId == department.DepartmentId)
                .Join(_dbContext.UserRoles, u => u.Id, ur => ur.UserId, (u, ur) => new { u, ur })
                .Join(_dbContext.Roles, x => x.ur.RoleId, r => r.Id, (x, r) => new { x.u, r.Name })
                .Where(x => x.Name == Roles.DepartmentAdmin)
                .Select(x => x.u.Email)
                .FirstOrDefaultAsync();

            return new DepartmentResponse
            {
                DepartmentId = department.DepartmentId,
                SchoolId = department.SchoolId,
                Name = department.Name,
                Description = department.Description,
                Status = department.Status,
                AdminEmail = admin,
                OfficerCount = await _dbContext.Users.CountAsync(u => u.DepartmentId == department.DepartmentId),
                EventCount = await _dbContext.Events.CountAsync(e => e.DepartmentId == department.DepartmentId)
            };
        }
    }
}
