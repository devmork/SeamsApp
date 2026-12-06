namespace SeamsApp.DTOs.Auth
{
    public class LoginResponse
    {
        public int UserId { get; set; }
        public string Email { get; set; } = string.Empty;

        /// <summary>The user's single application role, or empty when unassigned.</summary>
        public string Role { get; set; } = string.Empty;
    }
}

