using Hopparr.Server.Sites;

namespace Hopparr.Server.Releases;

/// <param name="Missing">The wanted episodes.</param>
/// <param name="IsOver">Every episode has aired. Before that, no pack is taken automatically.</param>
/// <param name="EpisodeCounts">How many episodes each season has. A pack's size is divided by those it covers.</param>
/// <param name="MaxLanguageTier">The worst tier that is still good enough, when a pack is to replace episodes; null for any.</param>
/// <param name="Excluded">IDs of torrents that turned out not to have what their names promise.</param>
public sealed record SeasonNeed(
    int Season,
    IReadOnlySet<int> Missing,
    bool IsOver,
    IReadOnlyDictionary<int, int> EpisodeCounts,
    int? MaxLanguageTier = null,
    IReadOnlyCollection<string>? Excluded = null);

/// <summary>What to download for a season: a pack, or else releases for as many of the missing episodes as possible.</summary>
public sealed record SeasonPick(PickedRelease? Pack, IReadOnlyList<PickedRelease> Episodes);

/// <param name="LanguageTier">Index in the profile's language tiers.</param>
public sealed record PickedRelease(string TorrentId, string Name, ReleaseCoverage Coverage, int LanguageTier);

/// <param name="Coverage">Null when the name does not tell.</param>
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

    private sealed record SeriesRelease(Release Release, ReleaseCoverage? Coverage);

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

    /// <summary>Only the packs. To use like <see cref="ReleaseRanker.Rank(IEnumerable{Release}, QualityProfile, string, IReadOnlyDictionary{string, TechInfo?})"/>.</summary>
    public Ranking RankPacks(IReadOnlyDictionary<string, TechInfo?> techInfo) =>
        Rank(releases.Values.Where(r => r.Coverage is { IsPack: true }), techInfo);

    /// <summary>One ranking for each missing episode, in their order, of the releases that have it and are not packs.</summary>
    public IReadOnlyList<Ranking> RankEpisodes(IReadOnlyDictionary<string, TechInfo?> techInfo) => need.Missing
        .Order()
        .Select(episode => Rank(releases.Values.Where(r => r.Coverage?.Episodes.Contains(episode) == true), techInfo))
        .ToList();

    /// <summary>The best of each ranking, without a second release for an episode that an earlier one already has.</summary>
    public IReadOnlyList<PickedRelease> PickEpisodes(IReadOnlyDictionary<string, TechInfo?> techInfo)
    {
        List<PickedRelease> picks = [];
        foreach (var (episode, ranking) in need.Missing.Order().Zip(RankEpisodes(techInfo)))
        {
            if (ranking.Accepted.Count > 0 && !picks.Any(p => p.Coverage.Episodes.Contains(episode)))
                picks.Add(Pick(ranking.Accepted[0]));
        }
        return picks;
    }

    public PickedRelease Pick(Candidate accepted) => new(
        accepted.Torrent.Id, accepted.Torrent.Name, CoverageOf(accepted)!, accepted.LanguageTier!.Value);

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
        return ranking.Accepted.OrderBy(c => CoverageOf(c)!.Episodes.FirstOrDefault())
            .Concat(ranking.Rejected.OrderBy(c =>
                c.Rejections.Contains(RejectionReason.WrongMovie) ? 2 : c.Rejections.Contains(RejectionReason.WrongSeason) ? 1 : 0))
            .Select(c => new SeriesCandidate(c, CoverageOf(c), releases[c.Torrent.Id].Release.SizeBytes))
            .ToList();
    }

    private Ranking Rank(IEnumerable<SeriesRelease> some, IReadOnlyDictionary<string, TechInfo?> techInfo) =>
        ReleaseRanker.Rank(some.Select(r => r.Release), profile, originalLanguage, techInfo);

    private ReleaseCoverage? CoverageOf(Candidate candidate) => releases[candidate.Torrent.Id].Coverage;

    private static SeriesRelease Read(SiteTorrent torrent, SeriesQuery series, SeasonNeed need)
    {
        var name = SeriesReleaseName.Parse(torrent.Name);
        var coverage = name.Coverage;
        var isSameSeries = torrent.ImdbId is not null && series.ImdbId is not null
            ? torrent.ImdbId == series.ImdbId
            : name.IsNamedAfter(series);
        // Extras are rejected as such.
        var hasSeason = coverage?.Includes(need.Season) ?? name.Release.IsExtras;
        RejectionReason[] rejections = !isSameSeries ? [RejectionReason.WrongMovie] : !hasSeason ? [RejectionReason.WrongSeason] : [];

        var seasons = coverage is { IsPack: true } ? need.EpisodeCounts.Where(c => coverage.Includes(c.Key)).ToList() : [];
        var episodes = coverage is { IsPack: false } ? coverage.Episodes.Count : seasons.Sum(c => c.Value);
        var release = new Release(torrent, name.Release, episodes == 0 ? null : torrent.SizeBytes / episodes, seasons.Count, rejections);
        return new SeriesRelease(release, coverage);
    }
}
