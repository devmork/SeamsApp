namespace SeamsApp.Tests;

public sealed class MutableTimeProvider : TimeProvider
{
    private DateTimeOffset? _utcNow;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;

    public override DateTimeOffset GetUtcNow() => _utcNow ?? base.GetUtcNow();

    public void SetUtcTime(DateTimeOffset utcTime) => _utcNow = utcTime.ToUniversalTime();

    public void SetLocalTime(DateTime localTime)
    {
        var unspecified = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        _utcNow = new DateTimeOffset(unspecified, LocalTimeZone.GetUtcOffset(unspecified)).ToUniversalTime();
    }
}
