using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SeamsApp.DTOs.Auth;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Utilities;

namespace SeamsApp.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly IStudentApplicationService _studentApplicationService;

    public AuthController(
        IAuthService authService,
        IStudentApplicationService studentApplicationService)
    {
        _authService = authService;
        _studentApplicationService = studentApplicationService;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest req)
    {
        var response = await _authService.LoginAsync(req.Email, req.Password);
        if (response == null)
        {
            return Unauthorized(new { Error = "Invalid credentials or inactive account." });
        }
        return Ok(response);
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequest req)
    {
        var response = await _authService.RefreshAsync(req.RefreshToken);
        if (response == null)
        {
            return Unauthorized(new { Error = "Invalid or expired refresh token." });
        }
        return Ok(response);
    }

    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout([FromBody] LogoutRequest req)
    {
        var userId = ClaimsUtility.GetUserIdFromClaims(HttpContext);
        await _authService.LogoutAsync(userId, req.RefreshToken);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me()
    {
        var userId = ClaimsUtility.GetUserIdFromClaims(HttpContext);
        var response = await _authService.GetCurrentUserAsync(userId);
        return response == null ? Unauthorized() : Ok(response);
    }

    [HttpPost("verify-email")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest req)
    {
        try
        {
            await _studentApplicationService.VerifyEmailAsync(req.Email, req.Code);
            return Ok();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { Error = ex.Message });
        }
    }

    [HttpPost("resend-verification")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ResendVerification([FromBody] ResendVerificationRequest req)
    {
        try
        {
            await _studentApplicationService.ResendVerificationAsync(req.Email);
            return Ok();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { Error = ex.Message });
        }
    }
}
