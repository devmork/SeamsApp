using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.User
{
    public class CreateUserRequest
    {
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Invalid email address.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Password is required.")]
        [MinLength(8, ErrorMessage = "Password must be at least 8 characters.")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Role is required.")]
        [MaxLength(50)]
        public string Role { get; set; } = string.Empty;

        /// <summary>The school to bind the account to. Required for every role except ceo.</summary>
        public int? SchoolId { get; set; }

        /// <summary>Required when the role is department_admin; must belong to the same school.</summary>
        public int? DepartmentId { get; set; }
    }
}

