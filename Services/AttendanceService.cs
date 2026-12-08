using AutoMapper;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.Attendance;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models.Base;
using SeamsApp.Utilities;

namespace SeamsApp.Services
{
    public class AttendanceService : IAttendanceService
    {
        private readonly SeamsDbContext _dbContext;
        private readonly IMapper _mapper;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly TimeProvider _timeProvider;

        public AttendanceService(
                            SeamsDbContext dbContext,
                            IMapper mapper,
                            IHttpContextAccessor httpContextAccessor,
                            TimeProvider timeProvider)
        {
            _dbContext = dbContext;
            _mapper = mapper;
            _httpContextAccessor = httpContextAccessor;
            _timeProvider = timeProvider;

        }
        public async Task<AttendanceRequest> CreateAttendanceAsync(int eventId, AttendanceRequest attendanceRequest)
        {
            if (!await CanReachEventAsync(eventId))
                throw new InvalidOperationException("This event does not belong to your department.");

            var eventEndDate = await _dbContext.Events
                .Where(e => e.EventId == eventId)
                .Select(e => (DateTime?)e.EndDate)
                .FirstOrDefaultAsync();
            if (eventEndDate == null || eventEndDate.Value.Date < _timeProvider.GetLocalNow().Date)
                return null!;

            var userId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);

            var newAttendance = _mapper.Map<Attendance>(attendanceRequest);

            newAttendance.EventId = eventId;
            newAttendance.Status = 1;
            newAttendance.CreatedBy = userId;

            await _dbContext.Attendances.AddAsync(newAttendance);
            await _dbContext.SaveChangesAsync();
            return _mapper.Map<AttendanceRequest>(newAttendance);
        }
        public async Task<AttendanceResponse> DeleteAttendanceAsync(int attendanceId)
        {
            var userId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);

            var attendance = await _dbContext.Attendances.FindAsync(attendanceId);

            if (attendance == null)
            {
                return null!;
            }

            if (!await CanReachEventAsync(attendance.EventId))
                return null!;

            attendance.Status = 0;
            _dbContext.Attendances.Update(attendance);
            await _dbContext.SaveChangesAsync();
            return _mapper.Map<AttendanceResponse>(attendance);
        }

        public async Task<IEnumerable<AttendanceResponse>> GetAllAttendanceAsync()
        {
            var (_, departmentId) = await CallerUtility.GetCallerAsync(_dbContext, _httpContextAccessor);

            var query = _dbContext.Attendances.Where(a => a.Status == 1);
            if (departmentId != null)
            {
                query = query.Where(a => _dbContext.Events.Any(e =>
                    e.EventId == a.EventId && e.DepartmentId == departmentId));
            }

            var attendances = await query.ToListAsync();

            var response = _mapper.Map<IEnumerable<AttendanceResponse>>(attendances);
            return response;
        }

        public async Task<IEnumerable<AttendanceResponse>> GetAttendanceByEventId(int eventId)
        {
            if (eventId <= 0)
            {
                return Enumerable.Empty<AttendanceResponse>();
            }

            if (!await CanReachEventAsync(eventId))
                return Enumerable.Empty<AttendanceResponse>();

            var attendances = await _dbContext.Attendances
                .Where(a => a.EventId == eventId && a.Status == 1)
                .OrderByDescending(a => a.CreatedAt)
                .ToListAsync();

            return _mapper.Map<IEnumerable<AttendanceResponse>>(attendances);
        }

        public async Task<AttendanceResponse> GetAttendanceByIdAsync(int attendanceId)
        {
            var attendance = await _dbContext.Attendances
                                        .FirstOrDefaultAsync(a => a.AttendanceId == attendanceId
                                            && a.Status == 1);

            if (attendance == null)
            {
                return null!;
            }

            var response = _mapper.Map<AttendanceResponse>(attendance);
            return response;
        }

        public async Task<AttendanceResponse> UpdateAttendanceAsync(int attendanceId, AttendanceRequest attendanceRequest)
        {
            var attendance = await _dbContext.Attendances.FindAsync(attendanceId);

            if (attendance == null || !await CanReachEventAsync(attendance.EventId))
            {
                return null!;
            }

            if (attendance.Status == 0)
            {
                Console.WriteLine("Attendance is deleted and cannot be updated.");
            }

            attendance.Title = attendanceRequest.Title;
            attendance.Date = attendanceRequest.Date;
            attendance.Session = attendanceRequest.Session;
            attendance.LogType = attendanceRequest.LogType;
            attendance.StartTime = attendanceRequest.StartTime;
            attendance.EndTime = attendanceRequest.EndTime;

            _dbContext.Attendances.Update(attendance);
            await _dbContext.SaveChangesAsync();

            return _mapper.Map<AttendanceResponse>(attendance);
        }

        /// <summary>Department staff reach only their department's events; everyone else is unscoped.</summary>
        private async Task<bool> CanReachEventAsync(int eventId)
        {
            var (_, departmentId) = await CallerUtility.GetCallerAsync(_dbContext, _httpContextAccessor);
            var departmentOfEvent = await _dbContext.Events
                .Where(e => e.EventId == eventId)
                .Select(e => e.DepartmentId)
                .FirstOrDefaultAsync();

            if (departmentOfEvent == null)
                return departmentId == null;
            if (departmentId != null)
                return departmentOfEvent == departmentId;
            return true;
        }
    }
}

