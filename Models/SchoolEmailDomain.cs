namespace SeamsApp.Models
{
    /// <summary>
    /// An email domain allowed to apply to one school (e.g. "dmc.edu.ph"). A domain
    /// belongs to at most one school, which is how a signup is matched to its school.
    /// </summary>
    public class SchoolEmailDomain
    {
        public int SchoolEmailDomainId { get; set; }
        public int SchoolId { get; set; }
        public string Domain { get; set; } = string.Empty;

        public virtual School? School { get; set; }
    }
}
