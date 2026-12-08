namespace SeamsApp.DTOs.Auth;

/// <summary>The request body for the refresh endpoint.</summary>
public sealed record RefreshRequest
{
    /// <summary>The refresh token issued by sign-in or by the previous refresh.</summary>
    public string RefreshToken { get; set; } = string.Empty;
}
