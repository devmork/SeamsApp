namespace SeamsApp.DTOs.Auth;

/// <summary>The response returned by <see cref="AuthController.Login"/>.</summary>
public sealed record LoginResponse
{
    /// <summary>The user's unique identifier.</summary>
    public int UserId { get; set; }

    /// <summary>The user's email address.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>The single role the account holds (super_admin, department_admin,
    /// department_officer, or student).</summary>
    public string Role { get; set; } = string.Empty;
}