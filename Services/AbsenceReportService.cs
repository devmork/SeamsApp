using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.AcademicProgram;
using SeamsApp.DTOs.Attendance;
using SeamsApp.DTOs.AttendanceRecords;
using SeamsApp.DTOs.YearLevel;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models.Base;
using SeamsApp.Utilities;

namespace SeamsApp.Services
{
    public class AbsenceReportService : IAbsenceReportService
    {
        private readonly SeamsDbContext _dbContext;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly TimeProvider _timeProvider;

        public AbsenceReportService(
            SeamsDbContext dbContext,
            IHttpContextAccessor httpContextAccessor,
            TimeProvider timeProvider)
        {
            _dbContext = dbContext;
            _httpContextAccessor = httpContextAccessor;
            _timeProvider = timeProvider;
        }

        public async Task<AbsenceReportResponse?> GetAbsenceReportAsync(
            int eventId, int[]? programIds, int[]? yearLevelIds)
        {
            // Department scope: a caller with no department on record is
            // never unscoped for this report (unlike the lenient helpers
            // elsewhere) -- only the owning department may report.
            var (_, callerDepartmentId) = await CallerUtility.GetCallerAsync(_dbContext, _httpContextAccessor);
            if (callerDepartmentId == null)
                return null;

            // An inactive Event is not reportable, matching the Event reads
            // and student history. Targeting collections must be loaded or
            // EventUtility would read them as unrestricted.
            var ev = await _dbContext.Events
                .Include(e => e.Department)
                .Include(e => e.YearLevelTargets)
                .Include(e => e.ProgramTargets)
                .FirstOrDefaultAsync(e => e.EventId == eventId && e.Status == 1);
            if (ev == null || ev.DepartmentId == null || ev.DepartmentId != callerDepartmentId)
                return null;

            // Eligible Sessions: active Sessions of the Event that have
            // ended at request time (ended boundary is inclusive, matching
            // student-history Absent marks). Ordered by date then start
            // time, like student history.
            var nowUtc = _timeProvider.GetUtcNow();
            var countedSessions = (await _dbContext.Attendances
                    .Where(a => a.EventId == eventId && a.Status == 1)
                    .ToListAsync())
                .Where(a => nowUtc >= SessionTimeUtility.GetEndInstantUtc(a))
                .OrderBy(a => a.Date)
                .ThenBy(a => a.StartTime)
                .ToList();

            // Roster: students matching the Event's targeting. Like student
            // history, Student status does not filter the roster.
            var targetedStudents = (await _dbContext.Students
                    .Include(s => s.AcademicProgram)
                    .Include(s => s.YearLevel)
                    .ToListAsync())
                .Where(s => EventUtility.AppliesToStudent(ev, s.ProgramId, s.YearLevelId))
                .ToList();

            // Facets: distinct values of the targeted roster, computed
            // before the admin Program/Year Level filters apply.
            var programFacets = targetedStudents
                .Where(s => s.ProgramId != null && s.AcademicProgram != null)
                .GroupBy(s => s.ProgramId!.Value)
                .Select(g => new AcademicProgramResponse
                {
                    ProgramId = g.Key,
                    Name = g.First().AcademicProgram!.Name,
                    IsDeactivated = g.First().AcademicProgram!.IsDeactivated
                })
                .OrderBy(p => p.Name)
                .ToList();

            var yearLevelFacets = targetedStudents
                .Where(s => s.YearLevelId != null && s.YearLevel != null)
                .GroupBy(s => s.YearLevelId!.Value)
                .Select(g => new YearLevelResponse
                {
                    YearLevelId = g.Key,
                    Name = g.First().YearLevel!.Name,
                    SortOrder = g.First().YearLevel!.SortOrder,
                    IsDeactivated = g.First().YearLevel!.IsDeactivated
                })
                .OrderBy(y => y.SortOrder)
                .ThenBy(y => y.Name)
                .ToList();

            // Admin filters: blank is unrestricted; OR within each list,
            // AND across lists. A student with no value in a filtered
            // dimension never matches.
            var programFilter = programIds is { Length: > 0 } ? new HashSet<int>(programIds) : null;
            var yearLevelFilter = yearLevelIds is { Length: > 0 } ? new HashSet<int>(yearLevelIds) : null;
            var roster = targetedStudents
                .Where(s => programFilter == null
                    || (s.ProgramId != null && programFilter.Contains(s.ProgramId.Value)))
                .Where(s => yearLevelFilter == null
                    || (s.YearLevelId != null && yearLevelFilter.Contains(s.YearLevelId.Value)))
                .ToList();

            // Presence is AttendanceRecord existence for an eligible
            // Session, regardless of Log Type, timestamp or stored status.
            // Absence is derived at read time; nothing is stored.
            var countedIds = countedSessions.Select(a => a.AttendanceId).ToHashSet();
            var present = countedIds.Count == 0
                ? new HashSet<(int, string)>()
                : (await _dbContext.AttendanceRecords
                        .Where(r => countedIds.Contains(r.AttendanceID))
                        .ToListAsync())
                    .Select(r => (r.AttendanceID, r.SchoolStudentID))
                    .ToHashSet();

            return new AbsenceReportResponse
            {
                EventId = ev.EventId,
                EventTitle = ev.Title,
                DepartmentName = ev.Department?.Name,
                CountedSessions = countedSessions.Select(a => new AttendanceResponse
                {
                    AttendanceId = a.AttendanceId,
                    EventId = a.EventId,
                    Title = a.Title,
                    Date = a.Date,
                    LogType = a.LogType,
                    StartTime = a.StartTime,
                    EndTime = a.EndTime
                }).ToList(),
                Rows = roster
                    .OrderBy(s => s.SchoolStudentId, StringComparer.Ordinal)
                    .Select(s => new AbsenceReportRowResponse
                    {
                        SchoolStudentId = s.SchoolStudentId,
                        FullName = BuildFullName(s),
                        ProgramId = s.ProgramId,
                        ProgramName = s.AcademicProgram?.Name,
                        YearLevelId = s.YearLevelId,
                        YearLevelName = s.YearLevel?.Name,
                        YearLevelSortOrder = s.YearLevel?.SortOrder,
                        TotalAbsences = countedSessions.Count(a => !present.Contains((a.AttendanceId, s.SchoolStudentId)))
                    })
                    .ToList(),
                ProgramFacets = programFacets,
                YearLevelFacets = yearLevelFacets
            };
        }

        /// <summary>First + Middle + Last + Suffix, empty/whitespace parts skipped.</summary>
        private static string BuildFullName(Student student) =>
            string.Join(" ", new[] { student.FirstName, student.MiddleName, student.LastName, student.Suffix }
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .Select(part => part!.Trim()));
    }
}
