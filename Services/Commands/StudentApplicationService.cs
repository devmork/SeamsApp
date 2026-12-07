using AutoMapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.StudentApplication;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Models.Base;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class StudentApplicationService : IStudentApplicationService
    {

        // UNVERIFIED = 0
        // PENDING = 1
        // APPROVED = 2
        // REJECTED = 3


        private readonly IMapper _mapper;
        private readonly SeamsDbContext _dbContext;
        private readonly UserManager<User> _userManager;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IEmailService _emailService;

        private const int OtpLengthDigits = 6;
        private static readonly TimeSpan OtpValidity = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan OtpResendCooldown = TimeSpan.FromSeconds(30);

        public StudentApplicationService(
             IMapper mapper,
             SeamsDbContext dbContext,
             UserManager<User> userManager,
             IHttpContextAccessor httpContextAccessor,
             IEmailService emailService)
        {
            _dbContext = dbContext;
            _mapper = mapper;
            _userManager = userManager;
            _httpContextAccessor = httpContextAccessor;
            _emailService = emailService;
        }
        public async Task<StudentApplicationResponse> CreateStudentApplication(StudentApplicationRequest request)
        {
            var normalizedEmail = request.Email!.Trim().ToLowerInvariant();

            // The school is inferred from the applicant's email domain; a domain no
            // school allows means signup is not available.
            var domain = normalizedEmail.Contains('@')
                ? normalizedEmail[(normalizedEmail.LastIndexOf('@') + 1)..]
                : string.Empty;
            var schoolId = await _dbContext.SchoolEmailDomains
                .Where(d => d.Domain == domain)
                .Select(d => (int?)d.SchoolId)
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException(
                    "Signup is not available for this email domain.");

            var duplicateEmailApplication = await _dbContext.StudentApplications
                        .AnyAsync(a => a.Email != null
                                    && a.Email.ToLower() == normalizedEmail
                                    && a.Status != 0
                                    && a.Status != 3);

            if (duplicateEmailApplication)
            {
                throw new InvalidOperationException(
                    "An application with this email already exists.");
            }

            var duplicateSchoolId = await _dbContext.StudentApplications
                    .AnyAsync(a => a.SchoolStudentId == request.SchoolStudentId
                                && a.Status != 0
                                && a.Status != 3);

            if (duplicateSchoolId)
            {
                throw new InvalidOperationException(
                    "An application with this School Student ID already exists.");
            }

            var existingUser = await _dbContext.Users
                    .AnyAsync(u => u.Email != null
                                && u.Email.ToLower() == normalizedEmail);

            if (existingUser)
            {
                throw new InvalidOperationException(
                    "An account with this email already exists.");
            }

            var staleUnverified = await _dbContext.StudentApplications
                .FirstOrDefaultAsync(a =>
                    a.Status == 0 &&
                    ((a.Email != null && a.Email.ToLower() == normalizedEmail)
                     || a.SchoolStudentId == request.SchoolStudentId));

            StudentApplication studentApplication;

            if (staleUnverified != null)
            {
                _mapper.Map(request, staleUnverified);
                staleUnverified.Email = request.Email.Trim();
                staleUnverified.SchoolId = schoolId;
                staleUnverified.Status = 0; // still UNVERIFIED
                staleUnverified.SubmittedAt = DateTime.UtcNow;
                studentApplication = staleUnverified;
            }
            else
            {
                studentApplication = _mapper.Map<StudentApplication>(request);
                studentApplication.Email = request.Email.Trim();
                studentApplication.SchoolId = schoolId;
                studentApplication.Status = 0; // UNVERIFIED � awaiting OTP
                studentApplication.SubmittedAt = DateTime.UtcNow;
                _dbContext.StudentApplications.Add(studentApplication);
            }

            var otp = EmailUtility.GenerateOtp();
            studentApplication.OtpCodeHash = EmailUtility.HashOtp(otp);
            studentApplication.OtpExpiresAt = DateTime.UtcNow.Add(OtpValidity);
            studentApplication.OtpLastSentAt = DateTime.UtcNow;
            studentApplication.EmailVerified = false;

            await _dbContext.SaveChangesAsync();
            await _emailService.SendOtpEmailAsync(studentApplication.Email, otp);
            return _mapper.Map<StudentApplicationResponse>(studentApplication);
        }
        public async Task<int> ApproveStudentApplication(int studentApplicationId)
        {
            var userId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);

            var existingStudentApplication = await _dbContext.StudentApplications.FindAsync(studentApplicationId);
            if (existingStudentApplication == null)
            {
                return 0;
            }

            // Guard: the application belongs to the reviewer's school. The seeded super
            // admin is bound to no school and reviews applications from every school
            // (the school scoping itself disappears with the School tier in #46).
            var reviewerSchoolId = await GetCurrentUserSchoolIdAsync();
            if (reviewerSchoolId != null
                && existingStudentApplication.SchoolId != reviewerSchoolId)
                throw new InvalidOperationException("This application does not belong to your school.");

            // Guard: only pending can be approved
            if (existingStudentApplication.Status != 1)
                throw new InvalidOperationException("Only pending applications can be approved.");

            if (!existingStudentApplication.EmailVerified)
                throw new InvalidOperationException("Applicant has not verified their email.");

            // Guard: email already registered as a user
            var emailInUse = await _dbContext.Users
                .AnyAsync(u => u.Email != null
                            && u.Email.ToLower() == existingStudentApplication.Email!.ToLower());

            if (emailInUse)
                throw new InvalidOperationException("A user with this email already exists.");

            var tempPassword = EmailUtility.GenerateTempPassword();

            using var transaction = await _dbContext.Database.BeginTransactionAsync();
            int newStudentId;
            try
            {
                var user = new User
                {
                    UserName = existingStudentApplication.Email,
                    Email = existingStudentApplication.Email,
                    EmailConfirmed = true,
                    IsActive = 1,
                    SchoolId = existingStudentApplication.SchoolId,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                var createUserResult = await _userManager.CreateAsync(user, tempPassword);
                if (!createUserResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to create user: {string.Join("; ", createUserResult.Errors.Select(e => e.Description))}");
                }

                var assignRoleResult = await _userManager.AddToRoleAsync(user, Roles.Student);
                if (!assignRoleResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to assign student role: {string.Join("; ", assignRoleResult.Errors.Select(e => e.Description))}");
                }

                var student = new Student
                {
                    UserId = user.Id,
                    FirstName = existingStudentApplication.FirstName,
                    MiddleName = existingStudentApplication.MiddleName,
                    LastName = existingStudentApplication.LastName,
                    Suffix = existingStudentApplication.Suffix,
                    SchoolStudentId = existingStudentApplication.SchoolStudentId,
                    YearLevel = existingStudentApplication.YearLevel,
                    Course = existingStudentApplication.Course,
                    PhotoUrl = existingStudentApplication.PhotoUrl,
                    Status = 1, // ACTIVE
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                _dbContext.Students.Add(student);

                existingStudentApplication.Status = 2;
                existingStudentApplication.ReviewedBy = userId;
                existingStudentApplication.ReviewedAt = DateTime.UtcNow;

                _dbContext.StudentApplications.Update(existingStudentApplication);

                await _dbContext.SaveChangesAsync();
                await transaction.CommitAsync();

                newStudentId = student.StudentId;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }

            // Send outside the transaction � a slow/failed email should never
            // hold the DB transaction open or roll back a successful approval.
            await _emailService.SendApplicationApprovedEmailAsync(
                existingStudentApplication.Email,
                existingStudentApplication.FirstName,
                tempPassword);

            return newStudentId;

        }
        public async Task<int> RejectStudentApplication(int studentApplicationId)
        {
            var existingStudentApplication = await _dbContext.StudentApplications.FindAsync(studentApplicationId);
            if (existingStudentApplication == null)
            {
                return 0;
            }

            var reviewerSchoolId = await GetCurrentUserSchoolIdAsync();
            if (reviewerSchoolId != null
                && existingStudentApplication.SchoolId != reviewerSchoolId)
                throw new InvalidOperationException("This application does not belong to your school.");

            if (existingStudentApplication.Status != 1)
                throw new InvalidOperationException("Only pending applications can be rejected.");

            var userId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);

            existingStudentApplication.Status = 3;
            existingStudentApplication.ReviewedBy = userId;
            existingStudentApplication.ReviewedAt = DateTime.UtcNow;

            _dbContext.StudentApplications.Update(existingStudentApplication);
            return await _dbContext.SaveChangesAsync();
        }

        public async Task VerifyEmailAsync(string email, string code)
        {
            var normalizedEmail = email.Trim().ToLowerInvariant();

            var application = await _dbContext.StudentApplications
                .FirstOrDefaultAsync(a => a.Email != null
                                        && a.Email.ToLower() == normalizedEmail
                                        && a.Status == 0)
                ?? throw new InvalidOperationException("No pending verification found for this email.");

            if (application.OtpExpiresAt == null || application.OtpExpiresAt < DateTime.UtcNow)
                throw new InvalidOperationException("Verification code has expired. Please request a new one.");

            if (application.OtpFailedAttempts >= 3)
                throw new InvalidOperationException(
                    "Too many failed attempts. Please request a new code.");

            if (string.IsNullOrEmpty(application.OtpCodeHash) || !EmailUtility.VerifyOtp(code, application.OtpCodeHash))
                throw new InvalidOperationException("Invalid verification code.");

            application.EmailVerified = true;
            application.Status = 1; // now PENDING � visible to admin
            application.OtpCodeHash = null;
            application.OtpExpiresAt = null;
            application.SubmittedAt = DateTime.UtcNow; // submission is now finalized for admin review

            await _dbContext.SaveChangesAsync();
        }

        public async Task ResendVerificationAsync(string email)
        {
            var normalizedEmail = email.Trim().ToLowerInvariant();

            var application = await _dbContext.StudentApplications
                .FirstOrDefaultAsync(a => a.Email != null
                                        && a.Email.ToLower() == normalizedEmail
                                        && a.Status == 0)
                ?? throw new InvalidOperationException("No pending verification found for this email.");

            if (application.OtpLastSentAt != null
                && application.OtpLastSentAt > DateTime.UtcNow.Subtract(OtpResendCooldown))
            {
                throw new InvalidOperationException("Please wait before requesting another code.");
            }

            var otp = EmailUtility.GenerateOtp();
            application.OtpCodeHash = EmailUtility.HashOtp(otp);
            application.OtpExpiresAt = DateTime.UtcNow.Add(OtpValidity);
            application.OtpLastSentAt = DateTime.UtcNow;

            await _dbContext.SaveChangesAsync();

            await _emailService.SendOtpEmailAsync(application.Email, otp);
        }

        public async Task<IEnumerable<StudentApplicationResponse>> GetAllPendingStudentApplicationsAsync()
        {
            var applications = await ApplicationsOfMySchoolAsync(1);
            return _mapper.Map<IEnumerable<StudentApplicationResponse>>(applications);
        }
        public async Task<IEnumerable<StudentApplicationResponse>> GetAllApprovedStudentApplicationsAsync()
        {
            var applications = await ApplicationsOfMySchoolAsync(2);
            return _mapper.Map<IEnumerable<StudentApplicationResponse>>(applications);
        }

        public async Task<IEnumerable<StudentApplicationResponse>> GetAllRejectedStudentApplicationsAsync()
        {
            var applications = await ApplicationsOfMySchoolAsync(3);
            return _mapper.Map<IEnumerable<StudentApplicationResponse>>(applications);
        }

        public async Task<IEnumerable<StudentApplicationResponse>> GetAllStudentApplicationsAsync()
        {
            var schoolId = await GetCurrentUserSchoolIdAsync();
            var query = _dbContext.StudentApplications.AsQueryable();
            if (schoolId != null)
                query = query.Where(app => app.SchoolId == schoolId);
            var applications = await query.ToListAsync();
            return _mapper.Map<IEnumerable<StudentApplicationResponse>>(applications);
        }

        /// <summary>
        /// Applications with the given status, limited to the caller's school when the
        /// caller is school-bound; the school-less seeded super admin sees all schools.
        /// </summary>
        private async Task<List<StudentApplication>> ApplicationsOfMySchoolAsync(int status)
        {
            var schoolId = await GetCurrentUserSchoolIdAsync();
            var query = _dbContext.StudentApplications.AsQueryable();
            if (schoolId != null)
                query = query.Where(app => app.SchoolId == schoolId);
            return await query
                .Where(app => app.Status == status)
                .ToListAsync();
        }

        private async Task<int?> GetCurrentUserSchoolIdAsync()
        {
            var userId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);
            return await _dbContext.Users
                .Where(u => u.Id == userId)
                .Select(u => u.SchoolId)
                .FirstOrDefaultAsync();
        }

        public async Task<CheckApplicationAvailabilityResponse> CheckApplicationAvailabilityAsync(string email, string schoolStudentId)
        {
            var normalizedEmail = email.Trim().ToLowerInvariant();

            var emailRegistered = await _dbContext.Users
                .AnyAsync(u => u.Email != null && u.Email.ToLower() == normalizedEmail);

            var emailPending = await _dbContext.StudentApplications
                .AnyAsync(a => a.Email != null
                            && a.Email.ToLower() == normalizedEmail
                            && a.Status != 0
                            && a.Status != 3);

            var schoolStudentIdTaken = await _dbContext.StudentApplications
                .AnyAsync(a => a.SchoolStudentId == schoolStudentId
                            && a.Status != 0
                            && a.Status != 3);

            return new CheckApplicationAvailabilityResponse
            {
                EmailRegistered = emailRegistered,
                EmailPending = emailPending,
                SchoolStudentIdTaken = schoolStudentIdTaken
            };
        }
    }
}

