using SeamsApp.Models.Base;

namespace SeamsApp.Utilities;

/// <summary>
/// Session wall-clock rules. A session's <c>Date</c> and start/end times are
/// Philippine Time (Asia/Manila) calendar values entered by department staff;
/// they are converted to UTC instants here so status and scan checks never
/// depend on the server machine's timezone or the viewing device's timezone.
/// </summary>
public static class SessionTimeUtility
{
    /// <summary>Philippine Time. Resolved by IANA id, falling back to the Windows id (same UTC+8, no DST).</summary>
    public static TimeZoneInfo PhilippineTime { get; } = ResolvePhilippineTime();

    public static DateTimeOffset GetStartInstantUtc(Attendance attendance) =>
        ToUtcInstant(attendance.Date, attendance.StartTime);

    public static DateTimeOffset GetEndInstantUtc(Attendance attendance) =>
        ToUtcInstant(attendance.Date, attendance.EndTime);

    public static DateTimeOffset ToUtcInstant(DateOnly date, TimeOnly time)
    {
        var wallClock = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        var utc = TimeZoneInfo.ConvertTimeToUtc(wallClock, PhilippineTime);
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    private static TimeZoneInfo ResolvePhilippineTime()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Singapore Standard Time");
        }
    }
}
