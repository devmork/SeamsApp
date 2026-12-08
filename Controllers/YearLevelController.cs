using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.YearLevel;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Controllers
{
    [Route("api/year-level")]
    [ApiController]
    [Authorize(Roles = Roles.SuperAdmin)]
    public class YearLevelController : ControllerBase
    {
        private readonly IYearLevelService _yearLevelService;

        public YearLevelController(IYearLevelService yearLevelService)
        {
            _yearLevelService = yearLevelService;
        }

        [HttpGet]
        [ProducesResponseType(typeof(IEnumerable<YearLevelResponse>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<YearLevelResponse>>> GetAll()
        {
            return Ok(await _yearLevelService.GetAllAsync());
        }

        [HttpGet("active")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(IEnumerable<YearLevelResponse>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<YearLevelResponse>>> GetActive()
        {
            return Ok(await _yearLevelService.GetActiveAsync());
        }

        [HttpPost]
        [ProducesResponseType(typeof(YearLevelResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<YearLevelResponse>> Create([FromBody] YearLevelRequest request)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                return Ok(await _yearLevelService.CreateAsync(request));
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpPut("{yearLevelId:int}")]
        [ProducesResponseType(typeof(YearLevelResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<YearLevelResponse>> Update(
            int yearLevelId, [FromBody] YearLevelRequest request)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                var yearLevel = await _yearLevelService.UpdateAsync(yearLevelId, request);
                return yearLevel == null ? NotFound() : Ok(yearLevel);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { Error = ex.Message });
            }
        }

        [HttpPatch("{yearLevelId:int}/status")]
        [ProducesResponseType(typeof(YearLevelResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<YearLevelResponse>> SetStatus(
            int yearLevelId, [FromBody] YearLevelStatusRequest request)
        {
            var yearLevel = await _yearLevelService.SetActiveAsync(yearLevelId, request.IsActive);
            return yearLevel == null ? NotFound() : Ok(yearLevel);
        }
    }
}
