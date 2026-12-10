using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.AttendanceRecords;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Models.Base;
using SeamsApp.Utilities;

namespace SeamsApp.Services
{
    public class AttendanceRecordService : IAttendanceRecordService
    {
        private readonly SeamsDbContext _dbContext;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly TimeProvider _timeProvider;

        public AttendanceRecordService(
            SeamsDbContext dbContext,
            IHttpContextAccessor httpContextAccessor,
            TimeProvider timeProvider)
        {
            _dbContext = dbContext;
            _httpContextAccessor = httpContextAccessor;
            _timeProvider = timeProvider;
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
            var records = await query.ToListAsync();
            records.ForEach(RestoreUtcTimestamp);
            return records;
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

            if (record != null)
                RestoreUtcTimestamp(record);

            return record!;
        }

        public async Task<IEnumerable<AttendanceRecordResponse>> GetAttendanceRecordsByAttendanceIdAsync(int attendanceId)
        {
            var departmentId = await GetCallerDepartmentIdAsync();
            if (departmentId != null && await GetSessionDepartmentIdAsync(attendanceId) != departmentId)
                return Enumerable.Empty<AttendanceRecordResponse>();

            var records = await BuildResponseQuery()
                .Where(r => r.AttendanceID == attendanceId)
                .ToListAsync();
            records.ForEach(RestoreUtcTimestamp);
            return records;
        }

        /// <summary>
        /// Stored scan timestamps are UTC wall clocks (<see cref="DateTime.UtcNow"/>
        /// at creation), but the datetime2 roundtrip strips
        /// <see cref="DateTimeKind.Utc"/>, so JSON would emit a naive string that
        /// browsers parse as local time (8 hours early in Manila). Restore the
        /// kind at the DTO boundary so the payload carries its UTC designator.
        /// </summary>
        private static void RestoreUtcTimestamp(AttendanceRecordResponse response) =>
            response.Timestamp = DateTime.SpecifyKind(response.Timestamp, DateTimeKind.Utc);

        public async Task<IEnumerable<EventAttendanceGroupResponse>> GetStudentAttendanceHistoryAsync(int userId)
        {
            var student = await _dbContext.Students.FirstOrDefaultAsync(s => s.UserId == userId);
            if (student == null || string.IsNullOrEmpty(student.SchoolStudentId))
            {
                return Enumerable.Empty<EventAttendanceGroupResponse>();
            }

            // Session date/times are Philippine Time wall-clock values; compare
            // against UTC instants derived from them, never the server's local clock.
            var nowUtc = _timeProvider.GetUtcNow();

            // A student belongs to no department: they see sessions from every
            // department, grouped by the one that staged each.

            // Fetch active sessions + events, then filter program/year-level targeting in memory.
            // Every temporal state stays visible: upcoming, ongoing, and ended
            // sessions (ended without a record reads as Absent below).
            var sessions = await _dbContext.Attendances
                .Include(a => a.Event)
                    .ThenInclude(e => e!.Department)
                .Include(a => a.Event)
                    .ThenInclude(e => e!.YearLevelTargets)
                .Include(a => a.Event)
                    .ThenInclude(e => e!.ProgramTargets)
                .Where(a => a.Event.Status == 1 && a.Status == 1)
                .ToListAsync();

            var visibleSessions = sessions
                .Where(a => EventUtility.AppliesToStudent(a.Event, student.ProgramId, student.YearLevelId))
                .ToList();

            var myRecords = await _dbContext.AttendanceRecords
                .Where(r => r.SchoolStudentID == student.SchoolStudentId)
                .ToListAsync();

            var recordsByAttendanceId = myRecords
                .GroupBy(r => r.AttendanceID)
                .ToDictionary(g => g.Key, g => g.First());

            // Events are student-facing even before any session exists: a
            // sessionless event still gets a group (empty Sessions, null Date)
            // instead of vanishing from the student's portal.
            var events = await _dbContext.Events
                .Include(e => e.Department)
                .Include(e => e.YearLevelTargets)
                .Include(e => e.ProgramTargets)
                .Where(e => e.Status == 1 && e.DepartmentId != null)
                .ToListAsync();

            var visibleEvents = events
                .Where(e => EventUtility.AppliesToStudent(e, student.ProgramId, student.YearLevelId))
                .ToList();

            var sessionsByEventId = visibleSessions
                .GroupBy(a => a.EventId)
                .ToDictionary(g => g.Key, g => g.ToList());

            return visibleEvents
                .Select(e =>
                {
                    sessionsByEventId.TryGetValue(e.EventId, out var eventSessions);
                    eventSessions ??= new List<Attendance>();

                    return new EventAttendanceGroupResponse
                    {
                        EventId = e.EventId,
                        EventTitle = e.Title ?? string.Empty,
                        DepartmentName = e.Department?.Name,
                        Date = eventSessions.Count > 0 ? eventSessions.Min(a => a.Date) : null,
                        Sessions = eventSessions
                            .OrderBy(a => a.Date)
                            .ThenBy(a => a.StartTime)
                            .Select(a =>
                            {
                                recordsByAttendanceId.TryGetValue(a.AttendanceId, out var record);
                                return new AttendanceSessionMarkResponse
                                {
                                    RecordId = record?.RecordID ?? -a.AttendanceId,
                                    AttendanceId = a.AttendanceId,
                                    Session = a.Session,
                                    Date = a.Date,
                                    StartTime = a.StartTime,
                                    EndTime = a.EndTime,
                                    Status = record != null ? 1
                                        : nowUtc < SessionTimeUtility.GetStartInstantUtc(a) ? 2   // upcoming
                                        : nowUtc < SessionTimeUtility.GetEndInstantUtc(a) ? 3     // ongoing
                                        : 0,                      // ended without a record
                                };
                            })
                            .ToList(),
                    };
                })
                // Dated groups newest-first; sessionless groups (null Date) last.
                .OrderBy(g => g.Date == null)
                .ThenByDescending(g => g.Date)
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
                       YearLevel = student != null && student.YearLevel != null ? student.YearLevel.Name : null,
                       Course = student != null && student.AcademicProgram != null ? student.AcademicProgram.Name : null,
                       Status = r.Status,
                       Timestamp = r.Timestamp
                   };
        }
    }
}
