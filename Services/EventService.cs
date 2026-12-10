using AutoMapper;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.Event;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services
{
    public class EventService : IEventService
    {
        private readonly SeamsDbContext _dbContext;
        private readonly IMapper _mapper;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public EventService(SeamsDbContext dbContext,
                            IMapper mapper,
                            IHttpContextAccessor httpContextAccessor)
        {
            _dbContext = dbContext;
            _mapper = mapper;
            _httpContextAccessor = httpContextAccessor;
        }
        public async Task<EventRequest> CreateEventAsync(EventRequest request)
        {
            var (userId, departmentId) = await CallerUtility.GetCallerAsync(_dbContext, _httpContextAccessor);

            var newEvent = _mapper.Map<Event>(request);
            newEvent.Status = 1;
            newEvent.CreatedBy = userId;
            newEvent.DepartmentId = departmentId
                ?? throw new InvalidOperationException("You are not assigned to a department.");

            var yearLevelIds = request.TargetYearLevels.Distinct().ToList();
            await AcademicReferenceUtility.EnsureYearLevelsAvailableAsync(_dbContext, yearLevelIds);
            newEvent.YearLevelTargets = yearLevelIds
                .Select(id => new EventYearLevel { YearLevelId = id })
                .ToList();

            var programIds = request.TargetPrograms.Distinct().ToList();
            await AcademicReferenceUtility.EnsureProgramsAvailableAsync(_dbContext, programIds);
            newEvent.ProgramTargets = programIds
                .Select(id => new EventProgramTarget { ProgramId = id })
                .ToList();

            await _dbContext.AddAsync(newEvent);
            await _dbContext.SaveChangesAsync();
            return _mapper.Map<EventRequest>(newEvent);
        }

        /// <summary>
        /// Department staff only ever see their own department's events; everyone
        /// else is unscoped.
        /// </summary>
        private async Task<bool> CanReachEventAsync(Event e)
        {
            var (_, departmentId) = await CallerUtility.GetCallerAsync(_dbContext, _httpContextAccessor);
            if (departmentId != null)
                return e.DepartmentId == departmentId;
            return true;
        }

        public async Task<int> DeleteEventAsync(int eventId)
        {
            var existingEvent = await _dbContext.Events.FindAsync(eventId);
            if (existingEvent == null)
            {
                return 0;
            }

            if (!await CanReachEventAsync(existingEvent))
                return 0;

            existingEvent.Status = 0;
            existingEvent.UpdatedAt = DateTime.UtcNow;

            var relatedAttendances = await _dbContext.Attendances
                .Where(a => a.EventId == eventId && a.Status == 1)
                .ToListAsync();

            foreach (var attendance in relatedAttendances)
            {
                attendance.Status = 0;
                attendance.UpdatedAt = DateTime.UtcNow;
            }

            await _dbContext.SaveChangesAsync();
            return eventId;
        }

        public async Task<IEnumerable<EventResponse>> GetAllEventAsync()
        {
            var (_, departmentId) = await CallerUtility.GetCallerAsync(_dbContext, _httpContextAccessor);

            var query = WithTargets(_dbContext.Events).Where(e => e.Status == 1);
            if (departmentId != null)
            {
                query = query.Where(e => e.DepartmentId == departmentId);
            }

            var events = await query.ToListAsync();
            var responses = _mapper.Map<List<EventResponse>>(events);
            await ApplySessionCountsAsync(responses);
            return responses;
        }

        public async Task<IEnumerable<EventResponse>> GetStudentEventsAsync()
        {
            // Students are department-less but may attend any department's
            // events; department-less events are never student-facing. Events
            // are further filtered by program/year-level targeting: an empty
            // target list is unrestricted in that dimension, and a student
            // with no value in a restricted dimension never matches.
            var userId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);
            var student = await _dbContext.Students.FirstOrDefaultAsync(s => s.UserId == userId);

            var events = await WithTargets(_dbContext.Events)
                .Where(e => e.Status == 1 && e.DepartmentId != null)
                .ToListAsync();
            var visibleEvents = events
                .Where(e => EventUtility.AppliesToStudent(e, student?.ProgramId, student?.YearLevelId))
                .ToList();
            var responses = _mapper.Map<List<EventResponse>>(visibleEvents);
            await ApplySessionCountsAsync(responses);
            return responses;
        }

        public async Task<EventResponse> GetEventByIdAsync(int eventId)
        {
            var existingEvent = await WithTargets(_dbContext.Events)
                                        .FirstOrDefaultAsync(e => e.EventId == eventId && e.Status == 1);

            if (existingEvent == null || !await CanReachEventAsync(existingEvent))
                return null!;

            var response = _mapper.Map<EventResponse>(existingEvent);
            await ApplySessionCountsAsync(new List<EventResponse> { response });
            return response;
        }

        public async Task<int> UpdateEventAsync(int eventId, EventRequest request)
        {
            var existingEvent = await WithTargets(_dbContext.Events)
                .FirstOrDefaultAsync(e => e.EventId == eventId);
            if (existingEvent == null)
            {
                return 0;
            }

            if (!await CanReachEventAsync(existingEvent))
                return 0;

            var requestedIds = request.TargetYearLevels.Distinct().ToList();
            var currentIds = existingEvent.YearLevelTargets.Select(t => t.YearLevelId).ToList();
            var addedIds = requestedIds.Except(currentIds).ToList();
            await AcademicReferenceUtility.EnsureYearLevelsAvailableAsync(_dbContext, addedIds);

            _dbContext.EventYearLevels.RemoveRange(
                existingEvent.YearLevelTargets.Where(t => !requestedIds.Contains(t.YearLevelId)).ToList());
            _dbContext.EventYearLevels.AddRange(addedIds
                .Select(id => new EventYearLevel { EventId = eventId, YearLevelId = id }));

            var requestedProgramIds = request.TargetPrograms.Distinct().ToList();
            var currentProgramIds = existingEvent.ProgramTargets.Select(t => t.ProgramId).ToList();
            var addedProgramIds = requestedProgramIds.Except(currentProgramIds).ToList();
            await AcademicReferenceUtility.EnsureProgramsAvailableAsync(_dbContext, addedProgramIds);

            _dbContext.EventProgramTargets.RemoveRange(
                existingEvent.ProgramTargets.Where(t => !requestedProgramIds.Contains(t.ProgramId)).ToList());
            _dbContext.EventProgramTargets.AddRange(addedProgramIds
                .Select(id => new EventProgramTarget { EventId = eventId, ProgramId = id }));

            existingEvent.Title = request.Title;

            _dbContext.Events.Update(existingEvent);
            return await _dbContext.SaveChangesAsync();
        }

        private async Task ApplySessionCountsAsync(List<EventResponse> responses)
        {
            if (responses.Count == 0)
                return;

            var eventIds = responses.Select(r => r.EventId).ToList();
            var counts = await _dbContext.Attendances
                .Where(a => a.Status == 1 && eventIds.Contains(a.EventId))
                .GroupBy(a => a.EventId)
                .Select(g => new { EventId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.EventId, x => x.Count);

            foreach (var response in responses)
                response.SessionCount = counts.GetValueOrDefault(response.EventId);
        }

        private static IQueryable<Event> WithTargets(IQueryable<Event> events)
        {
            return events
                .Include(e => e.YearLevelTargets)
                    .ThenInclude(t => t.YearLevel)
                .Include(e => e.ProgramTargets);
        }
    }
}

