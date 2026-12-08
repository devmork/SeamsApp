namespace SeamsApp.Models
{
    /// <summary>
    /// A year level a student or applicant belongs to, managed by the super admin.
    /// Sort order decides how year levels are listed in pickers.
    /// </summary>
    public class YearLevel
    {
        public int YearLevelId { get; set; }
        public string Name { get; set; } = string.Empty;
        public int SortOrder { get; set; }
        public bool IsDeactivated { get; set; }
    }
}
