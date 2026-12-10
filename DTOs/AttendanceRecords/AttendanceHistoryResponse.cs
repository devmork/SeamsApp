namespace SeamsApp.DTOs.AttendanceRecords
{
    public class AttendanceSessionMarkResponse
    {
        public int RecordId { get; set; }
        public int AttendanceId { get; set; }
        public string? Session { get; set; }
        /// <summary>Calendar date of the session in Philippine Time ("yyyy-MM-dd").</summary>
        public DateOnly Date { get; set; }
        /// <summary>Start time-of-day in Philippine Time ("HH:mm:ss").</summary>
        public TimeOnly StartTime { get; set; }
        /// <summary>End time-of-day in Philippine Time ("HH:mm:ss").</summary>
        public TimeOnly EndTime { get; set; }
        public int Status { get; set; } // 0 = Absent, 1 = Present, 2 = Upcoming, 3 = Ongoing
    }

    public class EventAttendanceGroupResponse
    {
        public int EventId { get; set; }
        public string? EventTitle { get; set; }
        /// <summary>The department that staged the event, for grouping a student's history.</summary>
        public string? DepartmentName { get; set; }
        /// <summary>Earliest session date in the group, Philippine Time ("yyyy-MM-dd"); null when the event has no sessions yet.</summary>
        public DateOnly? Date { get; set; }
        public List<AttendanceSessionMarkResponse> Sessions { get; set; } = new();
    }
}
