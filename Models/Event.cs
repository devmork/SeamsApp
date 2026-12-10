using SeamsApp.Models.Base;
using System.ComponentModel.DataAnnotations;

namespace SeamsApp.Models
{
    public class Event
    {
        [Key]
        public int EventId { get; set; }
        public string? Title { get; set; }
        public int Status { get; set; }
        public int CreatedBy { get; set; }

        /// <summary>The department that owns (and stages) this event.</summary>
        public int? DepartmentId { get; set; }
        public virtual Department? Department { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        public virtual ICollection<Attendance> Attendances { get; set; } = new List<Attendance>();
        public virtual ICollection<EventYearLevel> YearLevelTargets { get; set; } = new List<EventYearLevel>();
        public virtual ICollection<EventProgramTarget> ProgramTargets { get; set; } = new List<EventProgramTarget>();
    }
}

