using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Requests;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Shows;

/// <param name="Key">Of the download; empty when it is about none.</param>
/// <param name="IsFinal">Trying again would not help.</param>
public sealed record SeasonProblem(string Key, FailureReason Reason, string? Detail, ImportFailure? ImportFailure = null, bool IsFinal = false);

/// <param name="Problem">The last one, if any. The other downloads went on all the same.</param>
/// <param name="IsWaiting">For a service or folder that does not work, which is not the request's fault.</param>
public sealed record AdvancedDownloads(SeasonRequest Request, SeasonProblem? Problem, bool IsWaiting);

/// <summary>Moves the downloads of a season on, side by side, and links each episode into the library when it is there.</summary>
public sealed class SeasonDownloads(
    SeasonTorrents torrents,
    QBittorrentClient qBittorrent,
    SeriesImporter importer,
    SeriesLibrary library,
    LibraryMonitor libraryMonitor,
    JellyfinClient jellyfin,
    SettingsStore settings,
    TimeProvider clock,
    ILogger<SeasonDownloads> logger)
{
    /// <summary>For each of the two scans: first of the series library, then of everything.</summary>
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromMinutes(2);

    /// <summary>A file that can be linked now.</summary>
    /// <param name="IsComplete">False for one that can be watched while the rest of it downloads.</param>
    /// <param name="Taken">Those of its episodes that must not be brought any more, because the library has them from elsewhere.</param>
    private sealed record ReadyVideo(EpisodeVideo Video, bool IsComplete, IReadOnlyList<int> Taken);

    /// <summary>Does for every download what can be done now. What was done already is found and not done again.</summary>
    /// <exception cref="QBittorrentUnreachableException"/>
    public async Task<AdvancedDownloads> AdvanceAsync(SeasonRequest request, SeriesDetails details, SeasonProgress progress, CancellationToken ct)
    {
        var known = (await qBittorrent.GetAsync(request.Downloads.Select(d => d.Hash).OfType<string>().ToHashSet(), ct)).ToDictionary(t => t.Hash);
        SeasonProblem? problem = null;
        var isWaiting = false;
        foreach (var key in request.Downloads.Select(d => d.Key).ToList())
        {
            if (request.Find(key) is not { } download) continue;
            var torrent = download.Hash is null ? null : known.GetValueOrDefault(download.Hash);
            var advanced = await AdvanceAsync(request, download, torrent, details, progress, ct);
            request = advanced.Request;
            problem = advanced.Problem ?? problem;
            isWaiting |= advanced.IsWaiting;
        }
        return new AdvancedDownloads(request, problem, isWaiting);
    }

    /// <summary>Does it for one download. What was reached before something went wrong is kept.</summary>
    /// <param name="torrent">Null when qBittorrent does not have it.</param>
    private async Task<AdvancedDownloads> AdvanceAsync(
        SeasonRequest request, SeasonTorrent download, TorrentStatus? torrent, SeriesDetails details, SeasonProgress progress, CancellationToken ct)
    {
        var key = download.Key;
        try
        {
            if (download.Stage == DownloadStage.Replaced)
                return Done(await torrents.TryCleanUpAsync(request, download, torrent, ct) ? request.Change(key, _ => null) : request);
            if (!download.IsDownloading) return Done(request);
            if (download.Stage == DownloadStage.Queued)
            {
                torrent = await torrents.FindOrAddAsync(download, ct);
                if (torrent is null) return Stuck(FailureReason.TorrentMissing, null);
                request = await torrents.StartAsync(request, download, torrent, ct);
                if (request.Find(key) is not { } started) return Done(request);
                download = started;
                torrent = (await qBittorrent.GetAsync([torrent.Hash], ct)).SingleOrDefault();
            }
            if (torrent is null) return Stuck(FailureReason.TorrentMissing, null);
            if (torrent.State is TorrentState.Error or TorrentState.MissingFiles) return Stuck(FailureReason.TorrentBroken, $"{torrent.State}");

            var videos = await FindReadyAsync(request, download, torrent, details, progress, ct);
            if (videos.Count > 0 && libraryMonitor.CheckSeries().Status != LibraryCheckStatus.Ok) return Waiting();
            foreach (var video in videos) request = await LinkAsync(request, key, video, ct);
            return Done(request);
        }
        catch (SiteLoginRequiredException)
        {
            // It is tried again until an admin has logged in; the site is not contacted before that.
            return Done(request);
        }
        catch (SiteLayoutException e) when (!download.IsChosen)
        {
            // The next search picks it again.
            logger.LogWarning(e, "Season request {Id}: the site has changed", request.Id);
            return Done(request.Change(key, _ => null));
        }
        catch (Exception e) when (ServiceFailure.IsTemporary(e, ct))
        {
            logger.LogWarning("Season request {Id} waits with '{Name}': {Reason}", request.Id, download.Name, e.Message);
            return Waiting();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Season request {Id} has a problem with '{Name}'", request.Id, download.Name);
            return new AdvancedDownloads(request, ProblemOf(key, e), IsWaiting: false);
        }

        static AdvancedDownloads Done(SeasonRequest request) => new(request, Problem: null, IsWaiting: false);

        AdvancedDownloads Waiting() => new(request, Problem: null, IsWaiting: true);

        AdvancedDownloads Stuck(FailureReason reason, string? detail)
        {
            logger.LogWarning("Season request {Id} has a problem with '{Name}': {Reason}", request.Id, download.Name, detail ?? $"{reason}");
            return new AdvancedDownloads(request, new SeasonProblem(key, reason, detail), IsWaiting: false);
        }
    }

    private static SeasonProblem ProblemOf(string key, Exception e) => e switch
    {
        QBittorrentRejectedException => new(key, FailureReason.QBittorrentRefused, e.Message),
        // A file that has just been completed can be missing for a moment, and a disk can get space again.
        ImportException { Reason: var reason } => new(
            key, FailureReason.ImportFailed, e.Message, reason, reason is not (ImportFailure.ContentMissing or ImportFailure.FileSystem)),
        _ => new(key, FailureReason.Unexpected, e.Message),
    };

    /// <summary>The files that can be linked now: complete ones, and one that can be watched while the rest of it downloads.</summary>
    private async Task<IReadOnlyList<ReadyVideo>> FindReadyAsync(
        SeasonRequest request, SeasonTorrent download, TorrentStatus torrent, SeriesDetails details, SeasonProgress progress, CancellationToken ct)
    {
        if (torrent.State == TorrentState.Checking) return [];

        var files = await qBittorrent.GetFilesAsync(torrent, ct);
        var pending = download.Pending.ToHashSet();
        var ready = new List<ReadyVideo>();
        foreach (var video in SeasonTorrents.VideosOf(download, request.Season, files).Where(v => v.Episodes.Any(pending.Contains)))
        {
            // Not by the torrent's state, which can be late when it was given more files.
            var isComplete = video.Video is { IsWanted: true, Progress: >= 1 };
            if (isComplete || CanBeWatched(video))
                ready.Add(new ReadyVideo(video, isComplete, download.IsChosen ? [] : video.Episodes.Where(pending.Contains).Where(IsTaken).ToList()));
        }
        return ready;

        // Only a torrent with this video alone downloads it from its beginning on.
        bool CanBeWatched(EpisodeVideo video) =>
            torrent.IsInOrder
            && settings.Get().WatchablePercent is { } percent
            && files.Count(f => f.IsWanted && TorrentContent.IsVideo(f.Name) && !TorrentContent.IsExtra(f.Name)) == 1
            && download.Links.Count == 0
            && !video.Episodes.Any(e => progress.InLibrary.Contains(e) || request.Delivered.Contains(e))
            && EarlyWatching.IsEnough(video.Video.Progress, percent, SeasonSchedule.RunningTime(details, request.Season, video.Episodes));

        // It came from elsewhere in the meantime, or the request brought it before and someone has deleted or replaced it.
        bool IsTaken(int episode) => request.Links.FirstOrDefault(l => l.IsComplete && l.Episodes.Contains(episode)) is { } own
            ? LibraryFolder.TargetOf(own.VideoPath) != own.Target
            : progress.InLibrary.Contains(episode);
    }

    private async Task<SeasonRequest> LinkAsync(SeasonRequest request, string key, ReadyVideo ready, CancellationToken ct)
    {
        var (video, isComplete, taken) = ready;
        if (taken.Count > 0)
        {
            request = request.Change(key, d => d.Without(taken));
            if (request.Find(key)?.Pending.Intersect(video.Episodes).Any() != true) return request;
        }

        ImportedEpisode imported;
        try
        {
            imported = importer.Import(video, request.Series, await library.GetFoldersAsync(request.Series, ct));
        }
        catch (ImportException e) when (!isComplete)
        {
            // It is a problem only if it is still so once the download is complete.
            logger.LogDebug("Season request {Id}: '{Name}' cannot be watched early: {Reason}", request.Id, video.Video.Name, e.Message);
            return request;
        }
        return imported.IsSkipped
            ? request.Change(key, d => d.Without(video.Episodes))
            : request.Link(key, new LinkedEpisode(video.Episodes, imported.VideoPath, video.Video.Path, isComplete, IsListed: false));
    }

    /// <summary>
    /// Has Jellyfin scan the series library for new links, and everything when that does not find them. After both scans the episodes
    /// are in their folder all the same, so Jellyfin will find them one day.
    /// </summary>
    public async Task<SeasonRequest> ScanAsync(SeasonRequest request, SeasonProgress progress, CancellationToken ct)
    {
        if (request.Links.FirstOrDefault(l => !l.IsListed) is not { } unlisted) return request;
        var now = clock.GetUtcNow();
        try
        {
            if (request.LibraryScanAt is null)
            {
                await jellyfin.ScanLibraryOfAsync(unlisted.VideoPath, ct);
                return request with { LibraryScanAt = now };
            }

            var isGivenUp = request.FullScanAt + ScanTimeout <= now;
            request = request with
            {
                Downloads = request.Downloads.Select(d => d with
                {
                    Links = d.Links.Select(l => l with
                    {
                        IsListed = l.IsListed || progress.LibraryPaths.Contains(l.VideoPath) || (l.IsComplete && isGivenUp),
                    }).ToList(),
                }).ToList(),
            };
            if (request.Links.All(l => l.IsListed) || request.FullScanAt is not null || now < request.LibraryScanAt + ScanTimeout) return request;
            await jellyfin.ScanEverythingAsync(ct);
            return request with { FullScanAt = now };
        }
        catch (Exception e) when (ServiceFailure.IsTemporary(e, ct))
        {
            logger.LogWarning("Season request {Id}: Jellyfin could not be asked to scan: {Reason}", request.Id, e.Message);
            return request;
        }
    }

    /// <summary>
    /// Ends everything that is downloading, for an admin. The torrents go first, so that none is left running for a stopped request.
    /// </summary>
    /// <param name="deleteFiles">See <see cref="StopDownload"/>.</param>
    public async Task<SeasonRequest> StopAsync(SeasonRequest request, bool deleteFiles, CancellationToken ct)
    {
        var stopped = request with
        {
            Status = RequestStatus.Stopped,
            NextStepAt = null,
            NextSearchAt = null,
            Downloads = request.Downloads.Select(d => d.Finished).OfType<SeasonTorrent>().ToList(),
        };
        foreach (var download in request.Downloads.Where(d => d.IsDownloading))
            await torrents.ReduceAsync(stopped, download, deleteFiles, ct);
        await UnlinkUnfinishedAsync(request);
        return stopped;
    }

    /// <summary>
    /// For a request that fails: takes back half episodes, and the download that is to blame except for what it has brought. The others
    /// go on when an admin approves the request again.
    /// </summary>
    /// <param name="key">Of that download.</param>
    public async Task<SeasonRequest> GiveUpAsync(SeasonRequest request, string key)
    {
        await UnlinkUnfinishedAsync(request);
        return (request with
        {
            Downloads = request.Downloads.Select(d => d with { Links = d.Links.Where(l => l.IsComplete).ToList() }).ToList(),
        }).Change(key, d => d.Finished);
    }

    private async Task UnlinkUnfinishedAsync(SeasonRequest request)
    {
        foreach (var link in request.Unfinished) await library.UnlinkAsync(link.VideoPath, link.Target);
    }

    public async Task SetPausedAsync(SeasonRequest request, bool isPaused, CancellationToken ct)
    {
        foreach (var hash in request.Downloads.Where(d => d.IsDownloading).Select(d => d.Hash).OfType<string>().Distinct())
            await qBittorrent.SetPausedAsync(hash, isPaused, ct);
    }
}
