namespace SeamsApp.DTOs.Auth;

/// <summary>The response returned by the auth login endpoint.</summary>
public sealed record LoginResponse
{
    /// <summary>The user's unique identifier.</summary>
    public int UserId { get; set; }

    /// <summary>The user's email address.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>The single role the account holds (super_admin, department_admin,
    /// department_officer, or student).</summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>
    /// Short-lived bearer access token (15 minutes by default) for the signed-in
    /// account. Populated by sign-in and refresh only; current-user lookup leaves it null.
    /// </summary>
    public string? AccessToken { get; set; }

    /// <summary>UTC instant at which <see cref="AccessToken"/> expires.</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>
    /// Opaque refresh token. Each refresh rotates it, so the value returned by the
    /// latest sign-in or refresh is the only one that stays valid.
    /// </summary>
    public string? RefreshToken { get; set; }

    /// <summary>UTC instant after which <see cref="RefreshToken"/> can no longer be used (30 days from sign-in by default).</summary>
    public DateTime? RefreshTokenExpiresAt { get; set; }
}
