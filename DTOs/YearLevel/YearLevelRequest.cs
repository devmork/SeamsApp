using System.ComponentModel.DataAnnotations;

namespace SeamsApp.DTOs.YearLevel
{
    public class YearLevelRequest
    {
        [Required(ErrorMessage = "Year level name is required.")]
        [RegularExpression(@".*\S.*", ErrorMessage = "Year level name is required.")]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        public int SortOrder { get; set; }
    }

    public class YearLevelStatusRequest
    {
        public bool IsActive { get; set; }
    }

    public class YearLevelResponse
    {
        public int YearLevelId { get; set; }
        public string Name { get; set; } = string.Empty;
        public int SortOrder { get; set; }
        public bool IsDeactivated { get; set; }
    }
}
