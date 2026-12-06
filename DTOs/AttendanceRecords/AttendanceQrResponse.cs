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
        public DateTime StartTime { get; set; }
        public DateTime EndTime { get; set; }
    }
}

