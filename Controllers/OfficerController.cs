using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.Event;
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

        [HttpPost]
        [Authorize(Roles = Roles.DepartmentAdmin)]
        [ProducesResponseType(typeof(int), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<int>> CreateOfficer([FromBody] OfficerRequest request)
        {
            var newOfficer = await _officerService.CreateOfficerAsync(request.UserId);
            if (newOfficer == 0)
            {
                return NotFound();
            }

            return Ok(newOfficer);
        }

        /// <summary>Registers a brand-new officer account (temporary password emailed).</summary>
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

        [HttpPatch("{userId:int}")]
        [Authorize(Roles = Roles.DepartmentAdmin)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<int>> RemoveOfficer(int userId)
        { 
            var officer = await _officerService.RemoveOfficerAsync(userId);
            return Ok(officer);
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


