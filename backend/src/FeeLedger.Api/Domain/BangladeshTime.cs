namespace FeeLedger.Api.Domain;

/// <summary>
/// Every "day" in this system is a Bangladesh day (Asia/Dhaka, UTC+6), whatever time zone
/// the server runs in. Instants are stored in UTC; this class is the only place that turns
/// them into Bangladesh dates and back.
/// </summary>
public static class BangladeshTime
{
    public static readonly TimeZoneInfo Zone = ResolveZone();

    public static DateTimeOffset ToLocal(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone);

    public static DateOnly DateOf(DateTimeOffset instant) => DateOnly.FromDateTime(ToLocal(instant).DateTime);

    public static DateOnly Today(TimeProvider clock) => DateOf(clock.GetUtcNow());

    /// <summary>Turns a Bangladesh wall-clock time into the UTC instant it stands for.</summary>
    public static DateTimeOffset FromLocal(DateTime wallClock)
    {
        var unspecified = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, Zone.GetUtcOffset(unspecified)).ToUniversalTime();
    }

    /// <summary>
    /// The UTC window of one Bangladesh day: start inclusive, end exclusive.
    /// 2026-12-08 gives [2026-12-07T18:00Z, 2026-12-08T18:00Z).
    /// </summary>
    public static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) DayRange(DateOnly date)
    {
        var start = FromLocal(date.ToDateTime(TimeOnly.MinValue));
        var end = FromLocal(date.AddDays(1).ToDateTime(TimeOnly.MinValue));
        return (start, end);
    }

    private static TimeZoneInfo ResolveZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka");
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Slim containers may ship without tzdata. Bangladesh has no daylight saving, so a fixed +06:00 is equivalent.
            return TimeZoneInfo.CreateCustomTimeZone("Asia/Dhaka", TimeSpan.FromHours(6), "Bangladesh Standard Time", "Bangladesh Standard Time");
        }
    }
}
