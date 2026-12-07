using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.Department
{
    public class CreateDepartmentRequest
    {
        [Required(ErrorMessage = "Department name is required.")]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(200)]
        public string? Description { get; set; }

        /// <summary>The department admin. The account is created with a temporary password.</summary>
        [Required(ErrorMessage = "Admin email is required.")]
        [EmailAddress(ErrorMessage = "Invalid admin email address.")]
        public string AdminEmail { get; set; } = string.Empty;

        /// <summary>
        /// The school the department belongs to. Required only when the acting super
        /// admin is bound to no school (the seeded seat, interim until the School tier
        /// is deleted in #46); a school-bound super admin's school is used instead.
        /// </summary>
        public int? SchoolId { get; set; }
    }

    public class UpdateDepartmentRequest
    {
        [MaxLength(100)]
        public string? Name { get; set; }

        [MaxLength(200)]
        public string? Description { get; set; }

        /// <summary>1 active, 0 inactive.</summary>
        [Range(0, 1)]
        public int? Status { get; set; }
    }

    public class DepartmentResponse
    {
        public int DepartmentId { get; set; }
        public int SchoolId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public int Status { get; set; }
        public string? AdminEmail { get; set; }
        public int OfficerCount { get; set; }
        public int EventCount { get; set; }
    }
}
