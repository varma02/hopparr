using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Requests;

/// <summary>Searches the site for a movie and ranks what it finds.</summary>
public sealed class ReleaseSearch(SiteMonitor monitor, SettingsStore settings, TechInfoReader reader)
{
    /// <summary>Keeps a search within the 5 seconds a user waits. Ignored while no release is acceptable yet.</summary>
    private const int EnoughFetches = 8;

    /// <summary>Reads only as much tech info as it takes to know the best release.</summary>
    /// <param name="isLeftOut">For releases that are no use, however good they are.</param>
    public Task<Ranking> FindBestAsync(Movie movie, CancellationToken ct, Predicate<SiteTorrent>? isLeftOut = null) => monitor.UseAsync(async site =>
    {
        var query = QueryFor(movie);
        var torrents = (await site.SearchMovieAsync(query, ct)).Where(t => isLeftOut?.Invoke(t) != true).ToList();
        var techInfo = new Dictionary<string, TechInfo?>();
        while (true)
        {
            var ranking = Rank(torrents, query, movie, techInfo);
            if (ranking.FetchNext.Count == 0 || (ranking.Accepted.Count > 0 && techInfo.Count >= EnoughFetches))
                return ranking;

            await reader.ReadAsync(site, ranking.FetchNext.Take(TechInfoReader.Parallel), techInfo, ct);
        }
    });

    /// <summary>Reads the tech info of every release, for an admin who chooses by it.</summary>
    /// <param name="text">Searched for instead of the movie; null for the movie.</param>
    public Task<Ranking> FindAllAsync(Movie movie, string? text, CancellationToken ct) => monitor.UseAsync(async site =>
    {
        var query = QueryFor(movie);
        var torrents = text is null ? await site.SearchMovieAsync(query, ct) : await site.SearchTextAsync(text, ct);
        var techInfo = new Dictionary<string, TechInfo?>();
        foreach (var some in torrents.Chunk(TechInfoReader.Parallel))
            await reader.ReadAsync(site, some, techInfo, ct);
        return Rank(torrents, query, movie, techInfo);
    });

    private Ranking Rank(IReadOnlyList<SiteTorrent> torrents, MovieQuery query, Movie movie, Dictionary<string, TechInfo?> techInfo) =>
        ReleaseRanker.Rank(torrents, settings.Get().Profile, query, movie.OriginalLanguage, techInfo);

    private static MovieQuery QueryFor(Movie movie) => new(movie.ImdbId, movie.HungarianTitle, movie.OriginalTitle, movie.Year);
}
