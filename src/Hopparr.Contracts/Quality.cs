using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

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

/// <summary>Why Hopparr would not pick a release by itself.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RejectionReason>))]
public enum RejectionReason
{
    /// <summary>Or another series.</summary>
    WrongMovie,
    /// <summary>Has nothing of the season, or its name does not tell what it has.</summary>
    WrongSeason,
    ExtrasOnly, QualityUnknown, QualityNotAllowed, TooSmall, TooLarge, TooFewSeeders, BlockedWord,
    LanguageNotAccepted,
}
