using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.School
{
    public class RegisterSchoolRequest
    {
        [Required(ErrorMessage = "School name is required.")]
        [MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        /// <summary>Email domains allowed to apply to this school. Each must be unique across schools.</summary>
        [Required(ErrorMessage = "At least one email domain is required.")]
        [MinLength(1, ErrorMessage = "At least one email domain is required.")]
        public List<string> EmailDomains { get; set; } = new();

        /// <summary>The invited school admin. The account is created when they accept.</summary>
        [Required(ErrorMessage = "Admin email is required.")]
        [EmailAddress(ErrorMessage = "Invalid admin email address.")]
        public string AdminEmail { get; set; } = string.Empty;
    }

    public class SchoolResponse
    {
        public int SchoolId { get; set; }
        public string Name { get; set; } = string.Empty;
        public List<string> EmailDomains { get; set; } = new();
        public int Active { get; set; }
        /// <summary>The school admin's email: the accepted admin account, else the pending invitation.</summary>
        public string? AdminEmail { get; set; }
        public string SubscriptionStatus { get; set; } = string.Empty;
        public DateTime? StatusChangedAt { get; set; }
    }

    public class UpdateSubscriptionRequest
    {
        [Required(ErrorMessage = "Status is required.")]
        public string Status { get; set; } = string.Empty;
    }

    public class UpdateSchoolRequest
    {
        /// <summary>1 operating, 0 closed.</summary>
        [Range(0, 1)]
        public int Active { get; set; }
    }
}
