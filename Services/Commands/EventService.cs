using AutoMapper;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.Event;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Services.Commands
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
            var (userId, departmentId) = await GetCallerAsync();

            var newEvent = _mapper.Map<Event>(request);
            newEvent.Status = 1;
            newEvent.CreatedBy = userId;
            newEvent.DepartmentId = departmentId
                ?? throw new InvalidOperationException("You are not assigned to a department.");

            await _dbContext.AddAsync(newEvent);
            await _dbContext.SaveChangesAsync();
            return _mapper.Map<EventRequest>(newEvent);
        }

        /// <summary>The acting account's user id and department.</summary>
        private async Task<(int UserId, int? DepartmentId)> GetCallerAsync()
        {
            var userId = ClaimsUtility.GetUserIdFromClaims(_httpContextAccessor.HttpContext!);
            var user = await _dbContext.Users
                .Where(u => u.Id == userId)
                .Select(u => new { u.DepartmentId })
                .FirstOrDefaultAsync();
            return (userId, user?.DepartmentId);
        }

        /// <summary>
        /// Department staff only ever see their own department's events; everyone
        /// else is unscoped.
        /// </summary>
        private async Task<bool> CanReachEventAsync(Event e)
        {
            var (_, departmentId) = await GetCallerAsync();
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
            var (_, departmentId) = await GetCallerAsync();

            var query = _dbContext.Events.Where(e => e.Status == 1);
            if (departmentId != null)
            {
                query = query.Where(e => e.DepartmentId == departmentId);
            }

            var events = await query.ToListAsync();
            return _mapper.Map<IEnumerable<EventResponse>>(events);
        }

        public async Task<IEnumerable<EventResponse>> GetEventsForUserAsync(int userId)
        {
            // A student sees every event, whichever department staged it.
            var events = await _dbContext.Events
                .Where(e => e.Status == 1)
                .ToListAsync();
            return _mapper.Map<IEnumerable<EventResponse>>(events);
        }

        public async Task<EventResponse> GetEventByIdAsync(int eventId)
        {
            var existingEvent = await _dbContext.Events
                                        .FirstOrDefaultAsync(e => e.EventId == eventId && e.Status == 1);

            if (existingEvent == null || !await CanReachEventAsync(existingEvent))
                return null!;

            var response = _mapper.Map<EventResponse>(existingEvent);
            return response;
        }

        public async Task<int> UpdateEventAsync(int eventId, EventRequest request)
        {
            var existingEvent = await _dbContext.Events.FindAsync(eventId);
            if (existingEvent == null)
            {
                return 0;
            }

            if (!await CanReachEventAsync(existingEvent))
                return 0;

            existingEvent.Title = request.Title;
            existingEvent.StartDate = request.StartDate;
            existingEvent.EndDate = request.EndDate;

            _dbContext.Events.Update(existingEvent);
            return await _dbContext.SaveChangesAsync();
        }
    }
}

