using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Requests;

/// <summary>Searches the site for a movie and ranks what it finds.</summary>
public sealed class ReleaseSearch(SiteMonitor monitor, SettingsStore settings)
{
    private const int ParallelFetches = 2;

    /// <summary>Keeps a search within the 5 seconds a user waits. Ignored while no release is acceptable yet.</summary>
    private const int EnoughFetches = 8;

    public Task<Ranking> RunAsync(Movie movie, CancellationToken ct) => monitor.UseAsync(async site =>
    {
        var query = new MovieQuery(movie.ImdbId, movie.HungarianTitle, movie.OriginalTitle, movie.Year);
        var profile = settings.Get().Profile;
        var torrents = await site.SearchMovieAsync(query, ct);
        var techInfo = new Dictionary<string, TechInfo?>();
        while (true)
        {
            var ranking = ReleaseRanker.Rank(torrents, profile, query, movie.OriginalLanguage, techInfo);
            if (ranking.FetchNext.Count == 0 || (ranking.Accepted.Count > 0 && techInfo.Count >= EnoughFetches))
                return ranking;

            var ids = ranking.FetchNext.Take(ParallelFetches).Select(t => t.Id).ToList();
            var fetched = await Task.WhenAll(ids.Select(id => site.GetTechInfoAsync(id, ct)));
            foreach (var (id, tech) in ids.Zip(fetched))
                techInfo[id] = tech;
        }
    });
}
