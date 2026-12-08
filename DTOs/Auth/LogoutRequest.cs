using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.Auth;

/// <summary>The request body for the logout endpoint.</summary>
public sealed record LogoutRequest
{
    /// <summary>The refresh token of the session being ended on this device.</summary>
    [Required(ErrorMessage = "Refresh token is required.")]
    [RegularExpression(@"[\s\S]*\S[\s\S]*", ErrorMessage = "Refresh token is required.")]
    public string RefreshToken { get; set; } = string.Empty;
}
