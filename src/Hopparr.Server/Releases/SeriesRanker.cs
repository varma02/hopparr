using Hopparr.Server.Shows;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Releases;

/// <param name="Missing">The wanted episodes.</param>
/// <param name="IsOver">
/// Every episode has aired. Before that, no pack is taken automatically, unless the site has a part of the season as one of its own and
/// that is over.
/// </param>
/// <param name="EpisodeCounts">How many episodes each season has. A pack's size is divided by those it covers.</param>
/// <param name="MaxLanguageTier">The worst tier that is still good enough, when a pack is to replace episodes; null for any.</param>
/// <param name="Excluded">IDs of torrents that turned out not to have what their names promise.</param>
/// <param name="Order">In which the site numbers the episodes; null for the same as here.</param>
public sealed record SeasonNeed(
    int Season,
    IReadOnlySet<int> Missing,
    bool IsOver,
    IReadOnlyDictionary<int, int> EpisodeCounts,
    int? MaxLanguageTier = null,
    IReadOnlyCollection<string>? Excluded = null,
    EpisodeOrder? Order = null);

/// <param name="Coverage">See <see cref="SeriesCandidate"/>.</param>
/// <param name="LanguageTier">Index in the profile's language tiers.</param>
/// <param name="Order">See <see cref="SeasonNeed"/>.</param>
public sealed record PickedRelease(string TorrentId, string Name, ReleaseCoverage Coverage, int LanguageTier, EpisodeOrder? Order);

/// <param name="Coverage">
/// Null when the name does not tell. Translated from another order, it is only about the season that was asked for, or the first one that the
/// release has when it lacks that.
/// </param>
/// <param name="BytesPerEpisode">Null when it is not known how many episodes the release has.</param>
public sealed record SeriesCandidate(Candidate Release, ReleaseCoverage? Coverage, long? BytesPerEpisode);

/// <summary>Judges what the site has of a series for one season, by the same rules as movies.</summary>
public sealed class SeriesRanker
{
    /// <summary>By torrent ID.</summary>
    private readonly Dictionary<string, SeriesRelease> releases;
    private readonly SeasonNeed need;
    private readonly QualityProfile profile;
    private readonly string originalLanguage;

    /// <param name="IsOver">Everything that it should have has aired.</param>
    private sealed record SeriesRelease(Release Release, ReleaseCoverage? Coverage, bool IsOver);

    /// <param name="originalLanguage">ISO 639-1 code.</param>
    public SeriesRanker(
        IEnumerable<SiteTorrent> torrents, QualityProfile profile, SeriesQuery series, string originalLanguage, SeasonNeed need)
    {
        this.need = need;
        this.originalLanguage = originalLanguage;
        this.profile = need.MaxLanguageTier is { } worst
            ? profile with { LanguageTiers = profile.LanguageTiers.Take(worst + 1).ToList() }
            : profile;
        releases = torrents.Where(t => need.Excluded?.Contains(t.Id) != true).ToDictionary(t => t.Id, t => Read(t, series, need));
    }

    /// <summary>One ranking for each missing episode, in their order, of the packs that have it, or of the other releases.</summary>
    public IReadOnlyList<Ranking> Rank(bool packs, IReadOnlyDictionary<string, TechInfo?> techInfo) => need.Missing
        .Order()
        .Select(episode => Rank(
            releases.Values.Where(r => r.Coverage is { } coverage && coverage.IsPack == packs && (r.IsOver || !packs) && coverage.Has(episode)), techInfo))
        .ToList();

    /// <summary>The best of each ranking, without a second release for an episode that an earlier one already has.</summary>
    public IReadOnlyList<PickedRelease> Pick(bool packs, IReadOnlyDictionary<string, TechInfo?> techInfo)
    {
        List<PickedRelease> picks = [];
        foreach (var (episode, ranking) in need.Missing.Order().Zip(Rank(packs, techInfo)))
        {
            if (ranking.Accepted is [var best, ..] && !picks.Exists(p => p.Coverage.Has(episode)))
                picks.Add(new PickedRelease(best.Torrent.Id, best.Torrent.Name, CoverageOf(best)!, best.LanguageTier!.Value, need.Order));
        }
        return picks;
    }

    /// <summary>What an admin may want for this season, packs first.</summary>
    public IEnumerable<SiteTorrent> OfThisSeason => releases.Values
        .Where(r => r.Coverage is not null && r.Release.Rejections.Count == 0)
        .OrderBy(r => r.Coverage!.IsPack ? 0 : 1)
        .ThenByDescending(r => r.Release.Torrent.Seeders)
        .Select(r => r.Release.Torrent);

    /// <summary>
    /// Everything. The acceptable releases come first: packs, then the episodes in their order, and the best first for each. Then
    /// come the rejected ones of this season, and those that have nothing to do with it.
    /// </summary>
    public IReadOnlyList<SeriesCandidate> RankAll(IReadOnlyDictionary<string, TechInfo?> techInfo)
    {
        var ranking = Rank(releases.Values, techInfo);
        return ranking.Accepted.OrderBy(c => CoverageOf(c)!.IsPack ? 0 : 1).ThenBy(c => CoverageOf(c)!.Episodes.FirstOrDefault())
            .Concat(ranking.Rejected.OrderBy(c =>
                c.Rejections.Contains(RejectionReason.WrongMovie) ? 2 : c.Rejections.Contains(RejectionReason.WrongSeason) ? 1 : 0))
            .Select(c => new SeriesCandidate(c, CoverageOf(c), releases[c.Torrent.Id].Release.SizeBytes))
            .ToList();
    }

    private Ranking Rank(IEnumerable<SeriesRelease> some, IReadOnlyDictionary<string, TechInfo?> techInfo) =>
        ReleaseRanker.Rank(some.Select(r => r.Release), profile, originalLanguage, techInfo);

    private ReleaseCoverage? CoverageOf(Candidate candidate) => releases[candidate.Torrent.Id].Coverage;

    public static bool IsSameSeries(SiteTorrent torrent, SeriesQuery series) => torrent.ImdbId is not null && series.ImdbId is not null
        ? torrent.ImdbId == series.ImdbId
        : SeriesReleaseName.Parse(torrent.Name).IsNamedAfter(series);

    private static SeriesRelease Read(SiteTorrent torrent, SeriesQuery series, SeasonNeed need)
    {
        var name = SeriesReleaseName.Parse(torrent.Name);
        var isSameSeries = IsSameSeries(torrent, series);
        var translated = name.Coverage is null ? null : need.Order?.Find(name.Coverage);
        var coverage = translated is null ? name.Coverage : InOneSeason(translated, need.Season, name.Coverage!.IsPack);
        // Extras are rejected as such.
        var hasSeason = coverage?.Includes(need.Season) ?? name.Release.IsExtras;
        RejectionReason[] rejections = !isSameSeries ? [RejectionReason.WrongMovie] : !hasSeason ? [RejectionReason.WrongSeason] : [];

        var isPack = coverage is { IsPack: true };
        var aired = translated?.Where(e => e.DefaultSeason is null || e.DefaultNumber <= need.EpisodeCounts.GetValueOrDefault(e.DefaultSeason.Value)).ToList();
        var seasons = !isPack ? 0 : aired?.DistinctBy(e => e.Season).Count() ?? need.EpisodeCounts.Count(c => coverage!.Includes(c.Key));
        var episodes = !isPack ? name.Coverage?.Episodes.Count ?? 0
            : aired?.Count ?? need.EpisodeCounts.Where(c => coverage!.Includes(c.Key)).Sum(c => c.Value);
        var release = new Release(torrent, name.Release, episodes == 0 ? null : torrent.SizeBytes / episodes, seasons, rejections);
        return new SeriesRelease(release, coverage, need.IsOver || (aired is not null && aired.Count == translated!.Count));
    }

    private static ReleaseCoverage? InOneSeason(IReadOnlyList<OrderedEpisode> translated, int season, bool isPack) => translated
        .Where(e => e.DefaultSeason is not null)
        .GroupBy(e => e.DefaultSeason!.Value, e => e.DefaultNumber!.Value)
        .OrderBy(s => s.Key != season).ThenBy(s => s.Key)
        .Select(s => new ReleaseCoverage(s.Key, s.Key, s.Order().ToList()) { IsPack = isPack })
        .FirstOrDefault();
}
