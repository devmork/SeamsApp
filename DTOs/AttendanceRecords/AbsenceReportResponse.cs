using SeamsApp.DTOs.AcademicProgram;
using SeamsApp.DTOs.Attendance;
using SeamsApp.DTOs.YearLevel;

namespace SeamsApp.DTOs.AttendanceRecords
{
    /// <summary>
    /// Department Admin absence report for one Event: header data, the
    /// ended active Sessions the counts are based on, one row per targeted
    /// Student (after admin Program/Year Level filters), and the distinct
    /// Program/Year Level values of the targeted roster computed before
    /// those filters.
    /// </summary>
    public class AbsenceReportResponse
    {
        public int EventId { get; set; }
        public string? EventTitle { get; set; }
        /// <summary>Name of the department that owns the Event.</summary>
        public string? DepartmentName { get; set; }
        /// <summary>Active Sessions of the Event that have ended at request time, ordered by date then start time.</summary>
        public List<AttendanceResponse> CountedSessions { get; set; } = new();
        public List<AbsenceReportRowResponse> Rows { get; set; } = new();
        /// <summary>Distinct Programs in the targeted roster (before admin filters), deactivated values flagged.</summary>
        public List<AcademicProgramResponse> ProgramFacets { get; set; } = new();
        /// <summary>Distinct Year Levels in the targeted roster (before admin filters), deactivated values flagged.</summary>
        public List<YearLevelResponse> YearLevelFacets { get; set; } = new();
    }

    public class AbsenceReportRowResponse
    {
        /// <summary>The exact Student ID Number (school student id).</summary>
        public string SchoolStudentId { get; set; } = string.Empty;
        /// <summary>First + Middle + Last + Suffix, empty parts skipped.</summary>
        public string FullName { get; set; } = string.Empty;
        public int? ProgramId { get; set; }
        public string? ProgramName { get; set; }
        public int? YearLevelId { get; set; }
        public string? YearLevelName { get; set; }
        public int? YearLevelSortOrder { get; set; }
        /// <summary>Count of counted Sessions with no AttendanceRecord for this student.</summary>
        public int TotalAbsences { get; set; }
    }
}
