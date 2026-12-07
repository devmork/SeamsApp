namespace SeamsApp.Models
{
    /// <summary>
    /// One school on the platform, registered by the super admin. Holds one subscription
    /// and contains departments. Every non-super-admin account belongs to exactly one school.
    /// </summary>
    public class School
    {
        public int SchoolId { get; set; }
        public string Name { get; set; } = string.Empty;

        /// <summary>Structural switch: 1 operating, 0 closed. Separate from the billing status.</summary>
        public int Active { get; set; } = 1;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public virtual Subscription? Subscription { get; set; }
        public virtual ICollection<SchoolEmailDomain> EmailDomains { get; set; } = new List<SchoolEmailDomain>();
    }
}
