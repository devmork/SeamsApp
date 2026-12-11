using SeamsApp.DTOs.AttendanceRecords;

namespace SeamsApp.Interfaces.Services.Commands
{
    public interface IAbsenceReportService
    {
        /// <summary>
        /// Builds the absence report for one Event, or null when the Event
        /// does not exist, is inactive, or belongs to another department
        /// (including a caller with no department on record).
        /// Blank Program/Year Level lists are unrestricted.
        /// </summary>
        Task<AbsenceReportResponse?> GetAbsenceReportAsync(int eventId, int[]? programIds, int[]? yearLevelIds);
    }
}
