using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.Student;
using SeamsApp.DTOs.StudentApplication;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;
using SeamsApp.Utilities;

namespace SeamsApp.Controllers
{
    [Route("api/student-application")]
    [ApiController]
    public class StudentApplicationController : ControllerBase
    {
        private readonly IStudentApplicationService _studentApplicationService;

        public StudentApplicationController(IStudentApplicationService studentApplicationService)
        {
            _studentApplicationService = studentApplicationService;
        }

        [HttpPost("signup")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(StudentApplicationResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<StudentApplicationResponse>> CreateStudentApplication([FromBody] StudentApplicationRequest rqs)
        {
            if (!ModelState.IsValid)
            {
                return ValidationProblem(ModelState);
            }

            try
            {
                var application = await _studentApplicationService
                    .CreateStudentApplication(rqs);

                return CreatedAtAction(
                    nameof(GetAllPendingStudentApplications),
                    new { id = application.ApplicationId },
                    application);
            }
            catch (UnavailableReferenceException ex)
            {
                return BadRequest(new { Error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpPatch("approve-application/{studentApplicationId:int}")]
        [Authorize(Roles = Roles.SuperAdmin)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<int>> ApproveStudentApplication(int studentApplicationId)
        {
            try
            {
                var result = await _studentApplicationService.ApproveStudentApplication(studentApplicationId);
                if (result == 0)
                    return NotFound();
                return Ok(result);
            }
            catch (UnavailableReferenceException ex)
            {
                return BadRequest(new { Error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpPatch("reject-application/{studentApplicationId:int}")]
        [Authorize(Roles = Roles.SuperAdmin)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<int>> RejectStudentApplication(int studentApplicationId)
        {
            try
            {
                var result = await _studentApplicationService.RejectStudentApplication(studentApplicationId);
                if (result == 0)
                    return NotFound();
                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpGet("all-applications")]
        [Authorize(Roles = Roles.SuperAdmin)]
        [ProducesResponseType(typeof(StudentApplicationResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<StudentApplicationResponse>>> GetAllStudentApplications()
        {
            var allApplications = await _studentApplicationService.GetAllStudentApplicationsAsync();
            if (allApplications == null)
            {
                return NotFound();
            }
            return Ok(allApplications);
        }



        [HttpGet("approved-applications")]
        [Authorize(Roles = Roles.SuperAdmin)]
        [ProducesResponseType(typeof(StudentApplicationResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<StudentApplicationResponse>>> GetAllApprovedStudentApplications()
        {
            var approvedApplications = await _studentApplicationService.GetAllApprovedStudentApplicationsAsync();
            if (approvedApplications == null)
            {
                return NotFound();
            }
            return Ok(approvedApplications);
        }


        [HttpGet("rejected-applications")]
        [Authorize(Roles = Roles.SuperAdmin)]
        [ProducesResponseType(typeof(StudentApplicationResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<StudentApplicationResponse>>> GetAllRejectedStudentApplications()
        {
            var rejectedApplications = await _studentApplicationService.GetAllRejectedStudentApplicationsAsync();
            if (rejectedApplications == null)
            {
                return NotFound();
            }

            return Ok(rejectedApplications);
        }

        [HttpGet("pending-applications")]
        [Authorize(Roles = Roles.SuperAdmin)]
        [ProducesResponseType(typeof(StudentApplicationResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<StudentApplicationResponse>>> GetAllPendingStudentApplications()
        {
            var pendingApplications = await _studentApplicationService.GetAllPendingStudentApplicationsAsync();
            if (pendingApplications == null)
            {
                return NotFound();
            }

            return Ok(pendingApplications);
        }

        [HttpGet("check-availability")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(CheckApplicationAvailabilityResponse), StatusCodes.Status200OK)]
        public async Task<ActionResult<CheckApplicationAvailabilityResponse>> CheckAvailability([FromQuery] string email,[FromQuery] string schoolStudentId)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(schoolStudentId))
            {
                return BadRequest(new { Error = "Email and school student ID are required." });
            }

            var result = await _studentApplicationService.CheckApplicationAvailabilityAsync(email, schoolStudentId);
            return Ok(result);
        }
    }
}

