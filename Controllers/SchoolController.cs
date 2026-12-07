using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.School;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Controllers
{
    [Route("api/school")]
    [ApiController]
    [Authorize(Roles = Roles.SuperAdmin)]
    public class SchoolController : ControllerBase
    {
        private readonly ISchoolService _schoolService;
        private readonly IInvitationService _invitationService;

        public SchoolController(ISchoolService schoolService, IInvitationService invitationService)
        {
            _schoolService = schoolService;
            _invitationService = invitationService;
        }

        [HttpGet]
        [ProducesResponseType(typeof(IEnumerable<SchoolResponse>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<SchoolResponse>>> GetAll()
        {
            return Ok(await _schoolService.GetAllAsync());
        }

        [HttpPost]
        [ProducesResponseType(typeof(SchoolResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<SchoolResponse>> Register([FromBody] RegisterSchoolRequest request)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                return Ok(await _schoolService.RegisterAsync(request));
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpPatch("{schoolId:int}/subscription")]
        [ProducesResponseType(typeof(SchoolResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<SchoolResponse>> UpdateSubscription(
            int schoolId, [FromBody] UpdateSubscriptionRequest request)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                var school = await _schoolService.UpdateSubscriptionAsync(schoolId, request.Status);
                return school == null ? NotFound() : Ok(school);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpPatch("{schoolId:int}")]
        [ProducesResponseType(typeof(SchoolResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<SchoolResponse>> SetActive(
            int schoolId, [FromBody] UpdateSchoolRequest request)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            var school = await _schoolService.SetActiveAsync(schoolId, request.Active);
            return school == null ? NotFound() : Ok(school);
        }

        /// <summary>Re-invite a school admin: replaces the outstanding invitation and emails a new link.</summary>
        [HttpPost("{schoolId:int}/invitation")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> ReissueInvitation(
            int schoolId, [FromBody] ReissueInvitationRequest request)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                await _invitationService.ReissueAsync(schoolId, request.Email);
                return NoContent();
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }
    }
}
