namespace Hopparr.Contracts;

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
    /// <summary>Favours small files: 720p Blu-ray encodes usually come first in size, then web releases.</summary>
    public static QualityProfile Default { get; } = new(
        Qualities:
        [
            new(Quality.BluRay720, MaxGiB: 10, LastResortGiB: 12),
            new(Quality.WebDl1080, MaxGiB: 10, LastResortGiB: 12),
            new(Quality.WebRip1080, MaxGiB: 10, LastResortGiB: 12),
            new(Quality.WebDl720, MaxGiB: 10, LastResortGiB: 12),
            new(Quality.WebRip720, MaxGiB: 10, LastResortGiB: 12),
            new(Quality.BluRay1080, MaxGiB: 10, LastResortGiB: 12),
            new(Quality.Remux1080, MaxGiB: 10, LastResortGiB: 12),
            new(Quality.Hdtv1080, MaxGiB: 10, LastResortGiB: 12),
            new(Quality.Hdtv720, MaxGiB: 10, LastResortGiB: 12),
        ],
        LanguageTiers:
        [
            new(Audio: ["hu", LanguageTier.Original], Subtitles: []),
            new(Audio: ["hu"], Subtitles: []),
            new(Audio: [], Subtitles: ["hu"]),
        ],
        MinSeeders: 1,
        PreferredWords: [],
        BlockedWords: []);

    /// <summary>The same order. The sizes are for one episode; a pack is judged by its average.</summary>
    public static QualityProfile SeriesDefault { get; } = Default with
    {
        Qualities = Default.Qualities.Select(q => q with { MaxGiB = 2, LastResortGiB = 3 }).ToList(),
    };
}

/// <summary>Size limits are per movie or per episode; null means no limit.</summary>
/// <param name="LastResortGiB">
/// Releases between <paramref name="MaxGiB"/> and this size are only picked when no smaller release is acceptable.
/// </param>
public sealed record AllowedQuality(
    Quality Quality, double? MinGiB = null, double? MaxGiB = null, double? LastResortGiB = null);

/// <summary>
/// ISO 639-1 codes a release must all have, or <see cref="Original"/>. An empty list accepts any language.
/// </summary>
public sealed record LanguageTier(IReadOnlyList<string> Audio, IReadOnlyList<string> Subtitles)
{
    /// <summary>Stands for the language the movie was made in.</summary>
    public const string Original = "original";
}
