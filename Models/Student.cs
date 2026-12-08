using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SeamsApp.Models;

namespace SeamsApp.Models.Base
{
    public class Student
    {
        [Key]
        public int StudentId { get; set; }
        public int UserId { get; set; }

        // PERSONAL INFORMATION
        public string? FirstName { get; set; }
        public string? MiddleName { get; set; }
        public string? LastName { get; set; }
        public string? Suffix { get; set; }

        // SCHOOL INFORMATION
        [MaxLength(50)]
        public string SchoolStudentId { get; set; } = string.Empty;
        public int? YearLevelId { get; set; }
        public virtual YearLevel? YearLevel { get; set; }
        public int? ProgramId { get; set; }
        public virtual AcademicProgram? AcademicProgram { get; set; }

        // PHOTO URL
        public string? PhotoUrl { get; set; }
        public int Status { get; set; }
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public virtual User User { get; set; } = null!;
    }
}

