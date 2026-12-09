namespace SeamsApp.DTOs.Event
{
    public class EventRequest
    {
        public string? Title { get; set; }
        public List<int> TargetYearLevels { get; set; } = new();
    }
}

