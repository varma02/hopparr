using System.Text.RegularExpressions;

namespace Hopparr.Server.Releases;

public enum ReleaseSource
{
    Unknown, Workprint, Cam, Telesync, Telecine, Screener, Tv, Dvd, WebRip, WebDl, BluRay, Remux, DvdDisc, BluRayDisc,
}

public static class QualityResolver
{
    /// <param name="resolution">2160, 1080, 720, or anything lower for SD. Null when not known.</param>
    public static Quality Resolve(ReleaseSource source, int? resolution) => (source, resolution) switch
    {
        (ReleaseSource.Workprint, _) => Quality.Workprint,
        (ReleaseSource.Cam, _) => Quality.Cam,
        (ReleaseSource.Telesync, _) => Quality.Telesync,
        (ReleaseSource.Telecine, _) => Quality.Telecine,
        (ReleaseSource.Screener, _) => Quality.Screener,
        (ReleaseSource.DvdDisc, _) => Quality.DvdDisc,
        (ReleaseSource.BluRayDisc, _) => Quality.BluRayDisc,
        (ReleaseSource.Dvd, _) or (_, < 720) => Quality.Sd,
        (_, null) => Quality.Unknown,
        (ReleaseSource.WebRip, 720) => Quality.WebRip720,
        (ReleaseSource.WebRip, 1080) => Quality.WebRip1080,
        (ReleaseSource.WebRip, _) => Quality.WebRip2160,
        (ReleaseSource.WebDl, 720) => Quality.WebDl720,
        (ReleaseSource.WebDl, 1080) => Quality.WebDl1080,
        (ReleaseSource.WebDl, _) => Quality.WebDl2160,
        (ReleaseSource.Remux, 1080) => Quality.Remux1080,
        (ReleaseSource.Remux, 2160) => Quality.Remux2160,
        (ReleaseSource.BluRay or ReleaseSource.Remux, 720) => Quality.BluRay720,
        (ReleaseSource.BluRay, 1080) => Quality.BluRay1080,
        (ReleaseSource.BluRay, _) => Quality.BluRay2160,
        // Like Radarr, a resolution without a source ("Movie 1080p") counts as a TV capture.
        (_, 720) => Quality.Hdtv720,
        (_, 1080) => Quality.Hdtv1080,
        _ => Quality.Hdtv2160,
    };

    /// <summary>The quality of a movie in its file name, which Jellyfin shows as the name of the version: "BluRay-1080p", or only "1080p".</summary>
    /// <param name="resolution">For when the name does not tell it.</param>
    /// <returns>Null when nothing is known.</returns>
    public static string? LabelOf(ReleaseName name, int? resolution = null)
    {
        resolution = name.Resolution ?? resolution;
        if (name.Source == ReleaseSource.Unknown) return resolution is null ? null : $"{resolution}p";
        var quality = Resolve(name.Source, resolution);
        return quality == Quality.Unknown ? $"{name.Source}" : Regex.Replace($"{quality}", @"\d+$", "-$0p");
    }

    /// <summary>Either side is enough, so cropped encodes such as 1920x804 or 1440x1080 are still 1080p. Some 720p ones are wider than 1280, such as 1482x620.</summary>
    public static int? ResolutionOf(int? width, int? height) => (width, height) switch
    {
        (null, null) => null,
        ( > 2000, _) or (_, > 1200) => 2160,
        ( > 1700, _) or (_, > 800) => 1080,
        ( > 1100, _) or (_, > 580) => 720,
        _ => 480,
    };
}
