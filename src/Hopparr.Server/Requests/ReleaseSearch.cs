using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;
using Microsoft.Extensions.Caching.Memory;

namespace Hopparr.Server.Requests;

/// <summary>Searches the site for a movie and ranks what it finds.</summary>
public sealed class ReleaseSearch(SiteMonitor monitor, SettingsStore settings, IMemoryCache cache)
{
    private const int ParallelFetches = 2;

    /// <summary>Keeps a search within the 5 seconds a user waits. Ignored while no release is acceptable yet.</summary>
    private const int EnoughFetches = 8;

    private static readonly TimeSpan TechInfoLifetime = TimeSpan.FromDays(1);

    /// <summary>Reads only as much tech info as it takes to know the best release.</summary>
    public Task<Ranking> FindBestAsync(Movie movie, CancellationToken ct) => monitor.UseAsync(async site =>
    {
        var query = QueryFor(movie);
        var torrents = await site.SearchMovieAsync(query, ct);
        var techInfo = new Dictionary<string, TechInfo?>();
        while (true)
        {
            var ranking = Rank(torrents, query, movie, techInfo);
            if (ranking.FetchNext.Count == 0 || (ranking.Accepted.Count > 0 && techInfo.Count >= EnoughFetches))
                return ranking;

            await FetchAsync(site, ranking.FetchNext.Take(ParallelFetches), techInfo, ct);
        }
    });

    /// <summary>Reads the tech info of every release, for an admin who chooses by it.</summary>
    /// <param name="text">Searched for instead of the movie; null for the movie.</param>
    public Task<Ranking> FindAllAsync(Movie movie, string? text, CancellationToken ct) => monitor.UseAsync(async site =>
    {
        var query = QueryFor(movie);
        var torrents = text is null ? await site.SearchMovieAsync(query, ct) : await site.SearchTextAsync(text, ct);
        var techInfo = new Dictionary<string, TechInfo?>();
        foreach (var some in torrents.Chunk(ParallelFetches))
            await FetchAsync(site, some, techInfo, ct);
        return Rank(torrents, query, movie, techInfo);
    });

    private async Task FetchAsync(
        ITorrentSite site, IEnumerable<SiteTorrent> torrents, Dictionary<string, TechInfo?> techInfo, CancellationToken ct)
    {
        var fetched = await Task.WhenAll(torrents.Select(async t => (t.Id, Tech: await cache.GetOrCreateAsync(("tech info", t.Id), entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TechInfoLifetime;
            return site.GetTechInfoAsync(t.Id, ct);
        }))));
        foreach (var (id, tech) in fetched)
            techInfo[id] = tech;
    }

    private Ranking Rank(IReadOnlyList<SiteTorrent> torrents, MovieQuery query, Movie movie, Dictionary<string, TechInfo?> techInfo) =>
        ReleaseRanker.Rank(torrents, settings.Get().Profile, query, movie.OriginalLanguage, techInfo);

    private static MovieQuery QueryFor(Movie movie) => new(movie.ImdbId, movie.HungarianTitle, movie.OriginalTitle, movie.Year);
}
