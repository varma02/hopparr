namespace Hopparr.Server.Releases;

/// <summary>What Hopparr may pick by itself. Edited in the admin panel and stored as JSON.</summary>
/// <param name="Qualities">Best first. A quality that is not listed is not allowed.</param>
/// <param name="LanguageTiers">Best first. A release that fits none is not accepted.</param>
/// <param name="PreferredWords">Whole words or phrases; the release with more of them wins a tie.</param>
/// <param name="BlockedWords">Whole words or phrases that rule a release out.</param>
public sealed record QualityProfile(
    IReadOnlyList<AllowedQuality> Qualities,
    IReadOnlyList<LanguageTier> LanguageTiers,
    int MinSeeders,
    IReadOnlyList<string> PreferredWords,
    IReadOnlyList<string> BlockedWords)
{
    public static QualityProfile Default { get; } = new(
        Qualities:
        [
            new(Quality.BluRay1080, MaxGiB: 25),
            new(Quality.WebDl1080, MaxGiB: 25),
            new(Quality.WebRip1080, MaxGiB: 25),
            new(Quality.Hdtv1080, MaxGiB: 25),
            new(Quality.BluRay720, MaxGiB: 12),
            new(Quality.WebDl720, MaxGiB: 12),
            new(Quality.WebRip720, MaxGiB: 12),
            new(Quality.Hdtv720, MaxGiB: 12),
        ],
        LanguageTiers:
        [
            new(Audio: ["hu", "en"], Subtitles: []),
            new(Audio: ["hu"], Subtitles: []),
            new(Audio: [], Subtitles: ["hu"]),
        ],
        MinSeeders: 1,
        PreferredWords: [],
        BlockedWords: []);
}

/// <summary>Size limits are per movie; null means no limit.</summary>
public sealed record AllowedQuality(Quality Quality, double? MinGiB = null, double? MaxGiB = null);

/// <summary>ISO 639-1 codes a release must all have. An empty list accepts any language.</summary>
public sealed record LanguageTier(IReadOnlyList<string> Audio, IReadOnlyList<string> Subtitles);
