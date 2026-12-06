using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.Student
{
    public class StudentRequest
    {
        [MaxLength(100)]
        public string? FirstName { get; set; }

        [MaxLength(50)]
        public string? MiddleName { get; set; }

        [MaxLength(100)]
        public string? LastName { get; set; }

        [MaxLength(20)]
        public string? Suffix { get; set; }

        [MaxLength(50)]
        public string? SchoolStudentId { get; set; }

        [MaxLength(50)]
        public string? YearLevel { get; set; }

        [MaxLength(100)]
        public string? Course { get; set; }

        [MaxLength(500)]
        public string? PhotoUrl { get; set; }

        [Range(0, 1)]
        public int? Status { get; set; }
    }
}

