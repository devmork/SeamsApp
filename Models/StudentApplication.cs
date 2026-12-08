using System.ComponentModel.DataAnnotations;

namespace SeamsApp.Models
{
    public class StudentApplication
    {
        [Key]
        public int ApplicationId { get; set; }
        public string FirstName { get; set; } = string.Empty;
        public string? MiddleName { get; set; }
        public string LastName { get; set; } = string.Empty;
        public string? Suffix { get; set; }
        public string Email { get; set; } = string.Empty;
        [MaxLength(50)]
        public string SchoolStudentId { get; set; } = string.Empty;
        public int YearLevelId { get; set; }
        public virtual YearLevel YearLevel { get; set; } = null!;
        public int ProgramId { get; set; }
        public virtual AcademicProgram AcademicProgram { get; set; } = null!;
        public string? PhotoUrl { get; set; }

        [Range(0, 3)]
        public int Status { get; set; }


        // --- Email OTP verification ---
        public bool EmailVerified { get; set; } = false;
        public string? OtpCodeHash { get; set; }
        public DateTime? OtpExpiresAt { get; set; }
        public DateTime? OtpLastSentAt { get; set; }
        public int OtpFailedAttempts { get; set; } = 0;

        public int ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public DateTime SubmittedAt { get; set; }

    }
}

