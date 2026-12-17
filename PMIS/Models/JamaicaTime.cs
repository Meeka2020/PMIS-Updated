namespace PMIS.Models;

public static class JamaicaTime
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-5);

    public static DateTimeOffset FromUtc(DateTime value) =>
        new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)).ToOffset(Offset);

    public static DateTime UtcStartOfDay(DateOnly date) =>
        new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), Offset).UtcDateTime;
}
