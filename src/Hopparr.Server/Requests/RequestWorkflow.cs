using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Hopparr.Server.Alerts;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Requests;

/// <summary>
/// The state machine of a request. Each step does one thing and returns the request as it is afterwards; saving that
/// is the only way a request moves on, so after a restart it continues with the step it was at.
/// </summary>
public sealed class RequestWorkflow(
    RequestStore requests,
    SettingsStore settings,
    ReleaseSearch search,
    SiteMonitor site,
    QBittorrentClient qBittorrent,
    JellyfinClient jellyfin,
    MovieImporter importer,
    LibraryMonitor library,
    AlertText alertText,
    AppConfig config,
    TimeProvider clock,
    ILogger<RequestWorkflow> logger)
{
    private const int MaxProblems = 5;
    private static readonly TimeSpan DownloadCheckInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LibraryCheckInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ProblemInterval = TimeSpan.FromMinutes(1);

    /// <summary>For each of the two scans: first of the movie library, then of everything.</summary>
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<Guid, bool> running = [];

    /// <summary>Continues every due request with one of these statuses, one after the other.</summary>
    public async Task RunDueAsync(RequestStatus[] statuses, CancellationToken ct)
    {
        foreach (var request in requests.GetDue(clock.GetUtcNow()).Where(r => statuses.Contains(r.Status)))
            await RunAsync(request.Id, ct);
    }

    /// <summary>Takes all steps of one request that are due now. Does nothing when that is already going on.</summary>
    public async Task RunAsync(Guid id, CancellationToken ct)
    {
        if (!running.TryAdd(id, true)) return;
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
        finally
        {
            running.TryRemove(id, out _);
        }
    }

    private sealed record Step(MovieRequest Request, string? Alert = null);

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
                { Status: RequestStatus.Importing } => await CheckLibraryAsync(request, request.FullScanAt ?? request.LibraryScanAt.Value, ct),
                _ => throw new UnreachableException($"a request that is {request.Status} has no next step"),
            };
        }
        catch (SiteLayoutException e)
        {
            logger.LogWarning(e, "Request {Id}: the site has changed", request.Id);
            return new Step(request with { NextStepAt = NextRetry() });
        }
        catch (Exception e) when (IsTemporary(e) && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Request {Id} waits while {Status}: {Reason}", request.Id, request.Status, e.Message);
            return Wait(request);
        }
        catch (ImportException e)
        {
            return Fail(request with { ImportFailure = e.Reason }, FailureReason.ImportFailed, e.Message);
        }
        catch (QBittorrentRejectedException e)
        {
            return Problem(request, FailureReason.QBittorrentRefused, e.Message);
        }
        catch (Exception e) when (e is not (SiteLoginRequiredException or OperationCanceledException))
        {
            logger.LogError(e, "Request {Id}: unexpected error while {Status}", request.Id, request.Status);
            return Problem(request, FailureReason.Unexpected, e.Message);
        }
    }

    private async Task<Step> SearchAsync(MovieRequest request, CancellationToken ct)
    {
        // It may have been added in another way since the request was made.
        if ((await jellyfin.GetLibraryAsync(ct)).Contains(request.Movie)) return Ready(request);

        var ranking = await search.RunAsync(request.Movie, ct);
        if (ranking.Accepted.FirstOrDefault()?.Torrent is { } torrent)
            return new Step(request.Download(torrent.Id, torrent.Name, clock.GetUtcNow()));

        return new Step(
            Next(request with { Status = RequestStatus.NotFound }, NextRetry()),
            request.Status == RequestStatus.Searching ? alertText.NotFound(request, ranking.Rejected.Count) : null);
    }

    private async Task<Step> AddTorrentAsync(MovieRequest request, CancellationToken ct)
    {
        var file = await site.UseAsync(s => s.DownloadTorrentAsync(request.TorrentId!, ct));
        var hash = await qBittorrent.AddAsync(file, config.DownloadsPath, ct);
        return new Step(Next(request with { TorrentHash = hash }, clock.GetUtcNow() + DownloadCheckInterval));
    }

    private async Task<Step> CheckDownloadAsync(MovieRequest request, string hash, CancellationToken ct)
    {
        var torrent = (await qBittorrent.GetAsync([hash], ct)).SingleOrDefault();
        return torrent?.State switch
        {
            null => Problem(request, FailureReason.TorrentMissing, null),
            TorrentState.Error or TorrentState.MissingFiles =>
                Problem(request, FailureReason.TorrentBroken, torrent.State.ToString()),
            TorrentState.Complete => new Step(Next(
                request with { Status = RequestStatus.Importing, ContentPath = torrent.ContentPath }, clock.GetUtcNow())),
            _ => new Step(Next(request, clock.GetUtcNow() + DownloadCheckInterval)),
        };
    }

    private async Task<Step> ImportAsync(MovieRequest request, CancellationToken ct)
    {
        if (library.Check().Status != LibraryCheckStatus.Ok) return Wait(request);

        var movie = request.Movie;
        var libraryMovie = new LibraryMovie(movie.EnglishTitle, movie.Year, movie.ImdbId, movie.TmdbId);
        var imported = request.Replaces is null
            ? importer.Import(request.ContentPath!, libraryMovie)
            : importer.Replace(request.ContentPath!, libraryMovie, request.Replaces);
        await jellyfin.ScanLibraryOfAsync(imported.VideoPath, ct);
        var now = clock.GetUtcNow();
        return new Step(Next(request with { VideoPath = imported.VideoPath, LibraryScanAt = now }, now + LibraryCheckInterval));
    }

    private async Task<Step> CheckLibraryAsync(MovieRequest request, DateTimeOffset lastScanAt, CancellationToken ct)
    {
        // Not by the movie's IDs, which Jellyfin also lists for a video that is being replaced.
        if (request.VideoPath is { } path && (await jellyfin.GetLibraryAsync(ct)).Paths.Contains(path)) return Ready(request);

        var now = clock.GetUtcNow();
        if (now < lastScanAt + ScanTimeout) return new Step(Next(request, now + LibraryCheckInterval));
        // The movie is in its folder, so Jellyfin will find it one day.
        if (request.FullScanAt is not null) return Ready(request);

        await jellyfin.ScanEverythingAsync(ct);
        return new Step(Next(request with { FullScanAt = now }, now + LibraryCheckInterval));
    }

    /// <summary>For a step that went well.</summary>
    private static MovieRequest Next(MovieRequest request, DateTimeOffset at) => request with { Problems = 0, NextStepAt = at };

    private static Step Ready(MovieRequest request) => new(request with { Status = RequestStatus.Ready, NextStepAt = null });

    /// <summary>For something that is not the request's fault.</summary>
    private Step Wait(MovieRequest request) => new(request with { NextStepAt = clock.GetUtcNow() + ProblemInterval });

    /// <summary>Tries again, and fails when the problem does not go away.</summary>
    private Step Problem(MovieRequest request, FailureReason reason, string? detail) => request.Problems + 1 < MaxProblems
        ? new Step(request with { Problems = request.Problems + 1, NextStepAt = clock.GetUtcNow() + ProblemInterval })
        : Fail(request, reason, detail);

    private Step Fail(MovieRequest request, FailureReason reason, string? detail) => new(
        request with { Status = RequestStatus.Failed, NextStepAt = null, Failure = reason, FailureDetail = detail },
        alertText.Failed(request, reason));

    /// <summary>With up to 10 % extra, so that requests made together drift apart.</summary>
    private DateTimeOffset NextRetry() =>
        clock.GetUtcNow() + TimeSpan.FromHours(settings.Get().RetryHours) * (1 + Random.Shared.NextDouble() / 10);

    /// <summary>The service did not answer, or is overloaded or restarting.</summary>
    private static bool IsTemporary(Exception e) => e
        is QBittorrentUnreachableException
        or TaskCanceledException
        or HttpRequestException { StatusCode: null or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError };
}
