using System.Text.Json.Serialization;

namespace Hopparr.Server.Releases;

/// <summary>Source and resolution together, like Radarr's quality list. Stored by name in profiles.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Quality>))]
public enum Quality
{
    Unknown,
    Workprint, Cam, Telesync, Telecine, Screener,
    /// <summary>Any encode below 720p, whatever its source.</summary>
    Sd,
    DvdDisc,
    Hdtv720, Hdtv1080, Hdtv2160,
    WebRip720, WebRip1080, WebRip2160,
    WebDl720, WebDl1080, WebDl2160,
    BluRay720, BluRay1080, BluRay2160,
    Remux1080, Remux2160,
    /// <summary>A Blu-ray folder structure (BD25, BD50...), untouched or re-encoded.</summary>
    BluRayDisc,
}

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

    /// <summary>Either side is enough, so cropped encodes such as 1920x804 or 1440x1080 are still 1080p.</summary>
    public static int? ResolutionOf(int? width, int? height) => (width, height) switch
    {
        (null, null) => null,
        ( > 2000, _) or (_, > 1200) => 2160,
        ( > 1300, _) or (_, > 800) => 1080,
        ( > 1100, _) or (_, > 580) => 720,
        _ => 480,
    };
}
