using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.User
{
    public class AssignRoleRequest
    {
        [Required(ErrorMessage = "Role is required.")]
        public string Role { get; set; } = string.Empty;
    }
}

