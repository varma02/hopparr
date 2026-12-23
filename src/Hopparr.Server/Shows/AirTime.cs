using System.Globalization;

namespace Hopparr.Server.Shows;

/// <summary>TVDB gives the local date and time of the country that a series is from.</summary>
public static class AirTime
{
    /// <summary>By TVDB's country codes. Where a country has several time zones, that of its main broadcasters.</summary>
    private static readonly Dictionary<string, TimeZoneInfo> TimeZones = new Dictionary<string, string>
    {
        ["usa"] = "America/New_York",
        ["can"] = "America/Toronto",
        ["mex"] = "America/Mexico_City",
        ["bra"] = "America/Sao_Paulo",
        ["arg"] = "America/Argentina/Buenos_Aires",
        ["col"] = "America/Bogota",
        ["gbr"] = "Europe/London",
        ["irl"] = "Europe/Dublin",
        ["hun"] = "Europe/Budapest",
        ["deu"] = "Europe/Berlin",
        ["aut"] = "Europe/Vienna",
        ["che"] = "Europe/Zurich",
        ["fra"] = "Europe/Paris",
        ["bel"] = "Europe/Brussels",
        ["nld"] = "Europe/Amsterdam",
        ["ita"] = "Europe/Rome",
        ["esp"] = "Europe/Madrid",
        ["prt"] = "Europe/Lisbon",
        ["swe"] = "Europe/Stockholm",
        ["nor"] = "Europe/Oslo",
        ["dnk"] = "Europe/Copenhagen",
        ["fin"] = "Europe/Helsinki",
        ["isl"] = "Atlantic/Reykjavik",
        ["pol"] = "Europe/Warsaw",
        ["cze"] = "Europe/Prague",
        ["svk"] = "Europe/Bratislava",
        ["svn"] = "Europe/Ljubljana",
        ["hrv"] = "Europe/Zagreb",
        ["srb"] = "Europe/Belgrade",
        ["rou"] = "Europe/Bucharest",
        ["bgr"] = "Europe/Sofia",
        ["grc"] = "Europe/Athens",
        ["tur"] = "Europe/Istanbul",
        ["ukr"] = "Europe/Kyiv",
        ["rus"] = "Europe/Moscow",
        ["isr"] = "Asia/Jerusalem",
        ["ind"] = "Asia/Kolkata",
        ["tha"] = "Asia/Bangkok",
        ["chn"] = "Asia/Shanghai",
        ["hkg"] = "Asia/Hong_Kong",
        ["twn"] = "Asia/Taipei",
        ["kor"] = "Asia/Seoul",
        ["jpn"] = "Asia/Tokyo",
        ["aus"] = "Australia/Sydney",
        ["nzl"] = "Pacific/Auckland",
        ["zaf"] = "Africa/Johannesburg",
    }.ToDictionary(zone => zone.Key, zone => TimeZoneInfo.FindSystemTimeZoneById(zone.Value));

    /// <param name="time">"21:00". Without one, the start of the day: looking for an episode too early does no harm.</param>
    /// <param name="country">UTC when it is unknown.</param>
    public static DateTimeOffset At(DateOnly date, string? time, string? country)
    {
        var local = date.ToDateTime(TimeOnly.TryParse(time, CultureInfo.InvariantCulture, out var parsed) ? parsed : TimeOnly.MinValue);
        var zone = TimeZones.GetValueOrDefault(country ?? "", TimeZoneInfo.Utc);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
