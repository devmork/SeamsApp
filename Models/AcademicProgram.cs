namespace SeamsApp.Models
{
    /// <summary>
    /// A program a student or applicant belongs to, managed by the super admin.
    /// Deactivated programs stay on existing records but are not offered for new ones.
    /// </summary>
    public class AcademicProgram
    {
        public int AcademicProgramId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsDeactivated { get; set; }
    }
}
