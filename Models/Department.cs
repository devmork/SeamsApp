namespace SeamsApp.Models
{
    /// <summary>
    /// An event-owning unit inside one school, run by exactly one department admin
    /// and staffed by officers. Students never belong to departments.
    /// </summary>
    public class Department
    {
        public int DepartmentId { get; set; }
        public int SchoolId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }

        /// <summary>1 active, 0 inactive (soft state; departments are not hard-deleted while in use).</summary>
        public int Status { get; set; } = 1;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public virtual School? School { get; set; }
    }
}
