namespace FormBuilder.Api.Data;

public static class TimeProviderExtensions
{
    // Postgres timestamptz keeps microseconds. Truncating here makes the value we
    // return right after a write equal to the value a later read returns.
    public static DateTime GetUtcNowMicros(this TimeProvider time)
    {
        var ticks = time.GetUtcNow().UtcTicks;
        return new DateTime(ticks - ticks % 10, DateTimeKind.Utc);
    }
}
