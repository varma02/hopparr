using Hopparr.Server.Downloads;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Shows;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Api;

/// <summary>Shows requests for seasons the way the UI sees them, like <see cref="RequestViews"/>.</summary>
public sealed class SeasonViews(
    TvdbClient tvdb, SeriesLibrary library, SeasonStore store, QBittorrentClient qBittorrent, SettingsStore settings, TimeProvider clock,
    ILogger<SeasonViews> logger)
{
    public SeriesResult Show(SeriesHit hit, bool isInLibrary) => new(
        hit.TvdbId, hit.ImdbId, hit.Title, hit.OriginalTitle, hit.Year, hit.Overview, hit.PosterUrl, isInLibrary);

    public async Task<SeriesView> ShowAsync(
        SeriesDetails details, IReadOnlyList<SeasonOverview> seasons, Language language, Caller caller, CancellationToken ct)
    {
        var torrents = await GetTorrentsAsync(seasons.Select(s => s.Request).OfType<SeasonRequest>(), ct);
        return new SeriesView(
            Show(details.ShowIn(language), seasons.Any(s => s.Progress.InLibrary.Count > 0)),
            seasons.Select(s => new SeasonView(
                s.Progress.Season,
                s.Progress.Episodes.Count,
                s.Progress.Aired.Count,
                CountInLibrary(s.Progress),
                s.Progress.Episodes.Min(e => e.AirsAt),
                s.State,
                s.Request is null ? null : Show(s.Request, s.Progress, torrents, language, caller))).ToList());
    }

    public async Task<SeasonRequestView> ShowAsync(SeasonRequest request, Language language, Caller caller, CancellationToken ct) =>
        (await ShowAsync([request], language, caller, ct))[0];

    public async Task<IReadOnlyList<SeasonRequestView>> ShowAsync(
        IReadOnlyList<SeasonRequest> requests, Language language, Caller caller, CancellationToken ct) =>
        (await ShowToAdminAsync(requests, language, caller, ct)).Select(shown => shown.Request).ToList();

    public async Task<AdminSeasonRequestView> ShowToAdminAsync(SeasonRequest request, Language language, Caller caller, CancellationToken ct) =>
        (await ShowToAdminAsync([request], language, caller, ct))[0];

    public async Task<IReadOnlyList<AdminSeasonRequestView>> ShowToAdminAsync(
        IReadOnlyList<SeasonRequest> requests, Language language, Caller caller, CancellationToken ct)
    {
        var torrents = GetTorrentsAsync(requests, ct);
        var series = requests.Select(r => r.Series).DistinctBy(s => s.TvdbId).ToList();
        var known = (await Task.WhenAll(series.Select(s => LookUpAsync(s, ct)))).ToDictionary(s => s.Details.Series.TvdbId);
        var byHash = await torrents;
        return requests.Select(request =>
        {
            var (details, episodes) = known[request.Series.TvdbId];
            var progress = new SeasonProgress(details, request.Season, request, episodes, clock.GetUtcNow());
            return new AdminSeasonRequestView(
                Show(request, progress, byHash, language, caller),
                request.Requesters,
                progress.Missing.Select(e => e.Number).ToList(),
                Downloading(request).Select(d => (Download: d, Torrent: TorrentOf(d, byHash))).Select(d => new SeasonDownload(
                    d.Download.Name, d.Download.Hash, d.Download.Pending.ToList(), d.Torrent?.SizeBytes, d.Torrent?.Progress)).ToList(),
                request.Failure,
                request.ImportFailure,
                request.FailureDetail);
        }).ToList();
    }

    /// <summary>See <see cref="EpisodeDownload"/>.</summary>
    public async Task<IReadOnlyList<EpisodeDownload>> ShowWatchableAsync(CancellationToken ct)
    {
        var watchable = (
            from request in store.GetActive()
            from download in request.Downloads
            from link in download.Links
            where link is { IsComplete: false, IsListed: true }
            select (Request: request, Download: download, Link: link)).ToList();
        var torrents = await GetTorrentsAsync(watchable.Select(w => w.Request), ct);
        var percent = settings.Get().WatchablePercent;
        var shown = await Task.WhenAll(watchable.Select(async w =>
        {
            if (TorrentOf(w.Download, torrents) is not { } torrent) return [];
            var runningTime = SeasonSchedule.RunningTime((await LookUpAsync(w.Request.Series, ct)).Details, w.Request.Season, w.Link.Episodes);
            var wait = (long?)EarlyWatching.WaitFor(torrent, runningTime, isLinked: true, percent)?.TotalSeconds;
            return w.Link.Episodes.Select(episode => new EpisodeDownload(
                w.Request.Series.TvdbId, w.Request.Series.ImdbId, w.Request.Season, episode, torrent.Progress, IsPaused(torrent), wait));
        }));
        return shown.SelectMany(s => s).ToList();
    }

    private SeasonRequestView Show(
        SeasonRequest request, SeasonProgress progress, IReadOnlyDictionary<string, TorrentStatus> torrents, Language language, Caller caller)
    {
        // A pack that replaces what is there already is not a user's business.
        var downloading = request.Status == SeasonStatus.Downloading
            ? Downloading(request).Select(d => TorrentOf(d, torrents)).OfType<TorrentStatus>().Distinct().ToList()
            : [];
        var size = downloading.Sum(t => t.SizeBytes);
        var hasEta = downloading.Count > 0 && downloading.All(t => t.Eta is not null || t.State == TorrentState.Complete);
        var isMine = request.IsRequestedBy(caller.UserId);
        return new SeasonRequestView(
            request.Id,
            request.Series.TvdbId,
            request.Series.ImdbId,
            request.Series.TitleIn(language),
            request.Series.Year,
            request.Series.PosterUrl,
            request.Season,
            request.Status,
            progress.Episodes.Count,
            progress.Aired.Count,
            CountInLibrary(progress),
            progress.NextAirsAt,
            downloading.Count == 0 ? null : size == 0 ? downloading.Average(t => t.Progress) : downloading.Sum(t => t.Progress * t.SizeBytes) / size,
            hasEta ? (long)downloading.Max(t => t.Eta ?? TimeSpan.Zero).TotalSeconds : null,
            request.CreatedAt,
            isMine,
            caller.IsAdmin || isMine ? request.DenialReason : null,
            request.BlockAt(clock.GetUtcNow(), settings.Get().DenialDays),
            downloading.Count > 0 && downloading.All(IsPaused));
    }

    /// <summary>Jellyfin can have more episodes than TVDB, for example of a double one that TVDB counts once.</summary>
    private static int CountInLibrary(SeasonProgress progress) => progress.Episodes.Count(e => progress.InLibrary.Contains(e.Number));

    private static IEnumerable<SeasonTorrent> Downloading(SeasonRequest request) => request.IsHalted ? [] : request.Downloads.Where(d => d.IsDownloading);

    private static TorrentStatus? TorrentOf(SeasonTorrent download, IReadOnlyDictionary<string, TorrentStatus> torrents) =>
        download.Hash is null ? null : torrents.GetValueOrDefault(download.Hash);

    private static bool IsPaused(TorrentStatus torrent) => torrent.State == TorrentState.Stopped;

    /// <summary>What is known of a series now. The requests are still worth showing when TVDB or Jellyfin does not answer.</summary>
    private async Task<(SeriesDetails Details, IReadOnlyList<LibraryEpisode> Library)> LookUpAsync(Series series, CancellationToken ct)
    {
        var details = await TryAsync(() => tvdb.GetSeriesAsync(series.TvdbId, ct)) ?? new SeriesDetails(series, HasEnded: false, null, null, []);
        return (details, await TryAsync(() => library.GetEpisodesAsync(series, ct)) ?? []);
    }

    /// <summary>By hash. Holds only what is downloading, and nothing when qBittorrent does not answer.</summary>
    private async Task<IReadOnlyDictionary<string, TorrentStatus>> GetTorrentsAsync(IEnumerable<SeasonRequest> requests, CancellationToken ct)
    {
        var hashes = requests.SelectMany(Downloading).Select(d => d.Hash).OfType<string>().ToHashSet();
        return (await TryAsync(() => qBittorrent.GetAsync(hashes, ct)) ?? []).ToDictionary(t => t.Hash);
    }

    private async Task<T?> TryAsync<T>(Func<Task<T>> ask) where T : class?
    {
        try
        {
            return await ask();
        }
        catch (Exception e) when (e is HttpRequestException or QBittorrentUnreachableException or QBittorrentRejectedException)
        {
            logger.LogWarning("Seasons are shown without some details: {Reason}", e.Message);
            return null;
        }
    }
}
