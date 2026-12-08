using AutoMapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.Student;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Models.Base;
using SeamsApp.Utilities;
using System.Runtime.Versioning;

namespace SeamsApp.Services
{
    public class StudentService : IStudentService
    {
        private readonly SeamsDbContext _dbContext;
        private readonly IMapper _mapper;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public StudentService(SeamsDbContext dbContext,
                              IMapper mapper,
                              IHttpContextAccessor httpContextAccessor)
        {
            _dbContext = dbContext;
            _mapper = mapper;
            _httpContextAccessor = httpContextAccessor;
        }

        public async Task<int> DeleteStudentByIdAsync(int studentId)
        {
            var student = await _dbContext.Students.FindAsync(studentId);
            if (student == null) return 0;

            // Soft delete: students are never hard-deleted (see AGENTS.md convention).
            student.Status = 0;
            student.UpdatedAt = DateTime.UtcNow;
            _dbContext.Students.Update(student);
            return await _dbContext.SaveChangesAsync();
        }

        public async Task<IEnumerable<StudentResponse>> GetAllActiveStudentAsync()
        {
            var students = await _dbContext.Students
                    .Include(s => s.User)
                    .Where(s => s.Status == 1)
                    .Select(s => new StudentResponse
                    {
                        StudentId = s.StudentId,
                        UserId = s.UserId,
                        FirstName = s.FirstName,
                        MiddleName = s.MiddleName,
                        LastName = s.LastName,
                        Suffix = s.Suffix,
                        Email = s.User.Email,
                        SchoolStudentId = s.SchoolStudentId,
                        YearLevelId = s.YearLevelId,
                        YearLevel = s.YearLevel != null ? s.YearLevel.Name : null,
                        ProgramId = s.ProgramId,
                        Course = s.AcademicProgram != null ? s.AcademicProgram.Name : null,
                        PhotoUrl = s.PhotoUrl
                    })
                    .OrderBy(s => s.LastName)
                    .ToListAsync();

            return _mapper.Map<IEnumerable<StudentResponse>>(students);
        }

        public async Task<StudentResponse?> GetMyProfileAsync(int userId)
        {
            var student = await _dbContext.Students
                .Include(s => s.User)
                .Include(s => s.YearLevel)
                .Include(s => s.AcademicProgram)
                .FirstOrDefaultAsync(s => s.UserId == userId);

            if (student == null)
            {
                return null;
            }

            return _mapper.Map<StudentResponse>(student);
        }

        public async Task<StudentResponse> GetStudentByIdAsync(int studentId)
        {
            var student = await _dbContext.Students
                            .Include(s => s.User)
                            .Include(s => s.YearLevel)
                            .Include(s => s.AcademicProgram)
                            .FirstOrDefaultAsync(s => s.StudentId == studentId);

            if (student == null)
            {
                return null!;
            }

            return _mapper.Map<StudentResponse>(student);
        }

        public async Task<int> UpdateStudentByIdAsync(int studentId, StudentRequest studentRequest)
        {
            if (studentRequest == null)
                return 0;

            var student = await _dbContext.Students.FindAsync(studentId);
            if (student == null) return 0;

            // SchoolStudentId is the natural key used by attendance records; reject changes
            // that would collide with another student.
            if (!string.IsNullOrWhiteSpace(studentRequest.SchoolStudentId) &&
                studentRequest.SchoolStudentId != student.SchoolStudentId &&
                await _dbContext.Students.AnyAsync(s => s.StudentId != studentId && s.SchoolStudentId == studentRequest.SchoolStudentId))
            {
                return -1; // conflict: school student id already taken
            }

            if (studentRequest.YearLevelId is not null && studentRequest.YearLevelId != student.YearLevelId)
                await AcademicReferenceUtility.EnsureYearLevelsAvailableAsync(_dbContext, new[] { studentRequest.YearLevelId.Value });
            if (studentRequest.ProgramId is not null && studentRequest.ProgramId != student.ProgramId)
                await AcademicReferenceUtility.EnsureProgramAvailableAsync(_dbContext, studentRequest.ProgramId.Value);

            if (studentRequest.FirstName is not null) student.FirstName = studentRequest.FirstName;
            if (studentRequest.MiddleName is not null) student.MiddleName = studentRequest.MiddleName;
            if (studentRequest.LastName is not null) student.LastName = studentRequest.LastName;
            if (studentRequest.Suffix is not null) student.Suffix = studentRequest.Suffix;
            if (studentRequest.YearLevelId is not null) student.YearLevelId = studentRequest.YearLevelId;
            if (studentRequest.ProgramId is not null) student.ProgramId = studentRequest.ProgramId;
            if (studentRequest.PhotoUrl is not null) student.PhotoUrl = studentRequest.PhotoUrl;
            if (studentRequest.SchoolStudentId is not null) student.SchoolStudentId = studentRequest.SchoolStudentId;
            if (studentRequest.Status.HasValue) student.Status = studentRequest.Status.Value;

            student.UpdatedAt = DateTime.UtcNow;
            _dbContext.Students.Update(student);
            return await _dbContext.SaveChangesAsync() > 0 ? studentId : 0;
        }
    }
}

