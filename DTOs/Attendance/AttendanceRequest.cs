namespace SeamsApp.DTOs.Attendance
{
    public class AttendanceRequest
    {
        public string? Title { get; set; }
        /// <summary>Calendar date of the session in Philippine Time ("yyyy-MM-dd").</summary>
        public DateOnly Date { get; set; }
        public string? Session { get; set; }
        public string? LogType { get; set; }
        /// <summary>Start time-of-day in Philippine Time ("HH:mm").</summary>
        public TimeOnly StartTime { get; set; }
        /// <summary>End time-of-day in Philippine Time ("HH:mm"); must be after <see cref="StartTime"/>.</summary>
        public TimeOnly EndTime { get; set; }
    }
}
