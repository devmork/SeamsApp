namespace SeamsApp.DTOs.AttendanceRecords
{
    public class AttendanceQrResponse
    {
        public int AttendanceId { get; set; }
        public string? EventTitle { get; set; }
        public string? Session { get; set; }
        public string Token { get; set; } = null!;
        public byte[] QrCode { get; set; } = Array.Empty<byte>();
        public DateTime ExpiresAt { get; set; }
        public int RefreshInSeconds { get; set; }
        /// <summary>Calendar date of the session in Philippine Time ("yyyy-MM-dd").</summary>
        public DateOnly Date { get; set; }
        /// <summary>Start time-of-day in Philippine Time ("HH:mm:ss").</summary>
        public TimeOnly StartTime { get; set; }
        /// <summary>End time-of-day in Philippine Time ("HH:mm:ss").</summary>
        public TimeOnly EndTime { get; set; }
    }
}

