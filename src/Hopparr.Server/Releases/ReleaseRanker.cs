using Hopparr.Server.Sites;
using SortKey = (bool IsLastResort, int LanguageTier, int Quality, int MissingPreferredWords, int NegativeSeasons, int NotProper, int NegativeSeeders);

namespace Hopparr.Server.Releases;

/// <summary>A release to judge by the profile, whether it is a movie or a part of a series.</summary>
/// <param name="SizeBytes">Of the movie, or of one episode on average. Null when that is unknown; then no limit applies.</param>
/// <param name="Seasons">Of two packs that the profile likes equally, the one with more seasons wins. 0 for everything else.</param>
/// <param name="Rejections">What rules it out whatever the profile says.</param>
public sealed record Release(
    SiteTorrent Torrent, ReleaseName Name, long? SizeBytes, int Seasons, IReadOnlyList<RejectionReason> Rejections);

/// <param name="IsAudioGuessed">No tech info lists the audio languages, so they come from the listing and the name.</param>
/// <param name="LanguageTier">Index in the profile's language tiers; null when none fits.</param>
/// <param name="Rejections">Empty when the release may be picked automatically.</param>
public sealed record Candidate(
    SiteTorrent Torrent,
    Quality Quality,
    IReadOnlySet<string> AudioLanguages,
    IReadOnlySet<string> SubtitleLanguages,
    bool IsAudioGuessed,
    int? LanguageTier,
    IReadOnlyList<RejectionReason> Rejections);

/// <param name="Accepted">Best first.</param>
/// <param name="FetchNext">Torrents whose tech info could still change the best pick, most promising first.
/// Empty means the first accepted release is final.</param>
public sealed record Ranking(
    IReadOnlyList<Candidate> Accepted,
    IReadOnlyList<Candidate> Rejected,
    IReadOnlyList<SiteTorrent> FetchNext);

public static class ReleaseRanker
{
    /// <summary>
    /// Ranks with what is known so far. Fetch tech info for the start of <see cref="Ranking.FetchNext"/>, add it to
    /// <paramref name="techInfo"/> and rank again, until nothing is left to fetch or time runs out.
    /// </summary>
    /// <param name="originalLanguage">ISO 639-1 code.</param>
    /// <param name="techInfo">By torrent ID. A null value means it was fetched but the torrent has none.</param>
    public static Ranking Rank(
        IEnumerable<SiteTorrent> torrents,
        QualityProfile profile,
        MovieQuery movie,
        string originalLanguage,
        IReadOnlyDictionary<string, TechInfo?> techInfo) => Rank(
            torrents.Select(t => new Release(
                t, ReleaseName.Parse(t.Name), t.SizeBytes, Seasons: 0, IsSameMovie(t, movie) ? [] : [RejectionReason.WrongMovie])),
            profile, originalLanguage, techInfo);

    /// <inheritdoc cref="Rank(IEnumerable{SiteTorrent}, QualityProfile, MovieQuery, string, IReadOnlyDictionary{string, TechInfo?})"/>
    public static Ranking Rank(
        IEnumerable<Release> releases, QualityProfile profile, string originalLanguage, IReadOnlyDictionary<string, TechInfo?> techInfo)
    {
        var evaluations = releases.Select(r => Evaluate(r, profile, originalLanguage, techInfo)).ToList();
        var accepted = evaluations.Where(e => e.Key is not null).OrderBy(e => e.Key).ToList();
        var best = accepted.FirstOrDefault()?.Key;
        return new Ranking(
            accepted.Select(e => e.Candidate).ToList(),
            evaluations.Where(e => e.Key is null).Select(e => e.Candidate).ToList(),
            evaluations
                .Where(e => e.KeyAfterFetch is { } key && (best is null || key.CompareTo(best.Value) < 0))
                .OrderBy(e => e.KeyAfterFetch)
                .Select(e => e.Candidate.Torrent)
                .ToList());
    }

    /// <param name="Key">Smaller is better; null when rejected.</param>
    /// <param name="KeyAfterFetch">The best key that tech info could still lead to; null when fetching is pointless.</param>
    private sealed record Evaluation(Candidate Candidate, SortKey? Key, SortKey? KeyAfterFetch);

    private static Evaluation Evaluate(
        Release release, QualityProfile profile, string originalLanguage, IReadOnlyDictionary<string, TechInfo?> techInfo)
    {
        var (torrent, name) = (release.Torrent, release.Name);
        var isFetched = techInfo.TryGetValue(torrent.Id, out var tech);
        var quality = QualityOf(torrent, name, tech);
        var isAudioGuessed = tech is not { AudioLanguages.Count: > 0 };
        var audio = isAudioGuessed ? AudioFromListing(torrent, name, originalLanguage) : tech!.AudioLanguages;
        var subtitles = tech is { SubtitleLanguages.Count: > 0 } ? tech.SubtitleLanguages : name.SubtitleLanguages;

        var sizeGiB = release.SizeBytes / (double)(1L << 30);
        var qualityIndex = IndexOf(profile.Qualities, q => q.Quality == quality);
        var tier = TierOf(audio.Contains, subtitles.Contains);

        // Tech info cannot cure these.
        List<RejectionReason> rejections = [.. release.Rejections];
        if (name.IsExtras) rejections.Add(RejectionReason.ExtrasOnly);
        if (quality != Quality.Unknown)
        {
            if (qualityIndex < 0) rejections.Add(RejectionReason.QualityNotAllowed);
            else if (IsTooSmall(profile.Qualities[qualityIndex])) rejections.Add(RejectionReason.TooSmall);
            else if (IsTooLarge(profile.Qualities[qualityIndex])) rejections.Add(RejectionReason.TooLarge);
        }
        if (torrent.Seeders < profile.MinSeeders) rejections.Add(RejectionReason.TooFewSeeders);
        if (profile.BlockedWords.Any(HasWord)) rejections.Add(RejectionReason.BlockedWord);

        SortKey? keyAfterFetch = null;
        if (!isFetched && rejections.Count == 0)
        {
            // Any language may turn up, except Hungarian audio the site and the name know nothing about.
            var possibleTier = TierOf(l => l != "hu" || audio.Contains("hu"), _ => true);
            var possibleQuality = quality == Quality.Unknown
                ? IndexOf(profile.Qualities, q => !IsTooSmall(q) && !IsTooLarge(q))
                : qualityIndex;
            if (possibleTier >= 0 && possibleQuality >= 0) keyAfterFetch = KeyFor(possibleTier, possibleQuality);
        }

        if (quality == Quality.Unknown) rejections.Add(RejectionReason.QualityUnknown);
        if (tier < 0) rejections.Add(RejectionReason.LanguageNotAccepted);

        return new Evaluation(
            new Candidate(torrent, quality, audio, subtitles, isAudioGuessed, tier < 0 ? null : tier, rejections),
            rejections.Count == 0 ? KeyFor(tier, qualityIndex) : null,
            keyAfterFetch);

        bool IsTooSmall(AllowedQuality allowed) => sizeGiB < allowed.MinGiB;
        bool IsTooLarge(AllowedQuality allowed) => sizeGiB > (allowed.LastResortGiB ?? allowed.MaxGiB);
        bool HasWord(string word) => $" {name.Tags} ".Contains($" {ReleaseName.Normalize(word)} ");

        SortKey KeyFor(int languageTier, int qualityPosition) => (
            sizeGiB > profile.Qualities[qualityPosition].MaxGiB,
            languageTier,
            qualityPosition,
            profile.PreferredWords.Count(w => !HasWord(w)),
            -release.Seasons,
            name.IsProper ? 0 : 1,
            -torrent.Seeders);

        int TierOf(Func<string, bool> hasAudio, Func<string, bool> hasSubtitles) => IndexOf(
            profile.LanguageTiers,
            t => t.Audio.All(l => hasAudio(l == Contracts.LanguageTier.Original ? originalLanguage : l))
                && t.Subtitles.All(hasSubtitles));
    }

    private static Quality QualityOf(SiteTorrent torrent, ReleaseName name, TechInfo? tech) => QualityResolver.Resolve(
        torrent.Format == TorrentFormat.DvdImage ? ReleaseSource.DvdDisc : name.Source,
        QualityResolver.ResolutionOf(tech?.VideoWidth, tech?.VideoHeight)
            ?? name.Resolution
            ?? (torrent.Format == TorrentFormat.Sd ? 480 : null));

    private static HashSet<string> AudioFromListing(SiteTorrent torrent, ReleaseName name, string originalLanguage)
    {
        var audio = name.AudioLanguages.ToHashSet();
        if (torrent.IsHungarian) audio.Add("hu");
        if (name.IsDualLanguage) audio.Add(originalLanguage);
        return audio;
    }

    private static bool IsSameMovie(SiteTorrent torrent, MovieQuery movie)
    {
        if (torrent.ImdbId is not null && movie.ImdbId is not null) return torrent.ImdbId == movie.ImdbId;

        var name = ReleaseName.Normalize(torrent.Name) + " ";
        return new[] { movie.HungarianTitle, movie.OriginalTitle }
            .OfType<string>()
            .Select(ReleaseName.Normalize)
            .Any(title => Enumerable.Range(movie.Year - 1, 3).Any(year => name.StartsWith($"{title} {year} ", StringComparison.Ordinal)));
    }

    private static int IndexOf<T>(IReadOnlyList<T> items, Func<T, bool> matches)
    {
        for (var i = 0; i < items.Count; i++)
            if (matches(items[i])) return i;
        return -1;
    }
}
