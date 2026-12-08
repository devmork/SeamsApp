using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.AcademicProgram
{
    public class AcademicProgramRequest
    {
        [Required(ErrorMessage = "Program name is required.")]
        [RegularExpression(@".*\S.*", ErrorMessage = "Program name is required.")]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;
    }

    public class AcademicProgramStatusRequest
    {
        public bool IsActive { get; set; }
    }

    public class AcademicProgramResponse
    {
        public int ProgramId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsDeactivated { get; set; }
    }
}
