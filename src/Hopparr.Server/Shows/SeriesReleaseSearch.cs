using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Shows;

/// <summary>Searches the site for a series and ranks what it finds for one season.</summary>
public sealed class SeriesReleaseSearch(SiteMonitor monitor, SettingsStore settings, TechInfoReader reader, TimeProvider clock)
{
    /// <summary>Keeps a search within the 5 seconds a user waits. Ignored for what has no acceptable release yet.</summary>
    private const int EnoughFetches = 8;

    /// <summary>Not even then more. What is read is remembered, so the next search goes on from there.</summary>
    private const int MaxFetches = 24;

    /// <summary>A request for several seasons searches once for each of them; the listing is the same.</summary>
    private static readonly TimeSpan ListingLifetime = TimeSpan.FromMinutes(1);

    private readonly Lock gate = new();
    private readonly Dictionary<int, (DateTimeOffset ReadAt, IReadOnlyList<SiteTorrent> Torrents)> listings = [];

    /// <summary>A pack when the season is over and one is acceptable, else the best release for each missing episode.</summary>
    public Task<SeasonPick> FindBestAsync(Series series, SeasonNeed need, CancellationToken ct) => monitor.UseAsync(async site =>
    {
        var ranker = RankerFor(await ListAsync(site, series, ct), series, need);
        var read = new Dictionary<string, TechInfo?>();
        if (need.IsOver && await FindPackAsync(site, ranker, read, ct) is { } pack) return new SeasonPick(pack, []);

        await ReadUsefulAsync(site, () => ranker.RankEpisodes(read), read, ct);
        return new SeasonPick(null, ranker.PickEpisodes(read));
    });

    /// <summary>A pack to replace single episodes; null when none is acceptable or the season is not over.</summary>
    public Task<PickedRelease?> FindPackAsync(Series series, SeasonNeed need, CancellationToken ct) => monitor.UseAsync(async site =>
        need.IsOver ? await FindPackAsync(site, RankerFor(await ListAsync(site, series, ct), series, need), [], ct) : null);

    /// <summary>
    /// Everything the site has of the series, for an admin to choose from, whether or not the season is over. Of a long list, tech
    /// info is only read for the most likely releases.
    /// </summary>
    /// <param name="text">Searched for instead of the series; null for the series.</param>
    public Task<IReadOnlyList<SeriesCandidate>> FindAllAsync(Series series, SeasonNeed need, string? text, CancellationToken ct) =>
        monitor.UseAsync(async site =>
        {
            var torrents = text is null ? await site.SearchSeriesAsync(QueryFor(series), ct) : await site.SearchSeriesTextAsync(text, ct);
            var ranker = RankerFor(torrents, series, need);
            var read = new Dictionary<string, TechInfo?>();
            foreach (var some in ranker.OfThisSeason.Take(MaxFetches).Chunk(TechInfoReader.Parallel))
                await reader.ReadAsync(site, some, read, ct);
            return ranker.RankAll(read);
        });

    private async Task<PickedRelease?> FindPackAsync(
        ITorrentSite site, SeriesRanker ranker, Dictionary<string, TechInfo?> read, CancellationToken ct)
    {
        await ReadUsefulAsync(site, () => [ranker.RankPacks(read)], read, ct);
        return ranker.RankPacks(read).Accepted is [var best, ..] ? ranker.Pick(best) : null;
    }

    /// <summary>Reads only as much tech info as it takes to know the best release of each ranking.</summary>
    private async Task ReadUsefulAsync(
        ITorrentSite site, Func<IReadOnlyList<Ranking>> rank, Dictionary<string, TechInfo?> read, CancellationToken ct)
    {
        while (read.Count < MaxFetches)
        {
            var next = rank()
                .Where(r => r.Accepted.Count == 0 || read.Count < EnoughFetches)
                .SelectMany(r => r.FetchNext.Index())
                .OrderBy(t => t.Index) // The most promising of every episode, before the second one of any.
                .Select(t => t.Item)
                .DistinctBy(t => t.Id)
                .Take(TechInfoReader.Parallel)
                .ToList();
            if (next.Count == 0) return;
            await reader.ReadAsync(site, next, read, ct);
        }
    }

    private async Task<IReadOnlyList<SiteTorrent>> ListAsync(ITorrentSite site, Series series, CancellationToken ct)
    {
        lock (gate)
        {
            if (listings.TryGetValue(series.TvdbId, out var known) && clock.GetUtcNow() - known.ReadAt < ListingLifetime) return known.Torrents;
        }
        var torrents = await site.SearchSeriesAsync(QueryFor(series), ct);
        lock (gate)
        {
            var now = clock.GetUtcNow();
            foreach (var (id, listing) in listings)
                if (now - listing.ReadAt >= ListingLifetime) listings.Remove(id);
            listings[series.TvdbId] = (now, torrents);
        }
        return torrents;
    }

    private SeriesRanker RankerFor(IReadOnlyList<SiteTorrent> torrents, Series series, SeasonNeed need) =>
        new(torrents, settings.Get().SeriesProfile, QueryFor(series), series.OriginalLanguage, need);

    private static SeriesQuery QueryFor(Series series) =>
        new(series.ImdbId, series.HungarianTitle, series.EnglishTitle, series.OriginalTitle, series.Year);
}
