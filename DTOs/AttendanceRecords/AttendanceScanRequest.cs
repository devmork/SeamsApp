using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.AttendanceRecords
{
    public class AttendanceScanRequest
    {
        [Required(ErrorMessage = "QR token is required.")]
        public string Token { get; set; } = string.Empty;
    }
}

