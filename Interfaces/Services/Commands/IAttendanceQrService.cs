using SeamsApp.DTOs.AttendanceRecords;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IAttendanceQrService
    {
        Task<AttendanceQrResponse?> GenerateSessionQrAsync(int attendanceId);
        Task<AttendanceRecordResponse> ScanSessionQrAsync(string token, int userId);
    }
}

