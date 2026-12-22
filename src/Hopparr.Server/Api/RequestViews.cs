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
        IReadOnlyList<MovieRequest> requests, Language language, Caller caller, CancellationToken ct)
    {
        var torrents = await GetTorrentsAsync(requests, ct);
        var now = clock.GetUtcNow();
        var denialDays = settings.Get().DenialDays;
        return requests.Select(request =>
        {
            var torrent = torrents.GetValueOrDefault(request.Id);
            var isPaused = torrent?.State == TorrentState.Stopped;
            return new RequestView(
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
                isPaused,
                request.IsWatchable,
                request.IsWatchable && !isPaused && torrent?.Eta is { } eta ? (long)EarlyWatching.WaitFor(eta, request.Movie).TotalSeconds : null);
        }).ToList();
    }

    public async Task<AdminRequestView> ShowToAdminAsync(MovieRequest request, Language language, Caller caller, CancellationToken ct) =>
        (await ShowToAdminAsync([request], language, caller, ct))[0];

    public async Task<IReadOnlyList<AdminRequestView>> ShowToAdminAsync(
        IReadOnlyList<MovieRequest> requests, Language language, Caller caller, CancellationToken ct) =>
        requests.Zip(
            await ShowAsync(requests, language, caller, ct),
            (request, view) => new AdminRequestView(
                view,
                request.Requesters,
                request.TorrentName,
                request.Failure,
                request.ImportFailure,
                request.FailureDetail,
                request.TorrentHash,
                request.IsExtra)).ToList();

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
