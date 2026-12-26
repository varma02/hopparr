using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Shows;

/// <summary>Searches the site for a series and ranks what it finds for one season.</summary>
public sealed class SeriesReleaseSearch(SiteMonitor monitor, SettingsStore settings, TechInfoReader reader, EpisodeOrders orders, TimeProvider clock)
{
    /// <summary>Keeps a search within the 5 seconds a user waits. Ignored for what has no acceptable release yet.</summary>
    private const int EnoughFetches = 8;

    /// <summary>Not even then more. What is read is remembered, so the next search goes on from there.</summary>
    private const int MaxFetches = 24;

    /// <summary>A request for several seasons searches once for each of them; the listing is the same.</summary>
    private static readonly TimeSpan ListingLifetime = TimeSpan.FromMinutes(1);

    private readonly Lock gate = new();
    private readonly Dictionary<int, (DateTimeOffset ReadAt, IReadOnlyList<SiteTorrent> Torrents)> listings = [];

    /// <summary>
    /// What to download for as many of the missing episodes as possible: packs, if the season is over and some are acceptable, and then
    /// the best release for each episode that they lack. A single pack is enough, unless the site has the season in parts.
    /// </summary>
    /// <param name="prefersEpisodes">Takes packs only when some episode cannot be had alone.</param>
    public Task<IReadOnlyList<PickedRelease>> FindBestAsync(
        SeriesDetails series, SeasonNeed need, bool prefersEpisodes, CancellationToken ct) => monitor.UseAsync<IReadOnlyList<PickedRelease>>(async site =>
    {
        var ranker = await RankerForAsync(await ListAsync(site, series, ct), series, need, ct);
        var read = new Dictionary<string, TechInfo?>();
        IReadOnlyList<PickedRelease> packs = [], episodes = [];
        if (!prefersEpisodes) packs = await PickAsync(site, ranker, isPack: true, read, ct);
        if (!IsAll(packs)) episodes = await PickAsync(site, ranker, isPack: false, read, ct);
        if (prefersEpisodes && !IsAll(episodes)) packs = await PickAsync(site, ranker, isPack: true, read, ct);
        return [.. packs, .. episodes.Where(e => need.Missing.Any(number => e.Coverage.Has(number) && !packs.Any(p => p.Coverage.Has(number))))];

        bool IsAll(IReadOnlyList<PickedRelease> picks) => need.Missing.All(number => picks.Any(p => p.Coverage.Has(number)));
    });

    /// <summary>The packs to replace single episodes, which are the missing ones here. None when the season is not over.</summary>
    public Task<IReadOnlyList<PickedRelease>> FindPacksAsync(SeriesDetails series, SeasonNeed need, CancellationToken ct) => monitor.UseAsync(async site =>
        await PickAsync(site, await RankerForAsync(await ListAsync(site, series, ct), series, need, ct), isPack: true, [], ct));

    /// <summary>Asks the site which seasons it has, for <see cref="EpisodeOrders"/>, unless that is known already.</summary>
    public async Task LookOnceAsync(SeriesDetails series, CancellationToken ct)
    {
        if (!orders.HasSeen(series)) await monitor.UseAsync(site => ListAsync(site, series, ct));
    }

    /// <summary>
    /// Everything the site has of the series, for an admin to choose from, whether or not the season is over. Of a long list, tech
    /// info is only read for the most likely releases.
    /// </summary>
    /// <param name="text">Searched for instead of the series; null for the series.</param>
    public async Task<IReadOnlyList<SeriesCandidate>> FindAllAsync(SeriesDetails series, SeasonNeed need, string? text, CancellationToken ct)
    {
        if (text is not null) await LookOnceAsync(series, ct);
        return await monitor.UseAsync<IReadOnlyList<SeriesCandidate>>(async site =>
        {
            var torrents = text is null ? await AskAsync(site, series, ct) : await site.SearchSeriesTextAsync(text, ct);
            var ranker = await RankerForAsync(torrents, series, need, ct);
            var read = new Dictionary<string, TechInfo?>();
            foreach (var some in ranker.OfThisSeason.Take(MaxFetches).Chunk(TechInfoReader.Parallel))
                await reader.ReadAsync(site, some, read, ct);
            return ranker.RankAll(read);
        });
    }

    private async Task<IReadOnlyList<PickedRelease>> PickAsync(
        ITorrentSite site, SeriesRanker ranker, bool isPack, Dictionary<string, TechInfo?> read, CancellationToken ct)
    {
        await ReadUsefulAsync(site, () => ranker.Rank(isPack, read), read, ct);
        return ranker.Pick(isPack, read);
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

    private async Task<IReadOnlyList<SiteTorrent>> ListAsync(ITorrentSite site, SeriesDetails series, CancellationToken ct)
    {
        lock (gate)
        {
            if (listings.TryGetValue(series.Series.TvdbId, out var known) && clock.GetUtcNow() - known.ReadAt < ListingLifetime) return known.Torrents;
        }
        var torrents = await AskAsync(site, series, ct);
        lock (gate)
        {
            var now = clock.GetUtcNow();
            foreach (var (id, listing) in listings)
                if (now - listing.ReadAt >= ListingLifetime) listings.Remove(id);
            listings[series.Series.TvdbId] = (now, torrents);
        }
        return torrents;
    }

    private async Task<IReadOnlyList<SiteTorrent>> AskAsync(ITorrentSite site, SeriesDetails series, CancellationToken ct)
    {
        var query = QueryFor(series.Series);
        var torrents = await site.SearchSeriesAsync(query, ct);
        orders.Remember(series, torrents.Where(t => SeriesRanker.IsSameSeries(t, query)));
        return torrents;
    }

    private async Task<SeriesRanker> RankerForAsync(IReadOnlyList<SiteTorrent> torrents, SeriesDetails series, SeasonNeed need, CancellationToken ct) => new(
        torrents, settings.Get().SeriesProfile, QueryFor(series.Series), series.Series.OriginalLanguage, need with { Order = await orders.GetAsync(series, ct) });

    private static SeriesQuery QueryFor(Series series) =>
        new(series.ImdbId, series.HungarianTitle, series.EnglishTitle, series.OriginalTitle, series.Year);
}
