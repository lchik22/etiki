namespace Api.Domain;

/// <summary>
/// Conversions between the business time zone and UTC. Trips are booked and
/// operated on Georgian local time (Asia/Tbilisi, UTC+4 with no daylight
/// saving); the database stores UTC only.
/// </summary>
public static class TbilisiTime
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tbilisi");

    public static DateTime ToUtc(DateOnly date, TimeOnly time) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time, DateTimeKind.Unspecified), Zone);

    /// <summary>The current calendar year in Georgia, used for year-stamped reference codes.</summary>
    public static int CurrentYear => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone).Year;
}
