using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.Attendance
{
    public class AttendanceResponse
    {
        public int AttendanceId { get; set; }
        public int EventId { get; set; }
        public string? Title { get; set; }
        /// <summary>Calendar date of the session in Philippine Time ("yyyy-MM-dd").</summary>
        public DateOnly Date { get; set; }
        public string? Session { get; set; }
        public string? LogType { get; set; }
        /// <summary>Start time-of-day in Philippine Time ("HH:mm:ss").</summary>
        public TimeOnly StartTime { get; set; }
        /// <summary>End time-of-day in Philippine Time ("HH:mm:ss").</summary>
        public TimeOnly EndTime { get; set; }
    }
}
