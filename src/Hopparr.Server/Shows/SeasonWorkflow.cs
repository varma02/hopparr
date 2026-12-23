using System.Collections.Concurrent;
using Hopparr.Server.Alerts;
using Hopparr.Server.Api;
using Hopparr.Server.Library;
using Hopparr.Server.Releases;
using Hopparr.Server.Requests;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Shows;

/// <summary>
/// Follows the requests for seasons. The episodes of a season come side by side, so there is no line of states as for movies: each
/// step compares what has aired with what is there and does what is missing. A step can be repeated, so after a restart it goes on
/// with what is saved.
/// </summary>
public sealed class SeasonWorkflow(
    SeasonStore store,
    SettingsStore settings,
    TvdbClient tvdb,
    SeriesLibrary library,
    SeriesReleaseSearch search,
    SeasonDownloads downloads,
    SeasonTorrents torrents,
    AlertText alertText,
    TimeProvider clock,
    ILogger<SeasonWorkflow> logger)
{
    private const int MaxProblems = 5;
    private static readonly TimeSpan ProblemInterval = TimeSpan.FromMinutes(1);

    /// <summary>For a season that is complete already.</summary>
    private static readonly TimeSpan ReadyProblemInterval = TimeSpan.FromHours(1);

    /// <summary>
    /// One per series, by TVDB ID. Its holder is the only one that works on the series' requests, because they can share torrents.
    /// </summary>
    private readonly ConcurrentDictionary<int, SemaphoreSlim> gates = [];

    private sealed record Step(SeasonRequest Request, SeasonAlert? Alert = null);

    /// <summary>
    /// Continues every due request, one after the other. A series that is being worked on is left out, so that a slow search does not
    /// hold up the downloads of the others.
    /// </summary>
    /// <param name="searches">Whether to search as well, or to look after the downloads only.</param>
    public async Task RunDueAsync(bool searches, CancellationToken ct)
    {
        foreach (var request in store.GetDue(clock.GetUtcNow(), searches))
        {
            var gate = GateOf(request);
            if (!gate.Wait(0, ct)) continue;
            try
            {
                await RunAsync(request.Id, searches, ct);
            }
            finally
            {
                gate.Release();
            }
        }
    }

    /// <summary>Takes all steps of some requests of a series that are due now, one request after the other.</summary>
    public async Task RunAsync(IReadOnlyList<SeasonRequest> requests, CancellationToken ct)
    {
        foreach (var request in requests)
        {
            var gate = GateOf(request);
            await gate.WaitAsync(ct);
            try
            {
                await RunAsync(request.Id, searches: true, ct);
            }
            finally
            {
                gate.Release();
            }
        }
    }

    private async Task RunAsync(Guid id, bool searches, CancellationToken ct)
    {
        try
        {
            while (store.Find(id) is { } request)
            {
                var now = clock.GetUtcNow();
                var step = request.NextStepAt <= now ? await TakeStepAsync(request, UpdateAsync, ct)
                    : searches && request.NextSearchAt <= now ? await TakeStepAsync(request, SearchAsync, ct)
                    : null;
                if (step is null) return;
                // A step that lost against a change by an admin is dropped, and the loop goes on from that change.
                store.TrySave(step.Request, step.Alert);
            }
        }
        catch (SiteLoginRequiredException)
        {
            // The search stays due, so it continues once an admin has logged in.
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Hopparr is stopping. The request continues after the restart.
        }
    }

    /// <summary>Ends what is downloading for a request, and the wait for its next episodes. What is in the library stays.</summary>
    /// <param name="deleteFiles">See <see cref="StopDownload"/>.</param>
    public async Task StopAsync(SeasonRequest request, bool deleteFiles, CancellationToken ct)
    {
        // Waits until no step is running, because that could still add a torrent or a link for the old state.
        var gate = GateOf(request);
        await gate.WaitAsync(ct);
        try
        {
            if (store.Find(request.Id) is not { Status: SeasonStatus.Downloading or SeasonStatus.Airing } current)
                throw new ApiException(ErrorCode.WrongStatus);
            if (!store.TrySave(await downloads.StopAsync(current, deleteFiles, ct))) throw new ApiException(ErrorCode.WrongStatus);
        }
        finally
        {
            gate.Release();
        }
    }

    private SemaphoreSlim GateOf(SeasonRequest request) => gates.GetOrAdd(request.Series.TvdbId, _ => new SemaphoreSlim(1));

    private async Task<Step> TakeStepAsync(
        SeasonRequest request, Func<SeasonRequest, CancellationToken, Task<Step>> take, CancellationToken ct)
    {
        try
        {
            return await take(request, ct);
        }
        catch (SiteLayoutException e)
        {
            logger.LogWarning(e, "Season request {Id}: the site has changed", request.Id);
            return new Step(request with { NextSearchAt = clock.GetUtcNow() + TimeSpan.FromHours(settings.Get().RetryHours) });
        }
        catch (Exception e) when (RequestWorkflow.IsTemporary(e) && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Season request {Id} waits: {Reason}", request.Id, e.Message);
            return new Step(Postpone(request, ProblemInterval));
        }
        catch (Exception e) when (e is not (SiteLoginRequiredException or OperationCanceledException))
        {
            logger.LogError(e, "Season request {Id}: unexpected error", request.Id);
            return await SolveAsync(request, new SeasonProblem("", FailureReason.Unexpected, e.Message));
        }
    }

    /// <summary>Moves the downloads on, and finds out what the season needs next.</summary>
    private async Task<Step> UpdateAsync(SeasonRequest request, CancellationToken ct)
    {
        var (details, episodes) = await LoadAsync(request, ct);
        var progress = Look();
        var advanced = await downloads.AdvanceAsync(request, details, progress, ct);
        request = await downloads.ScanAsync(advanced.Request, progress, ct);
        if (advanced.Problem is { } problem) return await SolveAsync(request, problem);

        var step = Finish(request with { Problems = 0 }, Look());
        return advanced.IsWaiting ? step with { Request = step.Request with { NextStepAt = clock.GetUtcNow() + ProblemInterval } } : step;

        SeasonProgress Look() => new(details, request.Season, request, episodes, clock.GetUtcNow());
    }

    /// <summary>Looks for what is missing, or else for a pack to replace single episodes.</summary>
    private async Task<Step> SearchAsync(SeasonRequest request, CancellationToken ct)
    {
        var (details, episodes) = await LoadAsync(request, ct);
        var progress = Look();
        var found = request.IsActive && progress.Wanted.Count > 0 ? await FindMissingAsync(request, details, progress, ct)
            : progress.Replaceable.Count > 0 ? await FindPackAsync(request, details, progress, ct)
            : [];

        request = found.Aggregate(request, (r, download) => r.With(download)) with { SearchedAt = clock.GetUtcNow() };
        var step = Finish(request, Look());
        return found.Count > 0 ? step with { Request = step.Request with { NextStepAt = clock.GetUtcNow() } } : step;

        SeasonProgress Look() => new(details, request.Season, request, episodes, clock.GetUtcNow());
    }

    private async Task<(SeriesDetails Details, IReadOnlyList<LibraryEpisode> Library)> LoadAsync(SeasonRequest request, CancellationToken ct)
    {
        var details = await tvdb.GetSeriesAsync(request.Series.TvdbId, ct)
            ?? throw new InvalidOperationException($"TVDB does not know series {request.Series.TvdbId} any more");
        return (details, await library.GetEpisodesAsync(request.Series, ct));
    }

    private async Task<IReadOnlyList<SeasonTorrent>> FindMissingAsync(
        SeasonRequest request, SeriesDetails details, SeasonProgress progress, CancellationToken ct)
    {
        var wanted = progress.Wanted.Select(e => e.Number).ToHashSet();
        if (await torrents.FindOwnAsync(request, wanted, worstTier: null, ct) is { } own) return [own];

        var pick = await search.FindBestAsync(request.Series, NeedOf(request, details, progress, wanted, worstTier: null), ct);
        if (pick.Pack is { } pack) return [Use(pack, wanted.Concat(ReplaceableBy(pack, progress)))];
        return pick.Episodes.Select(e => Use(e, e.Coverage.Episodes.Intersect(wanted))).ToList();
    }

    private async Task<IReadOnlyList<SeasonTorrent>> FindPackAsync(
        SeasonRequest request, SeriesDetails details, SeasonProgress progress, CancellationToken ct)
    {
        var worstTier = progress.Replaceable.Max(r => r.LanguageTier);
        if (await torrents.FindOwnAsync(request, progress.Replaceable.Select(r => r.Episode).ToHashSet(), worstTier, ct) is { } own)
            return [own with { Episodes = progress.Replaceable.Where(r => r.LanguageTier >= own.LanguageTier).Select(r => r.Episode).ToList() }];

        var pack = await search.FindPackAsync(request.Series, NeedOf(request, details, progress, new HashSet<int>(), worstTier), ct);
        return pack is null ? [] : [Use(pack, ReplaceableBy(pack, progress))];
    }

    /// <summary>No episode gets a worse language than it has.</summary>
    private static IEnumerable<int> ReplaceableBy(PickedRelease pack, SeasonProgress progress) =>
        progress.Replaceable.Where(r => r.LanguageTier >= pack.LanguageTier).Select(r => r.Episode);

    private static SeasonTorrent Use(PickedRelease release, IEnumerable<int> episodes) =>
        new(release.TorrentId, release.Name, release.Coverage.IsPack, episodes.Distinct().Order().ToList()) { LanguageTier = release.LanguageTier };

    private SeasonNeed NeedOf(SeasonRequest request, SeriesDetails details, SeasonProgress progress, IReadOnlySet<int> missing, int? worstTier) => new(
        request.Season, missing, progress.IsOver, details.EpisodeCounts(clock.GetUtcNow()), worstTier, request.RejectedTorrents);

    private Step Finish(SeasonRequest request, SeasonProgress progress)
    {
        var (now, current) = (clock.GetUtcNow(), settings.Get());
        var next = SeasonSchedule.Plan(request, progress, current, now);
        // More episodes were announced, but someone has requested the season again: then that request follows them.
        if (!request.IsActive && next.IsActive && store.GetBySeries(request.Series.TvdbId).Any(r => r.IsActive && r.Season == request.Season))
            next = next with { Status = request.Status, NextSearchAt = null };

        var overdue = SeasonSchedule.Overdue(next, progress, current.MissingEpisodeDays, now);
        if (overdue.Count == 0) return new Step(next);
        var text = overdue.Count == progress.Aired.Count ? alertText.NotFound(next) : alertText.Missing(next, overdue);
        return new Step(
            next with { AlertedEpisodes = [.. next.AlertedEpisodes, .. overdue] },
            new SeasonAlert($"{next.Id}/{string.Join(',', overdue)}", SeasonStatus.NotFound, text));
    }

    /// <summary>For something that is not the request's fault.</summary>
    private SeasonRequest Postpone(SeasonRequest request, TimeSpan time)
    {
        var now = clock.GetUtcNow();
        return request with
        {
            NextStepAt = request.NextStepAt <= now ? now + time : request.NextStepAt,
            NextSearchAt = request.NextSearchAt <= now ? now + time : request.NextSearchAt,
        };
    }

    /// <summary>Tries again, and fails when the problem does not go away.</summary>
    private async Task<Step> SolveAsync(SeasonRequest request, SeasonProblem problem)
    {
        // Usually someone removed the torrent in qBittorrent, so it is asked once more, but soon.
        var isMissing = problem.Reason == FailureReason.TorrentMissing;
        if (!problem.IsFinal && request.Problems + 1 < (isMissing ? 2 : MaxProblems))
        {
            request = Postpone(request with { Problems = request.Problems + 1 }, ProblemInterval);
            return new Step(isMissing ? request with { NextStepAt = clock.GetUtcNow() + SeasonSchedule.DownloadCheckInterval } : request);
        }

        if (request.Status == SeasonStatus.Ready)
        {
            // Only the pack that was to replace the episodes has failed, if anything. They stay as they are.
            var pack = request.Find(problem.Key);
            return new Step(Postpone(request.Change(problem.Key, d => d.Finished) with
            {
                Problems = 0,
                RejectedTorrents = pack?.TorrentId is { } id ? [.. request.RejectedTorrents, id] : request.RejectedTorrents,
            }, ReadyProblemInterval));
        }

        request = await downloads.GiveUpAsync(request, problem.Key) with
        {
            Status = SeasonStatus.Failed, NextStepAt = null, NextSearchAt = null, Problems = 0,
            Failure = problem.Reason, ImportFailure = problem.ImportFailure, FailureDetail = problem.Detail,
        };
        return new Step(request, new SeasonAlert(request.Id, request.Status, alertText.Failed(request, problem.Reason)));
    }
}
