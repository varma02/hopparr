using System.Diagnostics;
using Hopparr.Server.Alerts;
using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Requests;

/// <summary>
/// The state machine of a request. Each step does one thing and returns the request as it is afterwards; saving that
/// is the only way a request moves on, so after a restart it continues with the step it was at.
/// </summary>
public sealed class RequestWorkflow(
    MovieStore requests,
    SettingsStore settings,
    ReleaseSearch search,
    SiteMonitor site,
    QBittorrentClient qBittorrent,
    JellyfinClient jellyfin,
    MovieImporter importer,
    LibraryMonitor libraryMonitor,
    LibraryService library,
    LibraryRenamer renamer,
    ReplacedTorrents replacedTorrents,
    LibraryFolders libraries,
    SeasonStore seasons,
    AlertText alertText,
    AppConfig config,
    TimeProvider clock,
    ILogger<RequestWorkflow> logger)
{
    private const int MaxProblems = 5;
    private static readonly TimeSpan DownloadCheckInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LibraryCheckInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ProblemInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SeedingCheckInterval = TimeSpan.FromHours(1);

    /// <summary>For each of the two scans: first of the movie library, then of everything.</summary>
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromMinutes(2);

    /// <summary>By request ID. Its holder is the only one that works on the request.</summary>
    private readonly KeyedLock<Guid> gates = new();

    /// <summary>By TMDB ID. Its holder is the only one that changes the movie's folder, which all its requests share.</summary>
    private readonly KeyedLock<int> folders = new();

    /// <summary>Continues every due request with one of these statuses, one after the other.</summary>
    public async Task RunDueAsync(RequestStatus[] statuses, CancellationToken ct)
    {
        foreach (var request in requests.GetDue(clock.GetUtcNow()).Where(r => statuses.Contains(r.Status)))
            await RunAsync(request.Id, ct);
    }

    /// <summary>Takes all steps of one request that are due now. Does nothing when that is already going on.</summary>
    public async Task RunAsync(Guid id, CancellationToken ct)
    {
        using var gate = gates.TryEnter(id);
        if (gate is null) return;
        try
        {
            while (requests.Find(id) is { } request && request.NextStepAt <= clock.GetUtcNow())
            {
                // A step that lost against a change by an admin is dropped, and the loop goes on from that change.
                var (next, alert) = await TakeStepAsync(request, ct);
                requests.TrySave(next, alert);
            }
        }
        catch (SiteLoginRequiredException)
        {
            // The request stays due, so it continues once an admin has logged in.
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Hopparr is stopping. The request continues after the restart.
        }
    }

    /// <summary>
    /// Ends a download for an admin. The torrent goes first, so that none is left running for a stopped request; it stays
    /// when another request needs it.
    /// </summary>
    /// <param name="deleteFiles">See <see cref="StopDownload"/>.</param>
    public Task StopAsync(Guid id, bool deleteFiles, CancellationToken ct) => ChangeDownloadAsync(id, async request =>
    {
        if (request.TorrentHash is { } hash && !requests.GetActive().Any(r => r.Id != id && r.IsRunning && r.TorrentHash == hash))
            await qBittorrent.RemoveAsync(hash, deleteFiles, ct);
        return request.Start(clock.GetUtcNow()) with
        {
            Status = RequestStatus.Stopped, NextStepAt = null, TorrentId = request.TorrentId, TorrentName = request.TorrentName,
        };
    }, ct);

    /// <summary>Has a download import this file of its torrent, instead of what Hopparr would find.</summary>
    public Task ChooseFileAsync(Guid id, TorrentStatus torrent, string videoFile, CancellationToken ct) => ChangeDownloadAsync(
        id, request => Task.FromResult(request.Import(torrent, videoFile, clock.GetUtcNow()) with { TorrentId = request.TorrentId }), ct);

    /// <summary>Waits until no step is running, because that could still add a torrent or a link for the old state.</summary>
    private async Task ChangeDownloadAsync(Guid id, Func<MovieRequest, Task<MovieRequest>> change, CancellationToken ct)
    {
        using var gate = await gates.EnterAsync(id, ct);
        if (requests.Find(id) is not { Status: RequestStatus.Downloading } request) throw new ApiException(ErrorCode.WrongStatus);
        var changed = await change(request);
        await UnlinkAsync(request);
        if (!requests.TrySave(changed)) throw new ApiException(ErrorCode.WrongStatus);
    }

    private sealed record Step(MovieRequest Request, RequestAlert? Alert = null);

    private async Task<Step> TakeStepAsync(MovieRequest request, CancellationToken ct)
    {
        try
        {
            return request switch
            {
                { Status: RequestStatus.Searching or RequestStatus.NotFound } => await SearchAsync(request, ct),
                { Status: RequestStatus.Downloading, TorrentHash: null } => await AddTorrentAsync(request, ct),
                { Status: RequestStatus.Downloading } => await CheckDownloadAsync(request, request.TorrentHash, ct),
                { Status: RequestStatus.Importing, LibraryScanAt: null } => await ImportAsync(request, ct),
                { Status: RequestStatus.Importing } => await CheckLibraryAsync(request, ct),
                { Status: RequestStatus.Ready, Replaces.Torrents: { } old } => new Step(await CleanUpAsync(request, old, ct)),
                _ => throw new UnreachableException($"a request that is {request.Status} has no next step"),
            };
        }
        catch (SiteLayoutException e)
        {
            logger.LogWarning(e, "Request {Id}: the site has changed", request.Id);
            return new Step(request with { NextStepAt = NextRetry() });
        }
        catch (Exception e) when (ServiceFailure.IsTemporary(e, ct))
        {
            logger.LogWarning("Request {Id} waits while {Status}: {Reason}", request.Id, request.Status, e.Message);
            return Wait(request);
        }
        catch (ImportException e)
        {
            return await FailAsync(request with { ImportFailure = e.Reason }, FailureReason.ImportFailed, e.Message);
        }
        catch (QBittorrentRejectedException e)
        {
            return await ProblemAsync(request, FailureReason.QBittorrentRefused, e.Message);
        }
        catch (Exception e) when (e is not (SiteLoginRequiredException or OperationCanceledException))
        {
            logger.LogError(e, "Request {Id}: unexpected error while {Status}", request.Id, request.Status);
            return await ProblemAsync(request, FailureReason.Unexpected, e.Message);
        }
    }

    private async Task<Step> SearchAsync(MovieRequest request, CancellationToken ct)
    {
        // It may have been added in another way since the request was made.
        if (!request.IsExtra)
        {
            // A version that can be watched early may still fail or be stopped.
            var unfinished = requests.GetActive().Where(r => r.Status == RequestStatus.Downloading).Select(r => r.VideoPath).ToHashSet();
            var versions = await library.GetVersionsAsync(request.Movie, ct);
            if (versions.Any(v => v.Version.Kind is not (LibraryFileKind.Missing or LibraryFileKind.BrokenLink) && !unfinished.Contains(v.Version.Path)))
                return Ready(request);
        }

        var ranking = await search.FindBestAsync(request.Movie, ct);
        if (ranking.Accepted.FirstOrDefault()?.Torrent is { } torrent)
            return new Step(request.Download(torrent.Id, torrent.Name, clock.GetUtcNow()));

        return new Step(
            Next(request with { Status = RequestStatus.NotFound }, NextRetry()),
            request.Status != RequestStatus.Searching ? null
                : new RequestAlert(alertText.NotFound(request, ranking.Rejected.Count), [RequestStatus.NotFound]));
    }

    private async Task<Step> AddTorrentAsync(MovieRequest request, CancellationToken ct)
    {
        var file = await site.UseAsync(s => s.DownloadTorrentAsync(request.TorrentId!, ct));
        var hash = await qBittorrent.AddAsync(file, config.DownloadsPath, inOrder: settings.Get().WatchablePercent is not null, ct);
        return new Step(Next(request with { TorrentHash = hash }, clock.GetUtcNow() + DownloadCheckInterval));
    }

    private async Task<Step> CheckDownloadAsync(MovieRequest request, string hash, CancellationToken ct)
    {
        var torrent = (await qBittorrent.GetAsync([hash], ct)).SingleOrDefault();
        return torrent?.State switch
        {
            null => await TorrentMissingAsync(request),
            TorrentState.Error or TorrentState.MissingFiles =>
                await ProblemAsync(request, FailureReason.TorrentBroken, torrent.State.ToString()),
            TorrentState.Complete => new Step(Next(
                request with { Status = RequestStatus.Importing, IsWatchable = false, LibraryScanAt = null, FullScanAt = null }, clock.GetUtcNow())),
            _ => new Step(Next(await PrepareWatchingAsync(request, torrent, ct), clock.GetUtcNow() + DownloadCheckInterval)),
        };
    }

    /// <summary>Asks once more before it fails, but soon: usually someone removed the torrent in qBittorrent.</summary>
    private async Task<Step> TorrentMissingAsync(MovieRequest request) => request.Problems == 0
        ? new Step(request with { Problems = 1, NextStepAt = clock.GetUtcNow() + DownloadCheckInterval })
        : await FailAsync(request with { TorrentHash = null }, FailureReason.TorrentMissing, null);

    /// <summary>Brings the movie into the library as soon as enough of it is there to start watching.</summary>
    private async Task<MovieRequest> PrepareWatchingAsync(MovieRequest request, TorrentStatus torrent, CancellationToken ct)
    {
        if (request.IsWatchable) return request;
        if (request.VideoPath is not null)
        {
            var (isListed, looked) = await LookInLibraryAsync(request, ct);
            return looked with { IsWatchable = isListed };
        }

        if (!torrent.IsInOrder || settings.Get().WatchablePercent is not { } percent) return request;
        try
        {
            var content = TorrentContent.Read(await qBittorrent.GetFilesAsync(torrent, ct), request.VideoFile);
            if (!EarlyWatching.IsEnough(content.Video.Progress, percent, request.Movie) || libraryMonitor.CheckMovies().Status != LibraryCheckStatus.Ok)
                return request;
            request = await LinkAsync(request, content, ct);
        }
        catch (ImportException e)
        {
            // It is a failure only if it is still so once the download is complete.
            logger.LogDebug("Request {Id} cannot be watched early: {Reason}", request.Id, e.Message);
            return request;
        }
        await library.TellJellyfinAsync(request.VideoPath!);
        return request with { LibraryScanAt = clock.GetUtcNow() };
    }

    private async Task<Step> ImportAsync(MovieRequest request, CancellationToken ct)
    {
        if (libraryMonitor.CheckMovies().Status != LibraryCheckStatus.Ok) return Wait(request);

        var torrent = (await qBittorrent.GetAsync([request.TorrentHash!], ct)).SingleOrDefault();
        if (torrent is null) return await TorrentMissingAsync(request);
        var content = TorrentContent.Read(await qBittorrent.GetFilesAsync(torrent, ct), request.VideoFile);
        if (content.Video.Progress < 1)
            throw new ImportException(ImportFailure.ContentMissing, $"'{content.Video.Name}' was not downloaded, because it is deselected in qBittorrent.");

        request = await LinkAsync(request, content, ct);
        await jellyfin.ScanLibraryOfAsync(request.VideoPath!, ct);
        var now = clock.GetUtcNow();
        return new Step(Next(request with { LibraryScanAt = now }, now + LibraryCheckInterval));
    }

    private async Task<MovieRequest> LinkAsync(MovieRequest request, TorrentContent content, CancellationToken ct)
    {
        using var folder = await HoldFolderAsync(request.Movie.TmdbId, ct);
        var plan = await renamer.PlanAsync(request.Movie, ct);
        renamer.Apply(plan);
        request = request.Move(plan.Moves);
        var known = (await library.GetVersionsAsync(request.Movie, ct)).Select(v => v.Version.Path).ToList();
        // The torrent of someone else can have any name.
        var label = QualityResolver.LabelOf(ReleaseName.Parse(request.TorrentName!)) ?? QualityResolver.LabelOf(new DownloadName(content.Video.Path, config.DownloadsPath).Release);
        var imported = importer.Import(content, plan.Folder, label, known, isShared: plan.Obstacle is not null);
        return request with { VideoPath = imported.VideoPath, ContentPath = content.Video.Path };
    }

    private async Task<Step> CheckLibraryAsync(MovieRequest request, CancellationToken ct)
    {
        var (isListed, looked) = await LookInLibraryAsync(request, ct);
        var now = clock.GetUtcNow();
        // After both scans the movie is in its folder all the same, so Jellyfin will find it one day.
        if (!isListed) return looked.FullScanAt + ScanTimeout <= now ? Ready(looked with { Replaces = null }) : new Step(Next(looked, now + LibraryCheckInterval));
        if (looked.Replaces is not { } old) return Ready(looked);

        using var folder = await HoldFolderAsync(looked.Movie.TmdbId, ct);
        // Something else can be at one of the paths by now, and that stays.
        var videos = old.Videos.Where((video, index) => video != looked.VideoPath
            && (old.Contents is null || LibraryFolder.ContentOf(libraries.Movies.Current(video)) == old.Contents[index]));
        await library.ReplaceAsync(videos.ToList(), ct);
        return new Step(looked with { Status = RequestStatus.Ready, NextStepAt = old.Torrents.Count > 0 ? now : null });
    }

    /// <summary>Deletes the torrents of the replaced versions, each when it has seeded for long enough.</summary>
    private async Task<MovieRequest> CleanUpAsync(MovieRequest request, IReadOnlyList<string> hashes, CancellationToken ct)
    {
        List<string> left = [];
        try
        {
            foreach (var torrent in await qBittorrent.GetAsync(hashes, ct))
            {
                var isNeeded = requests.GetActive().Any(r => r.TorrentHash == torrent.Hash)
                    || seasons.GetActive().Any(r => r.Downloads.Any(d => d.Hash == torrent.Hash));
                if (isNeeded || !await replacedTorrents.TryDeleteAsync(torrent, libraries.Movies, ct)) left.Add(torrent.Hash);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The movie is there all the same.
            logger.LogWarning("Request {Id}: the old torrents could not be looked at: {Reason}", request.Id, e.Message);
            left = [.. hashes];
        }
        return request with { Replaces = request.Replaces! with { Torrents = left }, NextStepAt = left.Count > 0 ? clock.GetUtcNow() + SeedingCheckInterval : null };
    }

    /// <summary>Whether Jellyfin lists the video that was linked. Has it scan everything when the first scan did not find it.</summary>
    private async Task<(bool IsListed, MovieRequest Request)> LookInLibraryAsync(MovieRequest request, CancellationToken ct)
    {
        // Not by the movie's IDs alone, because Jellyfin can have another version of it.
        if ((await jellyfin.GetLibraryAsync(ct)).Paths.Contains(request.VideoPath!)
            || (await library.GetVersionsAsync(request.Movie, ct)).Any(v => v.Version.Path == request.VideoPath))
        {
            return (true, request);
        }

        var now = clock.GetUtcNow();
        if (request.FullScanAt is not null || now < request.LibraryScanAt + ScanTimeout) return (false, request);
        await jellyfin.ScanEverythingAsync(ct);
        return (false, request with { FullScanAt = now });
    }

    /// <summary>No request changes this movie's folder until the result is disposed.</summary>
    public Task<IDisposable> HoldFolderAsync(int tmdbId, CancellationToken ct) => folders.EnterAsync(tmdbId, ct);

    private async Task UnlinkAsync(MovieRequest request)
    {
        using var folder = await HoldFolderAsync(request.Movie.TmdbId, CancellationToken.None);
        if (request is { VideoPath: { } video, ContentPath: { } target }) await library.UnlinkAsync(video, target);
    }

    /// <summary>For a step that went well.</summary>
    private static MovieRequest Next(MovieRequest request, DateTimeOffset at) => request with { Problems = 0, NextStepAt = at };

    private static Step Ready(MovieRequest request) => new(request with { Status = RequestStatus.Ready, NextStepAt = null });

    /// <summary>For something that is not the request's fault.</summary>
    private Step Wait(MovieRequest request) => new(request with { NextStepAt = clock.GetUtcNow() + ProblemInterval });

    /// <summary>Tries again, and fails when the problem does not go away.</summary>
    private async Task<Step> ProblemAsync(MovieRequest request, FailureReason reason, string? detail) => request.Problems + 1 < MaxProblems
        ? new Step(request with { Problems = request.Problems + 1, NextStepAt = clock.GetUtcNow() + ProblemInterval })
        : await FailAsync(request, reason, detail);

    private async Task<Step> FailAsync(MovieRequest request, FailureReason reason, string? detail)
    {
        // Half a movie must not stay in the library, and a complete one may.
        if (request.Status == RequestStatus.Downloading)
        {
            await UnlinkAsync(request);
            request = request with { VideoPath = null, ContentPath = null, IsWatchable = false };
        }
        return new Step(
            request with { Status = RequestStatus.Failed, NextStepAt = null, Failure = reason, FailureDetail = detail },
            new RequestAlert(alertText.Failed(request, reason), [RequestStatus.Failed]));
    }

    /// <summary>With up to 10 % extra, so that requests made together drift apart.</summary>
    private DateTimeOffset NextRetry() =>
        clock.GetUtcNow() + TimeSpan.FromHours(settings.Get().RetryHours) * (1 + Random.Shared.NextDouble() / 10);
}
