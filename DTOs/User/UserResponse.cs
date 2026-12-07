namespace SeamsApp.DTOs.User
{
    public class UserResponse
    {
        public int Id { get; set; }
        public string? UserName { get; set; }
        public string? Email { get; set; }
        public int IsActive { get; set; }

        /// <summary>The user's single application role, or null when unassigned.</summary>
        public string? Role { get; set; }

        /// <summary>The school the account belongs to; null only for the seeded super admin.</summary>
        public int? SchoolId { get; set; }

        /// <summary>The department for department admins and department officers; null otherwise.</summary>
        public int? DepartmentId { get; set; }
    }
}

