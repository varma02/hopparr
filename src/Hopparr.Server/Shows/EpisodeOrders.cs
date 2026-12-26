using Hopparr.Server.Api;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Shows;

/// <summary>
/// Finds out by which of TVDB's orders the site numbers the seasons of a series. An admin can choose it; otherwise the season numbers on
/// the site tell. They are remembered, so that the site need not be asked again for each file.
/// </summary>
public sealed class EpisodeOrders(TvdbClient tvdb, EpisodeOrderStore store, TimeProvider clock)
{
    /// <summary>Stands for TVDB's default order.</summary>
    public const string Default = "default";

    /// <summary>One can be a mistake in a name.</summary>
    private const int EnoughTorrents = 2;

    /// <summary>TVDB knows a new season by then.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromDays(30);

    /// <returns>Null when nothing is to be translated.</returns>
    public async Task<EpisodeOrder?> GetAsync(SeriesDetails series, CancellationToken ct)
    {
        var (choice, seasons) = store.Get(series.Series.TvdbId);
        if (choice == Default) return null;
        // TVDB can have dropped the order that was chosen.
        var chosen = choice is null ? null : (await tvdb.GetOrdersAsync(series, ct)).FirstOrDefault(o => o.Type == choice);
        return chosen ?? await DetectAsync(series, seasons ?? [], ct);
    }

    /// <summary>
    /// Only a season that the default order lacks tells that the site uses another one: that with every season of the site, and the
    /// fewest beyond them. Seasons that are only split differently cannot be told apart by their numbers.
    /// </summary>
    /// <param name="onSite">The numbers of the seasons there.</param>
    /// <returns>Null when that is the default order, or when it is not clear which one it is.</returns>
    public async Task<EpisodeOrder?> DetectAsync(SeriesDetails series, IReadOnlyList<int> onSite, CancellationToken ct)
    {
        if (!onSite.Except(series.Episodes.Select(e => e.Season)).Any()) return null;
        var best = (await tvdb.GetOrdersAsync(series, ct))
            .Select(order => (Order: order, Seasons: order.Episodes.Select(e => e.Season).ToHashSet()))
            .Where(o => o.Seasons.IsSupersetOf(onSite))
            .GroupBy(o => o.Seasons.Count, o => o.Order)
            .MinBy(o => o.Key)?.ToList();
        return best is not null && best.TrueForAll(o => o.Episodes.SequenceEqual(best[0].Episodes)) ? best[0] : null;
    }

    /// <summary>For the panel: what can be chosen, and what is.</summary>
    public async Task<EpisodeOrderSetting> ShowAsync(SeriesDetails series, CancellationToken ct)
    {
        var others = await tvdb.GetOrdersAsync(series, ct);
        var (choice, seasons) = store.Get(series.Series.TvdbId);
        return new EpisodeOrderSetting(
            choice == Default || others.Any(o => o.Type == choice) ? choice : null,
            seasons is null ? null : (await DetectAsync(series, seasons, ct))?.Type ?? Default,
            [
                new EpisodeOrderView(Default, null, SeasonsOf(series.Episodes.Select(e => e.Season))),
                .. others.Select(o => new EpisodeOrderView(o.Type, o.Name, SeasonsOf(o.Episodes.Select(e => e.Season)))),
            ]);

        static List<OrderSeason> SeasonsOf(IEnumerable<int> ofEpisodes) =>
            ofEpisodes.CountBy(season => season).OrderBy(s => s.Key).Select(s => new OrderSeason(s.Key, s.Value)).ToList();
    }

    /// <param name="type">Null to have Hopparr find it out.</param>
    /// <exception cref="ApiException">The series has no such order.</exception>
    public async Task ChooseAsync(SeriesDetails series, string? type, CancellationToken ct)
    {
        if (type is not (null or Default) && (await tvdb.GetOrdersAsync(series, ct)).All(o => o.Type != type)) throw new ApiException(ErrorCode.InvalidInput);
        store.SaveChoice(series.Series.TvdbId, type);
    }

    public bool HasSeen(SeriesDetails series) => store.Get(series.Series.TvdbId).SiteSeasons is not null;

    /// <summary>Remembers which seasons the site has, also those that go from it later.</summary>
    /// <param name="torrents">All that it has of the series now.</param>
    public void Remember(SeriesDetails series, IEnumerable<SiteTorrent> torrents)
    {
        var seasons = torrents.Where(TellsSeason)
            .Select(t => SeriesReleaseName.Parse(t.Name).Coverage)
            .SelectMany(c => c is { FirstSeason: { } first, LastSeason: { } last } ? Enumerable.Range(first, last - first + 1) : [])
            .CountBy(season => season)
            .Where(s => s.Value >= EnoughTorrents)
            .Select(s => s.Key);
        store.AddSiteSeasons(series.Series.TvdbId, seasons);

        // A new season that TVDB does not know yet would look like that of another order. TVDB is up to date when it has a new episode, too.
        bool TellsSeason(SiteTorrent torrent) => torrent.UploadedAt <= clock.GetUtcNow() - Patience
            || series.Episodes.Any(e => e.AirsAt > torrent.UploadedAt - Patience && e.AirsAt < torrent.UploadedAt.AddDays(1));
    }
}
