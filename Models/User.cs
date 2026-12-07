using Microsoft.AspNetCore.Identity;
using SeamsApp.Models.Base;

namespace SeamsApp.Models
{
    public class User : IdentityUser<int>
    {
        public int IsActive { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>The school this account belongs to. Null only for the seeded super admin.</summary>
        public int? SchoolId { get; set; }

        /// <summary>Set for department admins and department officers; null for everyone else.</summary>
        public int? DepartmentId { get; set; }

        public virtual School? School { get; set; }
        public virtual Department? Department { get; set; }
        public virtual Student? Student { get; set; }
    }
}

