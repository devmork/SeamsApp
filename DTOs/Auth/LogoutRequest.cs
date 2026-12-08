namespace SeamsApp.DTOs.Auth;

/// <summary>The request body for the logout endpoint.</summary>
public sealed record LogoutRequest
{
    /// <summary>The refresh token of the session being ended on this device.</summary>
    public string RefreshToken { get; set; } = string.Empty;
}
