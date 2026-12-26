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
    EpisodeOrders orders,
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

    /// <summary>By TVDB ID. Its holder is the only one that works on the series' requests, because they can share torrents.</summary>
    private readonly KeyedLock<int> gates = new();

    private sealed record Step(SeasonRequest Request, RequestAlert? Alert = null);

    /// <summary>
    /// Continues every due request, one after the other. A series that is being worked on is left out, so that a slow search does not
    /// hold up the downloads of the others.
    /// </summary>
    /// <param name="searches">Whether to search as well, or to look after the downloads only.</param>
    public async Task RunDueAsync(bool searches, CancellationToken ct)
    {
        foreach (var request in store.GetDue(clock.GetUtcNow(), searches))
        {
            ct.ThrowIfCancellationRequested();
            using var gate = gates.TryEnter(request.Series.TvdbId);
            if (gate is not null) await RunAsync(request.Id, searches, ct);
        }
    }

    /// <summary>Takes all steps of one request that are due now, once nobody else works on the series.</summary>
    public async Task RunAsync(SeasonRequest request, CancellationToken ct)
    {
        using var gate = await gates.EnterAsync(request.Series.TvdbId, ct);
        await RunAsync(request.Id, searches: true, ct);
    }

    /// <summary>No request for this series takes a step until the result is disposed.</summary>
    public Task<IDisposable> HoldAsync(int tvdbId, CancellationToken ct) => gates.EnterAsync(tvdbId, ct);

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

    /// <summary>
    /// Has the requests of a series search again now, because an admin has changed what the names on the site mean. What seemed to lack
    /// episodes may have others.
    /// </summary>
    public async Task SearchAgainAsync(int tvdbId, CancellationToken ct)
    {
        using var gate = await gates.EnterAsync(tvdbId, ct);
        foreach (var request in store.GetBySeries(tvdbId).Where(r => r.NextSearchAt is not null))
            store.TrySave(request with { RejectedTorrents = [], SearchedAt = null, NextSearchAt = clock.GetUtcNow() });
    }

    /// <summary>Ends what is downloading for a request, and the wait for its next episodes. What is in the library stays.</summary>
    /// <param name="deleteFiles">See <see cref="StopDownload"/>.</param>
    public async Task StopAsync(SeasonRequest request, bool deleteFiles, CancellationToken ct)
    {
        // Waits until no step is running, because that could still add a torrent or a link for the old state.
        using var gate = await gates.EnterAsync(request.Series.TvdbId, ct);
        if (store.Find(request.Id) is not { Status: RequestStatus.Downloading or RequestStatus.Airing } current)
            throw new ApiException(ErrorCode.WrongStatus);
        if (!store.TrySave(await downloads.StopAsync(current, deleteFiles, ct))) throw new ApiException(ErrorCode.WrongStatus);
    }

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
        catch (Exception e) when (ServiceFailure.IsTemporary(e, ct))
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
        var found = request.IsActive && progress.Wanted.Count > 0 ? await FindMissingAsync(request, details, progress, progress.Wanted.Select(e => e.Number).ToHashSet(), ct)
            : progress.Replaceable.Count > 0 ? await FindPacksAsync(request, details, progress, ct)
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
        SeasonRequest request, SeriesDetails details, SeasonProgress progress, IReadOnlySet<int> wanted, CancellationToken ct, bool prefersEpisodes = false)
    {
        if (await torrents.FindOwnAsync(request, wanted, worstTier: null, await OrderOfAsync(details, ct), ct) is { } own) return [own];
        return Share(await search.FindBestAsync(details, NeedOf(request, details, progress, wanted, worstTier: null), prefersEpisodes, ct), wanted, progress);
    }

    private async Task<EpisodeOrder?> OrderOfAsync(SeriesDetails details, CancellationToken ct)
    {
        await search.LookOnceAsync(details, ct);
        return await orders.GetAsync(details, ct);
    }

    /// <summary>Gives each episode to the first release that has it: the wanted ones, and those that a pack should replace.</summary>
    private static IReadOnlyList<SeasonTorrent> Share(IReadOnlyList<PickedRelease> releases, IReadOnlySet<int> wanted, SeasonProgress progress)
    {
        var given = new HashSet<int>();
        var downloads = new List<SeasonTorrent>();
        foreach (var release in releases)
        {
            var episodes = wanted.Concat(release.Coverage.IsPack ? ReplaceableBy(release, progress) : [])
                .Where(e => release.Coverage.Has(e) && given.Add(e))
                .Order()
                .ToList();
            if (episodes.Count == 0) continue;
            downloads.Add(new SeasonRelease(release.TorrentId, release.Name, release.Coverage.IsPack, episodes)
            {
                LanguageTier = release.LanguageTier, Order = release.Order,
            });
        }
        return downloads;
    }

    /// <summary>
    /// Searches once for what the library lacks of a season, and downloads what there is. When some of the season is there, single
    /// episodes come before a pack.
    /// </summary>
    /// <param name="request">A new one. It is only saved when there is something to download.</param>
    /// <param name="only">The episodes that are wanted; null for all that have aired.</param>
    /// <returns>The season's request, which can be one that it has already, and whether nothing is left to find.</returns>
    public async Task<(SeasonRequest? Request, bool IsAll)> DownloadMissingAsync(SeasonRequest request, IReadOnlySet<int>? only, CancellationToken ct)
    {
        using var gate = await gates.EnterAsync(request.Series.TvdbId, ct);
        if (store.GetBySeries(request.Series.TvdbId).FirstOrDefault(r => r.IsActive && r.Season == request.Season) is { } active) return (active, true);

        var (details, episodes) = await LoadAsync(request, ct);
        var progress = new SeasonProgress(details, request.Season, request, episodes, clock.GetUtcNow());
        var wanted = progress.Wanted.Select(e => e.Number).Where(number => only?.Contains(number) != false).ToHashSet();
        if (wanted.Count == 0) return (null, true);
        var found = await FindMissingAsync(request, details, progress, wanted, ct, prefersEpisodes: only is not null);
        if (found.Count == 0) return (null, false);

        var now = clock.GetUtcNow();
        request = found.Aggregate(request, (r, download) => r.With(download)) with { Status = RequestStatus.Downloading, IsOneTime = true, SearchedAt = now, NextStepAt = now };
        if (!store.TryAdd(request)) return (null, false);
        await RunAsync(request.Id, searches: false, ct);
        return (request, wanted.IsSubsetOf(found.SelectMany(d => d.Episodes)));
    }

    private async Task<IReadOnlyList<SeasonTorrent>> FindPacksAsync(
        SeasonRequest request, SeriesDetails details, SeasonProgress progress, CancellationToken ct)
    {
        var worstTier = progress.Replaceable.Max(r => r.LanguageTier);
        var episodes = progress.Replaceable.Select(r => r.Episode).ToHashSet();
        if (await torrents.FindOwnAsync(request, episodes, worstTier, await OrderOfAsync(details, ct), ct) is { } own)
            return [own with { Episodes = progress.Replaceable.Where(r => r.LanguageTier >= own.LanguageTier).Select(r => r.Episode).ToList() }];

        return Share(await search.FindPacksAsync(details, NeedOf(request, details, progress, episodes, worstTier), ct), new HashSet<int>(), progress);
    }

    /// <summary>No episode gets a worse language than it has.</summary>
    private static IEnumerable<int> ReplaceableBy(PickedRelease pack, SeasonProgress progress) =>
        progress.Replaceable.Where(r => r.LanguageTier >= pack.LanguageTier).Select(r => r.Episode);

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
        // They are still missing while the season downloads other ones.
        return new Step(
            next with { AlertedEpisodes = [.. next.AlertedEpisodes, .. overdue] },
            new RequestAlert(text, [RequestStatus.NotFound, RequestStatus.Downloading], overdue));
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

        if (request.Status == RequestStatus.Ready)
        {
            // Only the pack that was to replace the episodes has failed, if anything. They stay as they are.
            return new Step(Postpone(request.Change(problem.Key, d => d.Finished) with
            {
                Problems = 0,
                RejectedTorrents = request.Find(problem.Key) is SeasonRelease pack ? [.. request.RejectedTorrents, pack.TorrentId] : request.RejectedTorrents,
            }, ReadyProblemInterval));
        }

        request = await downloads.GiveUpAsync(request, problem.Key) with
        {
            Status = RequestStatus.Failed, NextStepAt = null, NextSearchAt = null, Problems = 0,
            Failure = problem.Reason, ImportFailure = problem.ImportFailure, FailureDetail = problem.Detail,
        };
        return new Step(request, new RequestAlert(alertText.Failed(request, problem.Reason), [request.Status]));
    }
}
