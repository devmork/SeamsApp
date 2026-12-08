namespace SeamsApp.DTOs.StudentApplication
{
    public class StudentApplicationResponse
    {
        public int ApplicationId { get; set; }
        public string? FirstName { get; set; }
        public string? MiddleName { get; set; }
        public string? LastName { get; set; }
        public string? Suffix { get; set; }
        public string? Email { get; set; }
        public string? SchoolStudentId { get; set; }
        public int YearLevelId { get; set; }
        public string? YearLevel { get; set; }
        public int ProgramId { get; set; }
        public string? Course { get; set; }
        public string? PhotoUrl { get; set; }
        public int Status { get; set; }
    }
}

