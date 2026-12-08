using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.AcademicProgram;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Controllers
{
    [Route("api/program")]
    [ApiController]
    [Authorize(Roles = Roles.SuperAdmin)]
    public class ProgramController : ControllerBase
    {
        private readonly IAcademicProgramService _programService;

        public ProgramController(IAcademicProgramService programService)
        {
            _programService = programService;
        }

        [HttpGet]
        [ProducesResponseType(typeof(IEnumerable<AcademicProgramResponse>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<AcademicProgramResponse>>> GetAll()
        {
            return Ok(await _programService.GetAllAsync());
        }

        [HttpGet("active")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(IEnumerable<AcademicProgramResponse>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<AcademicProgramResponse>>> GetActive()
        {
            return Ok(await _programService.GetActiveAsync());
        }

        [HttpPost]
        [ProducesResponseType(typeof(AcademicProgramResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<AcademicProgramResponse>> Create([FromBody] AcademicProgramRequest request)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                return Ok(await _programService.CreateAsync(request));
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpPut("{programId:int}")]
        [ProducesResponseType(typeof(AcademicProgramResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<AcademicProgramResponse>> Update(
            int programId, [FromBody] AcademicProgramRequest request)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                var program = await _programService.UpdateAsync(programId, request);
                return program == null ? NotFound() : Ok(program);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpPatch("{programId:int}/status")]
        [ProducesResponseType(typeof(AcademicProgramResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<AcademicProgramResponse>> SetStatus(
            int programId, [FromBody] AcademicProgramStatusRequest request)
        {
            var program = await _programService.SetActiveAsync(programId, request.IsActive);
            return program == null ? NotFound() : Ok(program);
        }
    }
}
