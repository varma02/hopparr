using Hopparr.Server.Downloads;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Api;

/// <summary>Shows requests the way the UI sees them, with progress and ETA fresh from qBittorrent.</summary>
public sealed class RequestViews(QBittorrentClient qBittorrent, SettingsStore settings, TimeProvider clock, ILogger<RequestViews> logger)
{
    public async Task<RequestView> ShowAsync(MovieRequest request, Language language, Caller caller, CancellationToken ct) =>
        (await ShowAsync([request], language, caller, ct))[0];

    public async Task<IReadOnlyList<RequestView>> ShowAsync(
        IReadOnlyList<MovieRequest> requests, Language language, Caller caller, CancellationToken ct) =>
        (await ShowWithTorrentsAsync(requests, language, caller, ct)).Select(shown => shown.View).ToList();

    private async Task<IReadOnlyList<(MovieRequest Request, RequestView View, TorrentStatus? Torrent)>> ShowWithTorrentsAsync(
        IReadOnlyList<MovieRequest> requests, Language language, Caller caller, CancellationToken ct)
    {
        var torrents = await GetTorrentsAsync(requests, ct);
        var now = clock.GetUtcNow();
        var (denialDays, watchablePercent) = (settings.Get().DenialDays, settings.Get().WatchablePercent);
        return requests.Select(request =>
        {
            var torrent = torrents.GetValueOrDefault(request.Id);
            var view = new RequestView(
                request.Id,
                request.Movie.TmdbId,
                request.Movie.ImdbId,
                request.Movie.TitleIn(language),
                request.Movie.Year,
                request.Movie.PosterUrl,
                request.Status,
                torrent?.Progress,
                (long?)torrent?.Eta?.TotalSeconds,
                request.CreatedAt,
                request.IsRequestedBy(caller.UserId),
                caller.IsAdmin || request.IsRequestedBy(caller.UserId) ? request.DenialReason : null,
                request.BlockAt(now, denialDays),
                torrent?.State == TorrentState.Stopped,
                request.IsWatchable,
                torrent is null ? null : (long?)EarlyWatching.WaitFor(request, torrent, watchablePercent)?.TotalSeconds);
            return (request, view, torrent);
        }).ToList();
    }

    public async Task<AdminRequestView> ShowToAdminAsync(MovieRequest request, Language language, Caller caller, CancellationToken ct) =>
        (await ShowToAdminAsync([request], language, caller, ct))[0];

    public async Task<IReadOnlyList<AdminRequestView>> ShowToAdminAsync(
        IReadOnlyList<MovieRequest> requests, Language language, Caller caller, CancellationToken ct) =>
        (await ShowWithTorrentsAsync(requests, language, caller, ct)).Select(shown => new AdminRequestView(
            shown.View,
            shown.Request.Requesters,
            shown.Request.TorrentName,
            shown.Request.Failure,
            shown.Request.ImportFailure,
            shown.Request.FailureDetail,
            shown.Request.TorrentHash,
            shown.Torrent?.SizeBytes,
            shown.Request.IsExtra)).ToList();

    /// <summary>
    /// By request. Holds only requests that are downloading, and none when qBittorrent does not answer: the requests
    /// are still worth showing.
    /// </summary>
    private async Task<Dictionary<Guid, TorrentStatus>> GetTorrentsAsync(IReadOnlyList<MovieRequest> requests, CancellationToken ct)
    {
        var downloading = requests.Where(r => r is { Status: RequestStatus.Downloading, TorrentHash: not null }).ToList();
        try
        {
            var torrents = await qBittorrent.GetAsync(downloading.Select(r => r.TorrentHash!).ToHashSet(), ct);
            return downloading
                .Join(torrents, r => r.TorrentHash, t => t.Hash, (r, t) => (r.Id, Torrent: t))
                .ToDictionary(pair => pair.Id, pair => pair.Torrent);
        }
        catch (Exception e) when (e is QBittorrentUnreachableException or QBittorrentRejectedException)
        {
            logger.LogWarning("No download progress: {Reason}", e.Message);
            return [];
        }
    }
}
