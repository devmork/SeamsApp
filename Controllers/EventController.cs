using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.Event;
using SeamsApp.DTOs.Student;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;
using System.Threading.Tasks;

namespace SeamsApp.Controllers
{
    [Route("api/event")]
    [ApiController]
    public class EventController : ControllerBase
    {
        private readonly IEventService _eventService;
        public EventController(IEventService eventService)
        {
            _eventService = eventService;
        }

        [HttpGet]
        [Authorize(Roles = "department_admin,department_officer")]
        [ProducesResponseType(typeof(EventRequest), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]

        public async Task<ActionResult<IEnumerable<EventResponse>>> GetAllEvents()
        {
            var events = await _eventService.GetAllEventAsync();
            if (events == null)
            {
                return NotFound();
            }

            return Ok(events);
        }

        [HttpGet("my-events")]
        [Authorize(Roles = "student")]
        [ProducesResponseType(typeof(IEnumerable<EventResponse>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<EventResponse>>> GetMyEvents()
        {
            var events = await _eventService.GetStudentEventsAsync();
            return Ok(events);
        }

        [HttpGet("{eventId}")]
        [Authorize(Roles = Roles.DepartmentAdmin)]
        [ProducesResponseType(typeof(EventResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<EventResponse>> GetEventById(int eventId)
        {
            var existingEvent = await _eventService.GetEventByIdAsync(eventId);
            if (existingEvent == null)
            {
                return NotFound();
            }

            return Ok(existingEvent);
        }


        [HttpPost]
        [Authorize(Roles = Roles.DepartmentAdmin)]
        [ProducesResponseType(typeof(EventRequest), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<EventRequest>> CreateEvent([FromBody]EventRequest eventRequest)
        {
            try
            {
                var newEvent = await _eventService.CreateEventAsync(eventRequest);
                if (newEvent == null)
                {
                    return BadRequest();
                }
                return Ok(newEvent);
            }
            catch (UnavailableReferenceException ex)
            {
                return BadRequest(new { Error = ex.Message });
            }
        }

        [HttpPut("{eventId:int}")]
        [Authorize(Roles = Roles.DepartmentAdmin)]
        [ProducesResponseType(typeof(EventRequest), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<int>> UpdateEvent(int eventId, [FromBody] EventRequest eventRequest)
        {
            int eventToUpdate;
            try
            {
                eventToUpdate = await _eventService.UpdateEventAsync(eventId, eventRequest);
            }
            catch (UnavailableReferenceException ex)
            {
                return BadRequest(new { Error = ex.Message });
            }
            if (eventId! == 0)
            {
                return NoContent();
            }

            return Ok(eventToUpdate);
        }


        [HttpDelete("{eventId:int}")]
        [Authorize(Roles = Roles.DepartmentAdmin)]
        [ProducesResponseType(typeof(EventResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<int>> DeleteEvent(int eventId)
        {
            var eventToDelete = await _eventService.DeleteEventAsync(eventId);
            if (eventId == 0)
            {
                return NotFound();
            }

            return Ok(eventToDelete);
        }
    }
}


