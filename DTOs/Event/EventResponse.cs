namespace SeamsApp.DTOs.Event
{
    public class EventResponse
    {
        public int EventId { get; set; }
        public string? Title { get; set; }
        public List<int> TargetYearLevels { get; set; } = new();
        public List<int> TargetPrograms { get; set; } = new();
        public List<string> TargetYearLevelNames { get; set; } = new();
        /// <summary>Active sessions belonging to the event.</summary>
        public int SessionCount { get; set; }
    }
}

