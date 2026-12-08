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
    /// account. Populated by sign-in only; current-user lookup leaves it null.
    /// There is no refresh token: when this expires the client must sign in again.
    /// </summary>
    public string? AccessToken { get; set; }

    /// <summary>UTC instant at which <see cref="AccessToken"/> expires.</summary>
    public DateTime? ExpiresAt { get; set; }
}
