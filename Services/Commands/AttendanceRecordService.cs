using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.AttendanceRecords;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
{
    public class AttendanceRecordService : IAttendanceRecordService
    {
        private readonly SeamsDbContext _dbContext;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public AttendanceRecordService(SeamsDbContext dbContext, IHttpContextAccessor httpContextAccessor)
        {
            _dbContext = dbContext;
            _httpContextAccessor = httpContextAccessor;
        }

        public async Task<AttendanceRecordResponse> CreateAttendanceRecordAsync(AttendanceRecordRequest attendanceRecordRequest)
        {
            var attendance = await _dbContext.Attendances.FindAsync(attendanceRecordRequest.AttendanceID);
            if (attendance == null)
            {
                return null!;
            }

            var alreadyLogged = await _dbContext.AttendanceRecords
                .AnyAsync(r => r.AttendanceID == attendanceRecordRequest.AttendanceID
                            && r.SchoolStudentID == attendanceRecordRequest.SchoolStudentID);

            if (alreadyLogged)
            {
                return null!;
            }

            var newRecord = new AttendanceRecord
            {
                AttendanceID = attendanceRecordRequest.AttendanceID,
                SchoolStudentID = attendanceRecordRequest.SchoolStudentID,
                Status = attendanceRecordRequest.Status,
                Timestamp = DateTime.UtcNow
            };

            await _dbContext.AttendanceRecords.AddAsync(newRecord);
            try
            {
                await _dbContext.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // A concurrent request won the race on the unique
                // (AttendanceID, SchoolStudentID) index.
                _dbContext.Entry(newRecord).State = EntityState.Detached;
                return null!;
            }

            return await GetAttendanceRecordByIdAsync(newRecord.RecordID);
        }

        public async Task<AttendanceRecordResponse> DeleteAttendanceRecordAsync(int recordId)
        {
            var record = await _dbContext.AttendanceRecords.FindAsync(recordId);
            if (record == null)
            {
                return null!;
            }

            var response = await GetAttendanceRecordByIdAsync(recordId);

            _dbContext.AttendanceRecords.Remove(record);
            await _dbContext.SaveChangesAsync();

            return response;
        }

        public async Task<IEnumerable<AttendanceRecordResponse>> GetAllAttendanceRecordsAsync()
        {
            var departmentId = await GetCallerDepartmentIdAsync();
            var query = BuildResponseQuery();
            if (departmentId != null)
            {
                query = query.Where(r => _dbContext.Attendances.Any(a =>
                    a.AttendanceId == r.AttendanceID
                    && _dbContext.Events.Any(e => e.EventId == a.EventId && e.DepartmentId == departmentId)));
            }
            return await query.ToListAsync();
        }

        private async Task<int?> GetCallerDepartmentIdAsync()
        {
            var userId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);
            return await _dbContext.Users
                .Where(u => u.Id == userId)
                .Select(u => u.DepartmentId)
                .FirstOrDefaultAsync();
        }

        /// <summary>The session's staging department, or null when the session/event is unknown.</summary>
        private async Task<int?> GetSessionDepartmentIdAsync(int attendanceId)
        {
            return await _dbContext.Attendances
                .Where(a => a.AttendanceId == attendanceId)
                .Join(_dbContext.Events, a => a.EventId, e => e.EventId, (a, e) => e.DepartmentId)
                .FirstOrDefaultAsync();
        }

        public async Task<AttendanceRecordResponse> GetAttendanceRecordByIdAsync(int recordId)
        {
            var departmentId = await GetCallerDepartmentIdAsync();
            if (departmentId != null)
            {
                var attendanceId = await _dbContext.AttendanceRecords
                    .Where(r => r.RecordID == recordId)
                    .Select(r => r.AttendanceID)
                    .FirstOrDefaultAsync();
                if (await GetSessionDepartmentIdAsync(attendanceId) != departmentId)
                    return null!;
            }

            var record = await BuildResponseQuery()
                .FirstOrDefaultAsync(r => r.RecordID == recordId);

            return record!;
        }

        public async Task<IEnumerable<AttendanceRecordResponse>> GetAttendanceRecordsByAttendanceIdAsync(int attendanceId)
        {
            var departmentId = await GetCallerDepartmentIdAsync();
            if (departmentId != null && await GetSessionDepartmentIdAsync(attendanceId) != departmentId)
                return Enumerable.Empty<AttendanceRecordResponse>();

            return await BuildResponseQuery()
                .Where(r => r.AttendanceID == attendanceId)
                .ToListAsync();
        }

        public async Task<IEnumerable<EventAttendanceGroupResponse>> GetStudentAttendanceHistoryAsync(int userId)
        {
            var student = await _dbContext.Students.FirstOrDefaultAsync(s => s.UserId == userId);
            if (student == null || string.IsNullOrEmpty(student.SchoolStudentId))
            {
                return Enumerable.Empty<EventAttendanceGroupResponse>();
            }

            // Session windows are naive local wall-clock times (the SPA sends
            // "date T time" with no offset), so they must be compared with local time.
            var now = DateTime.Now;
            var studentYearLevel = student.YearLevel?.Trim();

            // A student belongs to a school, not a department: they see sessions from
            // every department of their school, grouped by the one that staged each.
            var schoolId = await _dbContext.Users
                .Where(u => u.Id == userId)
                .Select(u => u.SchoolId)
                .FirstOrDefaultAsync();

            // Fetch active sessions + events, then filter scope in memory
            // (string.Split on a column is not reliably translated by EF Core).
            var sessions = await _dbContext.Attendances
                .Include(a => a.Event)
                    .ThenInclude(e => e!.Department)
                .Where(a => a.Event.Status == 1)
                .ToListAsync();

            var visibleSessions = sessions
                .Where(a => EventUtility.AppliesToYearLevel(a.Event, studentYearLevel))
                .Where(a => schoolId == null
                    || (a.Event!.Department != null && a.Event.Department.SchoolId == schoolId))
                .ToList();

            var myRecords = await _dbContext.AttendanceRecords
                .Where(r => r.SchoolStudentID == student.SchoolStudentId)
                .ToListAsync();

            var recordsByAttendanceId = myRecords
                .GroupBy(r => r.AttendanceID)
                .ToDictionary(g => g.Key, g => g.First());

            return visibleSessions
                .GroupBy(a => a.EventId)
                .Select(g => new EventAttendanceGroupResponse
                {
                    EventId = g.Key,
                    EventTitle = g.First().Event?.Title ?? string.Empty,
                    DepartmentName = g.First().Event?.Department?.Name,
                    Date = g.First().Date,
                    Sessions = g
                        .OrderBy(a => a.StartTime)
                        .Select(a =>
                        {
                            recordsByAttendanceId.TryGetValue(a.AttendanceId, out var record);
                            return new AttendanceSessionMarkResponse
                            {
                                RecordId = record?.RecordID ?? -a.AttendanceId,
                                AttendanceId = a.AttendanceId,
                                Session = a.Session,
                                StartTime = a.StartTime,
                                EndTime = a.EndTime,
                                Status = record != null ? 1
                                    : now < a.StartTime ? 2   // upcoming
                                    : now <= a.EndTime ? 3    // ongoing
                                    : 0,                      // ended without a record
                            };
                        })
                        .ToList(),
                })
                .OrderByDescending(g => g.Date)
                .ToList();
        }

        public async Task<AttendanceRecordResponse> UpdateAttendanceRecordAsync(int recordId, AttendanceRecordRequest attendanceRecordRequest)
        {
            var record = await _dbContext.AttendanceRecords.FindAsync(recordId);
            if (record == null)
            {
                return null!;
            }

            record.SchoolStudentID = attendanceRecordRequest.SchoolStudentID;
            record.Status = attendanceRecordRequest.Status;

            _dbContext.AttendanceRecords.Update(record);
            try
            {
                await _dbContext.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                return null!;
            }

            return await GetAttendanceRecordByIdAsync(recordId);
        }

        // Joins on SchoolStudentID since AttendanceRecord has no direct FK to Student
        private IQueryable<AttendanceRecordResponse> BuildResponseQuery()
        {
            return from r in _dbContext.AttendanceRecords
                   join s in _dbContext.Students on r.SchoolStudentID equals s.SchoolStudentId into studentJoin
                   from student in studentJoin.DefaultIfEmpty()
                   orderby r.Timestamp descending
                   select new AttendanceRecordResponse
                   {
                       RecordID = r.RecordID,
                       AttendanceID = r.AttendanceID,
                       SchoolStudentID = r.SchoolStudentID ?? string.Empty,
                       FullName = student != null
                           ? $"{student.FirstName} {student.LastName}".Trim()
                           : string.Empty,
                       YearLevel = student != null ? student.YearLevel : null,
                       Course = student != null ? student.Course : null,
                       Status = r.Status,
                       Timestamp = r.Timestamp
                   };
        }
    }
}
