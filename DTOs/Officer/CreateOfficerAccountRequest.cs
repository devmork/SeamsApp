using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.Officer
{
    /// <summary>Registers a brand-new department officer account in the acting department admin's department.</summary>
    public class CreateOfficerAccountRequest
    {
        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Invalid email address.")]
        public string Email { get; set; } = string.Empty;
    }
}
