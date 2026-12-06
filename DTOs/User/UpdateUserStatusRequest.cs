using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.User
{
    public class UpdateUserStatusRequest
    {
        /// <summary>1 active, 0 deactivated.</summary>
        [Range(0, 1)]
        public int Active { get; set; }
    }
}
