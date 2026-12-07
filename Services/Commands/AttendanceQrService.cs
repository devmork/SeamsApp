using Microsoft.EntityFrameworkCore;
using SkiaSharp.QrCode.Image;
using SeamsApp.Data;
using SeamsApp.DTOs.AttendanceRecords;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class AttendanceQrService : IAttendanceQrService
    {
        private const int DefaultRotationSeconds = AttendanceQrTokenUtility.DefaultRotationSeconds;

        private readonly SeamsDbContext _dbContext;
        private readonly IConfiguration _configuration;
        private readonly IAttendanceRecordService _attendanceRecordService;
        private readonly IHttpContextAccessor httpContextAccessor;

        public AttendanceQrService(
            SeamsDbContext dbContext,
            IConfiguration configuration,
            IAttendanceRecordService attendanceRecordService,
            IHttpContextAccessor httpContextAccessor)
        {
            _dbContext = dbContext;
            _configuration = configuration;
            _attendanceRecordService = attendanceRecordService;
            this.httpContextAccessor = httpContextAccessor;
        }

        public async Task<AttendanceQrResponse?> GenerateSessionQrAsync(int attendanceId)
        {
            var attendance = await _dbContext.Attendances
                .Include(a => a.Event)
                .FirstOrDefaultAsync(a => a.AttendanceId == attendanceId && a.Status == 1);

            if (attendance == null || attendance.Event == null || attendance.Event.Status != 1)
                return null;

            // Department staff can only display their own department's sessions.
            var callerId = ClaimsUtility.GetUserIdFromClaims(httpContextAccessor.HttpContext!);
            var caller = await _dbContext.Users
                .Where(u => u.Id == callerId)
                .Select(u => new { u.DepartmentId })
                .FirstOrDefaultAsync();
            if (caller?.DepartmentId != null && attendance.Event.DepartmentId != caller.DepartmentId)
                return null;

            var secret = GetSigningKey();
            var rotationSeconds = GetRotationSeconds();
            var token = AttendanceQrTokenUtility.CreateToken(attendance.AttendanceId, secret, rotationSeconds);

            return new AttendanceQrResponse
            {
                AttendanceId = attendance.AttendanceId,
                EventTitle = attendance.Event.Title,
                Session = attendance.Session,
                Token = token,
                QrCode = QRCodeImageBuilder.GetPngBytes(token),
                ExpiresAt = AttendanceQrTokenUtility.GetExpiryUtc(rotationSeconds),
                RefreshInSeconds = rotationSeconds,
                StartTime = attendance.StartTime,
                EndTime = attendance.EndTime
            };
        }

        public async Task<AttendanceRecordResponse> ScanSessionQrAsync(string token, int userId)
        {
            var secret = GetSigningKey();
            var rotationSeconds = GetRotationSeconds();

            if (!AttendanceQrTokenUtility.TryValidateToken(token, secret, rotationSeconds, out var attendanceId))
            {
                throw new InvalidOperationException(
                    "Invalid or expired QR code. Please scan the current code.");
            }

            var attendance = await _dbContext.Attendances
                .Include(a => a.Event)
                .FirstOrDefaultAsync(a => a.AttendanceId == attendanceId && a.Status == 1);

            if (attendance == null)
                throw new InvalidOperationException("Attendance session is not available.");

            if (attendance.Event == null || attendance.Event.Status != 1)
                throw new InvalidOperationException("The event for this session is not active.");

            // Same attendance window that governs the session: students may only log in
            // between the session's StartTime and EndTime. Session times are naive local
            // wall-clock values (the SPA sends no offset), so compare against local time.
            var now = DateTime.Now;
            if (now < attendance.StartTime)
                throw new InvalidOperationException("Attendance is not open yet.");

            if (now > attendance.EndTime)
                throw new InvalidOperationException("Attendance is already closed.");

            var student = await _dbContext.Students
                .FirstOrDefaultAsync(s => s.UserId == userId && s.Status == 1);

            if (student == null || string.IsNullOrWhiteSpace(student.SchoolStudentId))
                throw new InvalidOperationException("Student profile not found.");

            // A student scans only sessions staged by departments of their own school.
            var studentSchoolId = await _dbContext.Users
                .Where(u => u.Id == userId)
                .Select(u => u.SchoolId)
                .FirstOrDefaultAsync();
            var sessionSchoolId = attendance.Event.DepartmentId == null
                ? null
                : await _dbContext.Departments
                    .Where(d => d.DepartmentId == attendance.Event.DepartmentId)
                    .Select(d => (int?)d.SchoolId)
                    .FirstOrDefaultAsync();

            // A school-bound student may only scan sessions staged by their own school;
            // a session with no staging department is refused rather than left open.
            if (studentSchoolId != null && sessionSchoolId != studentSchoolId)
                throw new InvalidOperationException("This session belongs to another school.");

            if (!EventUtility.AppliesToYearLevel(attendance.Event, student.YearLevel?.Trim()))
                throw new InvalidOperationException("This session is not open to your year level.");

            var record = await _attendanceRecordService.CreateAttendanceRecordAsync(new AttendanceRecordRequest
            {
                AttendanceID = attendanceId,
                SchoolStudentID = student.SchoolStudentId,
                Status = 1
            });

            if (record == null)
                throw new InvalidOperationException("Attendance already recorded for this session.");

            return record;
        }

        private string GetSigningKey()
        {
            var key = _configuration["AttendanceQr:SigningKey"];
            if (string.IsNullOrWhiteSpace(key))
                key = _configuration["Jwt:Key"];

            if (string.IsNullOrWhiteSpace(key))
            {
                throw new InvalidOperationException(
                    "No signing key configured for attendance QR codes. Set AttendanceQr:SigningKey or Jwt:Key.");
            }

            return key;
        }

        private int GetRotationSeconds()
        {
            return int.TryParse(_configuration["AttendanceQr:RotationSeconds"], out var seconds) && seconds > 0
                ? seconds
                : DefaultRotationSeconds;
        }
    }
}

