using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.AttendanceRecords;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Controllers
{
    [Route("api/attendance-record")]
    [ApiController]
    [Authorize]
    public class AttendanceRecordController : ControllerBase
    {
        private readonly IAttendanceRecordService _attendanceRecordService;
        private readonly IAttendanceQrService _attendanceQrService;
        private readonly IAbsenceReportService _absenceReportService;

        public AttendanceRecordController(
            IAttendanceRecordService attendanceRecordService,
            IAttendanceQrService attendanceQrService,
            IAbsenceReportService absenceReportService)
        {
            _attendanceRecordService = attendanceRecordService;
            _attendanceQrService = attendanceQrService;
            _absenceReportService = absenceReportService;
        }

        [Authorize(Roles = "department_admin,department_officer")]
        [HttpGet]
        [ProducesResponseType(typeof(IEnumerable<AttendanceRecordResponse>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<AttendanceRecordResponse>>> GetAllAttendanceRecords()
        {
            var records = await _attendanceRecordService.GetAllAttendanceRecordsAsync();
            return Ok(records);
        }

        [Authorize(Roles = "department_admin,department_officer,student")]
        [HttpGet("{recordId:int}")]
        [ProducesResponseType(typeof(AttendanceRecordResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceRecordResponse>> GetAttendanceRecordById(int recordId)
        {
            var record = await _attendanceRecordService.GetAttendanceRecordByIdAsync(recordId);
            if (record == null)
            {
                return NotFound();
            }
            return Ok(record);
        }

        [Authorize(Roles = "department_admin,department_officer")]
        [HttpGet("attendance/{attendanceId:int}")]
        [ProducesResponseType(typeof(IEnumerable<AttendanceRecordResponse>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<AttendanceRecordResponse>>> GetAttendanceRecordsByAttendanceId(int attendanceId)
        {
            // An empty feed is a normal state (nobody has scanned yet), not a
            // missing resource: the officer monitor polls this endpoint, so
            // 404 here would spam the console every poll until the first scan.
            var records = await _attendanceRecordService.GetAttendanceRecordsByAttendanceIdAsync(attendanceId);
            return Ok(records);
        }

        [Authorize(Roles = Roles.DepartmentAdmin)]
        [HttpPost]
        [ProducesResponseType(typeof(AttendanceRecordResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceRecordResponse>> CreateAttendanceRecord([FromBody] AttendanceRecordRequest attendanceRecordRequest)
        {
            var newRecord = await _attendanceRecordService.CreateAttendanceRecordAsync(attendanceRecordRequest);
            if (newRecord == null)
            {
                return BadRequest("Unable to create attendance record. The attendance session may not exist, or this student was already logged.");
            }
            return Ok(newRecord);
        }

        [Authorize(Roles = Roles.DepartmentAdmin)]
        [HttpPut("{recordId:int}")]
        [ProducesResponseType(typeof(AttendanceRecordResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceRecordResponse>> UpdateAttendanceRecord(int recordId, [FromBody] AttendanceRecordRequest attendanceRecordRequest)
        {
            var record = await _attendanceRecordService.UpdateAttendanceRecordAsync(recordId, attendanceRecordRequest);
            if (record == null)
            {
                return NotFound();
            }
            return Ok(record);
        }

        [Authorize(Roles = Roles.DepartmentAdmin)]
        [HttpDelete("{recordId:int}")]
        [ProducesResponseType(typeof(AttendanceRecordResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceRecordResponse>> DeleteAttendanceRecord(int recordId)
        {
            var record = await _attendanceRecordService.DeleteAttendanceRecordAsync(recordId);
            if (record == null)
            {
                return NotFound();
            }
            return Ok(record);
        }

        [Authorize(Roles = Roles.Student)]
        [HttpPost("scan")]
        [ProducesResponseType(typeof(AttendanceRecordResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AttendanceRecordResponse>> ScanAttendanceQr([FromBody] AttendanceScanRequest request)
        {
            if (!ModelState.IsValid)
            {
                return ValidationProblem(ModelState);
            }

            var userId = ClaimsUtility.GetUserIdFromClaims(HttpContext);

            try
            {
                var record = await _attendanceQrService.ScanSessionQrAsync(request.Token, userId);
                return Ok(record);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [Authorize(Roles = Roles.Student)]
        [HttpGet("me")]
        [ProducesResponseType(typeof(IEnumerable<EventAttendanceGroupResponse>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<EventAttendanceGroupResponse>>> GetMyAttendanceHistory()
        {
            var userId = ClaimsUtility.GetUserIdFromClaims(HttpContext);
            var history = await _attendanceRecordService.GetStudentAttendanceHistoryAsync(userId);
            return Ok(history);
        }

        /// <summary>
        /// Department Admin absence report for one Event: one row per
        /// targeted student with Total Absences, the counted (ended, active)
        /// Sessions, and Program/Year Level facets from the targeted roster.
        /// Repeated query keys bind the optional filter lists, e.g.
        /// ?eventId=1&amp;programIds=2&amp;programIds=3&amp;yearLevelIds=4.
        /// Blank filter lists are unrestricted.
        /// </summary>
        [Authorize(Roles = Roles.DepartmentAdmin)]
        [HttpGet("absence-report")]
        [ProducesResponseType(typeof(AbsenceReportResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<AbsenceReportResponse>> GetAbsenceReport(
            [FromQuery] int? eventId,
            [FromQuery] int[]? programIds,
            [FromQuery] int[]? yearLevelIds)
        {
            // A missing Event identifier is a malformed request (400); an
            // unknown, inactive or other-department Event is not found (404)
            // from the service below.
            if (eventId == null)
            {
                return BadRequest("Event parameter is required.");
            }

            var report = await _absenceReportService.GetAbsenceReportAsync(eventId.Value, programIds, yearLevelIds);
            if (report == null)
            {
                return NotFound();
            }
            return Ok(report);
        }
    }
}

