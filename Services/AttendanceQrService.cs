using Microsoft.EntityFrameworkCore;
using SkiaSharp.QrCode.Image;
using SeamsApp.Data;
using SeamsApp.DTOs.AttendanceRecords;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Services
{
    public class AttendanceQrService : IAttendanceQrService
    {
        private const int DefaultRotationSeconds = AttendanceQrTokenUtility.DefaultRotationSeconds;

        private readonly SeamsDbContext _dbContext;
        private readonly IConfiguration _configuration;
        private readonly IAttendanceRecordService _attendanceRecordService;
        private readonly IHttpContextAccessor httpContextAccessor;
        private readonly TimeProvider _timeProvider;

        public AttendanceQrService(
            SeamsDbContext dbContext,
            IConfiguration configuration,
            IAttendanceRecordService attendanceRecordService,
            IHttpContextAccessor httpContextAccessor,
            TimeProvider timeProvider)
        {
            _dbContext = dbContext;
            _configuration = configuration;
            _attendanceRecordService = attendanceRecordService;
            this.httpContextAccessor = httpContextAccessor;
            _timeProvider = timeProvider;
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

            // QR codes are only issued inside the session window — the same
            // window scans enforce — so an officer never displays a code that
            // immediately refuses students as "not open yet" or "already closed".
            var nowUtc = _timeProvider.GetUtcNow();
            if (nowUtc < SessionTimeUtility.GetStartInstantUtc(attendance)
                || nowUtc >= SessionTimeUtility.GetEndInstantUtc(attendance))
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
                Date = attendance.Date,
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
                    .ThenInclude(e => e!.YearLevelTargets)
                .Include(a => a.Event)
                    .ThenInclude(e => e!.ProgramTargets)
                .FirstOrDefaultAsync(a => a.AttendanceId == attendanceId && a.Status == 1);

            if (attendance == null)
                throw new InvalidOperationException("Attendance session is not available.");

            if (attendance.Event == null || attendance.Event.Status != 1)
                throw new InvalidOperationException("The event for this session is not active.");

            // A department-less session is never student-facing: refuse it like
            // an unavailable session rather than recording attendance for it.
            if (attendance.Event.DepartmentId == null)
                throw new InvalidOperationException("Attendance session is not available.");

            // Same attendance window that governs the session: students may only log in
            // between the session's start and end. Session date/times are Philippine
            // Time wall-clock values, so compare UTC instants derived from them —
            // never the server machine's local clock.
            var nowUtc = _timeProvider.GetUtcNow();
            if (nowUtc < SessionTimeUtility.GetStartInstantUtc(attendance))
                throw new InvalidOperationException("Attendance is not open yet.");

            if (nowUtc >= SessionTimeUtility.GetEndInstantUtc(attendance))
                throw new InvalidOperationException("Attendance is already closed.");

            var student = await _dbContext.Students
                .FirstOrDefaultAsync(s => s.UserId == userId && s.Status == 1);

            if (student == null || string.IsNullOrWhiteSpace(student.SchoolStudentId))
                throw new InvalidOperationException("Student profile not found.");

            if (!EventUtility.AppliesToProgram(attendance.Event, student.ProgramId))
                throw new InvalidOperationException("This session is not open to your program.");

            if (!EventUtility.AppliesToYearLevel(attendance.Event, student.YearLevelId))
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

