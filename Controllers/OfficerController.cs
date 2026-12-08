using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.Officer;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Controllers
{
    [Route("api/officer")]
    [ApiController]
    [Authorize]
    public class OfficerController : ControllerBase
    {
        private readonly IOfficerService _officerService;
        public OfficerController(IOfficerService officerService)
        {
            _officerService = officerService;
        }

        /// <summary>Invites a brand-new department officer account into the caller's department (temporary password emailed).</summary>
        [HttpPost("accounts")]
        [Authorize(Roles = Roles.DepartmentAdmin)]
        [ProducesResponseType(typeof(int), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<int>> CreateOfficerAccount([FromBody] CreateOfficerAccountRequest request)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                return Ok(await _officerService.CreateOfficerAccountAsync(request.Email));
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        /// <summary>
        /// Hard-deletes a department officer account. Available to the officer's own
        /// department admin and to the super admin; irreversible, and the email becomes
        /// reusable for a fresh invite.
        /// </summary>
        [HttpDelete("{userId:int}")]
        [Authorize(Roles = Roles.SuperAdmin + "," + Roles.DepartmentAdmin)]
        [ProducesResponseType(typeof(int), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<int>> RemoveOfficer(int userId)
        {
            try
            {
                var removedId = await _officerService.RemoveOfficerAsync(userId);
                return removedId == null ? NotFound() : Ok(removedId.Value);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpGet]
        [Authorize(Roles = Roles.DepartmentAdmin)]
        [ProducesResponseType(typeof(IEnumerable<OfficerResponse>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<OfficerResponse>>> GetAllOfficers()
        {
            try
            {
                var officers = await _officerService.GetAllOfficers();
                return Ok(officers);
            }
            catch (Exception ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError,
                    new { Message = "An error occurred while retrieving officers.", Error = ex.Message });
            }
        }
    }
}
