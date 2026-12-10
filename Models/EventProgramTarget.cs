namespace SeamsApp.Models
{
    /// <summary>
    /// A program an event is scoped to. An event with no program targets is open to every program.
    /// </summary>
    public class EventProgramTarget
    {
        public int EventId { get; set; }
        public virtual Event Event { get; set; } = null!;

        public int ProgramId { get; set; }
        public virtual AcademicProgram Program { get; set; } = null!;
    }
}
