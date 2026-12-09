using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.Attendance;
using SeamsApp.DTOs.AttendanceRecords;
using SeamsApp.DTOs.Event;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Controllers
{
    [Route("api/attendance")]
    [ApiController]
    [Authorize]
    public class AttendanceController : ControllerBase
    {
        private readonly IAttendanceService _attendanceService;
        private readonly IAttendanceQrService _attendanceQrService;

        public AttendanceController(
            IAttendanceService attendanceService,
            IAttendanceQrService attendanceQrService)
        {
            _attendanceService = attendanceService;
            _attendanceQrService = attendanceQrService;
        }

        [Authorize(Roles = "department_admin,department_officer,student")]
        [HttpGet]
        [ProducesResponseType(typeof(AttendanceResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<AttendanceResponse>>> GetAllAttendance()
        {
            var attendances = await _attendanceService.GetAllAttendanceAsync();
            if (attendances == null)
            {
                return NotFound();
            }
            return Ok(attendances);
        }

        [Authorize(Roles = Roles.DepartmentAdmin)]
        [HttpGet("{attendanceId:int}")]
        [ProducesResponseType(typeof(AttendanceResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceResponse>> GetAttendanceById(int attendanceId)
        {
            var attendance = await _attendanceService.GetAttendanceByIdAsync(attendanceId);
            if (attendance == null)
            {
                return NotFound();
            }
            return Ok(attendance);
        }

        [Authorize(Roles = "department_admin,department_officer")]
        [HttpGet("{attendanceId:int}/qr")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        [ProducesResponseType(typeof(AttendanceQrResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceQrResponse>> GetAttendanceQr(int attendanceId)
        {
            var qr = await _attendanceQrService.GenerateSessionQrAsync(attendanceId);
            if (qr == null)
            {
                return NotFound($"No active attendance session found for ID: {attendanceId}");
            }

            return Ok(qr);
        }


        [HttpGet("event/{eventId}")]
        [Authorize(Roles = "department_admin,department_officer")]
        [ProducesResponseType(typeof(IEnumerable<AttendanceResponse>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<AttendanceResponse>>> GetAttendanceByEventId(int eventId)
        {
            try
            {
                if (eventId <= 0)
                {
                    return BadRequest("Invalid event ID");
                }

                var attendances = await _attendanceService.GetAttendanceByEventId(eventId);

                if (attendances == null || !attendances.Any())
                {
                    return NotFound($"No attendance records found for event ID: {eventId}");
                }

                return Ok(attendances);
            }
            catch (Exception ex)
            {
                // Log the exception here if you have logging setup
                return StatusCode(StatusCodes.Status500InternalServerError,
                    new { Message = "An error occurred while retrieving attendance records.", Error = ex.Message });
            }
        }


        [Authorize(Roles = Roles.DepartmentAdmin)]
        [HttpPost("{eventId:int}")]
        [ProducesResponseType(typeof(int), 201)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceRequest>> CreateAttendance(int eventId, [FromBody] AttendanceRequest attendanceRequest)
        {
            try
            {
                var newAttendance = await _attendanceService.CreateAttendanceAsync(eventId, attendanceRequest);
                if (newAttendance == null)
                {
                    return BadRequest("Cannot add a session because the event does not exist or does not belong to your department.");
                }

                return Ok(newAttendance);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [Authorize(Roles = Roles.DepartmentAdmin)]
        [HttpPut("{attendanceId:int}")]
        [ProducesResponseType(typeof(AttendanceRequest), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceRequest>> UpdateAttendance(int attendanceId, [FromBody] AttendanceRequest attendanceRequest)
        {
            AttendanceResponse attendance;
            try
            {
                attendance = await _attendanceService.UpdateAttendanceAsync(attendanceId, attendanceRequest);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
            if (attendance == null)
            {
                return NotFound();
            }

            return Ok(attendance);
        }

        [Authorize(Roles = Roles.DepartmentAdmin)]
        [HttpDelete("{attendanceId:int}")]
        [ProducesResponseType(typeof(AttendanceResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceResponse>> DeleteAttendance(int attendanceId)
        {
            var attendance = await _attendanceService.DeleteAttendanceAsync(attendanceId);
            if (attendance == null)
            {
                return NotFound();
            }

            return Ok(attendance);
        }
    }
}


