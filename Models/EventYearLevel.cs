namespace SeamsApp.Models
{
    /// <summary>
    /// A year level an event is scoped to. An event with no targets is open to every year level.
    /// </summary>
    public class EventYearLevel
    {
        public int EventId { get; set; }
        public virtual Event Event { get; set; } = null!;

        public int YearLevelId { get; set; }
        public virtual YearLevel YearLevel { get; set; } = null!;
    }
}
