using Microsoft.AspNetCore.Identity;
using SeamsApp.Models.Base;

namespace SeamsApp.Models
{
    public class User : IdentityUser<int>
    {
        public int IsActive { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public virtual Student? Student { get; set; }
    }
}

