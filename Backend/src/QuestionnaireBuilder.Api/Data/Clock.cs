namespace QuestionnaireBuilder.Api.Data;

public static class Clock
{
    // Postgres timestamptz keeps microseconds. Truncating here makes the value we
    // return right after a write equal to the value a later read returns.
    public static DateTime UtcNow()
    {
        var ticks = DateTime.UtcNow.Ticks;
        return new DateTime(ticks - ticks % 10, DateTimeKind.Utc);
    }
}
