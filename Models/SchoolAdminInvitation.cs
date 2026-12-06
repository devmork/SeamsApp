namespace SeamsApp.Models
{
    /// <summary>
    /// A single-use, expiring invitation for one school admin. The raw token goes out by
    /// email; only its hash is stored. Accepting it creates the account, bound to the school.
    /// </summary>
    public class SchoolAdminInvitation
    {
        public int InvitationId { get; set; }
        public int SchoolId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string TokenHash { get; set; } = string.Empty;
        public DateTime ExpiresAt { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? AcceptedAt { get; set; }

        public virtual School? School { get; set; }
    }
}
