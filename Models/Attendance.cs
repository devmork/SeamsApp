using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SeamsApp.Models.Base
{
    public class Attendance
    {
        [Key]
        public int AttendanceId { get; set; }
        public int EventId { get; set; }
        public string? Title { get; set; }
        /// <summary>Calendar date of the session in Philippine Time.</summary>
        public DateOnly Date { get; set; }
        public string? Session { get; set; }
        public string? LogType { get; set; }
        /// <summary>Start time-of-day in Philippine Time on <see cref="Date"/>.</summary>
        [Required]
        public TimeOnly StartTime { get; set; }
        /// <summary>End time-of-day in Philippine Time on <see cref="Date"/>; must be after <see cref="StartTime"/>.</summary>
        [Required]
        public TimeOnly EndTime { get; set; }
        public int Status { get; set; }
        public int CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        public DateTime DeletedAt { get; set; } = DateTime.UtcNow;

        public virtual Event Event { get; set; } = null!;
        public virtual ICollection<AttendanceRecord> AttendanceRecords { get; set; } = new List<AttendanceRecord>();
    }
}

