using Hopparr.Server.Api;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Scan;

/// <summary>
/// Solves problems that the scan found when an admin asks for it. The reports are the queue: folders come first, because that is quick,
/// and the site is asked for one movie or series after the other.
/// </summary>
public sealed class ProblemFixer(
    ReportStore reports,
    MovieStore movieRequests,
    SeasonStore seasonRequests,
    TvdbClient tvdb,
    JellyfinClient jellyfin,
    LibraryService movies,
    SeriesLibrary series,
    LibraryRenamer renamer,
    RequestWorkflow movieWorkflow,
    SeasonWorkflow seasonWorkflow,
    RequestService movieService,
    SeasonService seasonService,
    MovieCheck movieCheck,
    SeriesCheck seriesCheck,
    LibraryScan scan,
    IHostApplicationLifetime lifetime,
    TimeProvider clock,
    ILogger<ProblemFixer> logger)
{
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(5);

    /// <summary>For Jellyfin to notice what was done, and to look into a new file.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);

    private readonly SemaphoreSlim running = new(1);

    /// <summary>See <see cref="FixProblems"/>.</summary>
    public async Task<IReadOnlyList<AdminReportView>> StartAsync(FixProblems wanted, Caller caller, CancellationToken ct)
    {
        var chosen = wanted.Reports.Distinct().Select(Get).ToList();
        if (chosen.Count == 0 || !chosen.TrueForAll(CanFix)) throw new ApiException(ErrorCode.InvalidInput);
        var admin = new Requester(caller.UserId, await jellyfin.GetUserNameAsync(caller.UserId, ct));
        foreach (var report in chosen.Where(r => r.Fix is not (FixStatus.Waiting or FixStatus.Running)))
            reports.SaveFix(report.Report.Id, new ProblemFix(FixStatus.Waiting, admin, wanted.OldVersions));

        await Task.WhenAny(RunNowAsync(), Task.Delay(AnswerWithin, clock, ct));
        return chosen.ConvertAll(r => Get(r.Report.Id));

        async Task RunNowAsync()
        {
            try
            {
                await RunDueAsync(lifetime.ApplicationStopping);
            }
            catch (Exception e)
            {
                // The background worker goes on with it.
                logger.LogWarning("Fixing problems waits: {Reason}", e.Message);
            }
        }
    }

    /// <summary>See <see cref="FixPreview"/>.</summary>
    public async Task<FixPreview> PreviewAsync(Guid id, CancellationToken ct)
    {
        var report = Get(id);
        if (!CanFix(report)) throw new ApiException(ErrorCode.InvalidInput);
        var item = report.Report.Item;
        if (report.Report.Problem == ReportProblem.Folder)
        {
            var plan = item.TmdbId is { } tmdbId ? await renamer.PlanAsync(await GetMovieAsync(tmdbId, ct), ct) : await renamer.PlanAsync(await GetSeriesAsync(item.TvdbId!.Value, ct), ct);
            return new FixPreview(plan.Moves.Select(m => new FileMove(m.Key, m.Value)).OrderBy(m => m.From, StringComparer.Ordinal).ToList(), [], []);
        }
        if (report.Report.Problem != ReportProblem.Quality) return new FixPreview([], [], []);

        var versions = (await movies.GetVersionsAsync(await GetMovieAsync(item.TmdbId!.Value, ct), ct)).Select(v => v.Version).ToList();
        return new FixPreview(
            [],
            versions.Where(v => v.Kind == LibraryFileKind.RealFile).Select(v => v.Path).ToList(),
            versions.Where(v => !LibraryFiles.IsChangeable(v.Kind) && v.Kind != LibraryFileKind.Missing).Select(v => v.Path).ToList());
    }

    private static bool CanFix(AdminReportView report) => (report.Report.Problem, report.Report.Item, report.Finding) switch
    {
        (_, _, null) => false,
        (ReportProblem.Folder, { TmdbId: not null } or { TvdbId: not null }, { Folder: not null }) => true,
        (ReportProblem.Quality or ReportProblem.NoMedia, { TmdbId: not null }, _) => true,
        (ReportProblem.MissingEpisodes or ReportProblem.MissingSeasons, { TvdbId: not null }, _) => true,
        _ => false,
    };

    /// <summary>Does what can be done now. Nothing while a scan runs, because that would report what is being changed.</summary>
    public async Task RunDueAsync(CancellationToken ct)
    {
        if (!await running.WaitAsync(0, ct)) return;
        try
        {
            while (!scan.View.IsRunning)
            {
                var fixes = reports.GetFixes();
                var waiting = fixes.Where(f => f.Fix.Status == FixStatus.Waiting).ToLookup(f => f.Report.Report.Problem == ReportProblem.Folder);
                await FixFoldersAsync(waiting[true], ct);
                foreach (var (report, fix) in fixes.Where(f => f.Fix.Status == FixStatus.Running)) await TryAsync(report, fix, FinishAsync, ct);

                if (waiting[false].FirstOrDefault() is not { Report: { } next } download) return;
                await TryAsync(next, download.Fix, DownloadAsync, ct);
            }
        }
        catch (SiteLoginRequiredException)
        {
            // It goes on once an admin has logged in.
        }
        finally
        {
            running.Release();
        }
    }

    /// <summary>One that fails does not hold up the others. When a service is down, all of them wait.</summary>
    private async Task TryAsync(AdminReportView report, ProblemFix fix, Func<AdminReportView, ProblemFix, CancellationToken, Task> work, CancellationToken ct)
    {
        try
        {
            await work(report, fix, ct);
        }
        catch (Exception e) when (e is not (SiteLoginRequiredException or SiteLayoutException or OperationCanceledException) && !ServiceFailure.IsTemporary(e, ct))
        {
            logger.LogError(e, "'{Title}' could not be fixed", report.Report.Item.Title);
            reports.SaveFix(report.Report.Id, fix with { Status = FixStatus.Failed });
        }
    }

    private async Task FixFoldersAsync(IEnumerable<(AdminReportView Report, ProblemFix Fix)> fixes, CancellationToken ct)
    {
        var changed = new Dictionary<LibraryFiles, string>();
        foreach (var (report, fix) in fixes)
        {
            await TryAsync(report, fix, async (view, current, token) =>
            {
                if (view.Report.Item.TmdbId is { } tmdbId)
                {
                    var movie = await GetMovieAsync(tmdbId, token);
                    using var folder = await movieWorkflow.HoldFolderAsync(tmdbId, token);
                    Apply(await renamer.PlanAsync(movie, token), movies);
                }
                else
                {
                    var tvdbId = view.Report.Item.TvdbId!.Value;
                    var show = await GetSeriesAsync(tvdbId, token);
                    using var requests = await seasonWorkflow.HoldAsync(tvdbId, token);
                    Apply(await renamer.PlanAsync(show, token), series);
                }
                reports.SaveFix(view.Report.Id, current with { Status = FixStatus.Running, DoneAt = clock.GetUtcNow() });
            }, ct);
        }
        // Once for all of them: Jellyfin looks at its whole library each time.
        foreach (var (library, folder) in changed) await library.TellJellyfinAsync(folder);

        void Apply(FolderPlan plan, LibraryFiles library)
        {
            // Also when it fails, because some files can have been moved by then.
            changed[library] = plan.Folder;
            renamer.Apply(plan);
        }
    }

    private async Task DownloadAsync(AdminReportView view, ProblemFix fix, CancellationToken ct)
    {
        var (report, finding) = (view.Report, view.Finding!);
        List<Guid> requests = [];
        var isPartial = false;
        if (report.Item.TmdbId is { } tmdbId)
        {
            var old = report.Problem == ReportProblem.Quality ? fix.OldVersions : OldVersions.Keep;
            if (await movieService.DownloadBetterAsync(tmdbId, old, fix.Admin, ct) is { } request) requests.Add(request.Id);
            else isPartial = true;
        }
        else
        {
            // Of a season that the library has, only what the scan found is wanted: an admin may have ignored the rest.
            var isSeasonThere = report.Problem == ReportProblem.MissingEpisodes;
            foreach (var season in isSeasonThere ? [report.Item.Season!.Value] : finding.Numbers)
            {
                var found = await seasonService.DownloadMissingAsync(report.Item.TvdbId!.Value, season, isSeasonThere ? finding.Numbers.ToHashSet() : null, fix.Admin, ct);
                if (found.Request is not null) requests.Add(found.Request.Id);
                isPartial |= !found.IsAll;
            }
        }
        reports.SaveFix(report.Id, fix with
        {
            Status = isPartial && requests.Count == 0 ? FixStatus.NothingFound : FixStatus.Running, Requests = requests, IsPartial = isPartial,
        });
    }

    /// <summary>Looks at the movie or series like a scan, once everything has been downloaded or renamed.</summary>
    private async Task FinishAsync(AdminReportView view, ProblemFix fix, CancellationToken ct)
    {
        var report = view.Report;
        var statuses = fix.Requests.Select(id => movieRequests.Find(id)?.Status ?? seasonRequests.Find(id)?.Status).ToList();
        if (statuses.Exists(s => s is RequestStatus.Searching or RequestStatus.Downloading or RequestStatus.Importing)) return;
        if (statuses.Count > 0 && statuses.TrueForAll(s => s is RequestStatus.Failed or RequestStatus.Stopped or RequestStatus.Denied))
        {
            reports.SaveFix(report.Id, fix with { Status = FixStatus.Failed });
            return;
        }

        var now = clock.GetUtcNow();
        if (fix.DoneAt is null)
        {
            fix = fix with { DoneAt = now };
            reports.SaveFix(report.Id, fix);
        }
        var (found, isKnown) = report.Item.TmdbId is { } tmdbId ? await CheckMovieAsync(tmdbId, ct) : await CheckSeriesAsync(report.Item.TvdbId!.Value, ct);
        if ((!isKnown || found.Any(p => p.IsSameAs(report))) && now < fix.DoneAt + Patience) return;

        // What is left of the problem stays open and says so.
        reports.SaveFix(report.Id, fix with { Status = fix.IsPartial ? FixStatus.NothingFound : FixStatus.NotSolved });
        reports.Save(found, item => FoundProblem.IsSameMedia(item, report.Item), now);
    }

    /// <returns>Also whether Jellyfin knows where everything is now.</returns>
    private async Task<(IReadOnlyList<FoundProblem> Found, bool IsKnown)> CheckMovieAsync(int tmdbId, CancellationToken ct)
    {
        var movie = await GetMovieAsync(tmdbId, ct);
        var items = (await jellyfin.GetLibraryAsync(ct)).ItemsOf(movie).ToList();
        return items.Count == 0 ? ([], false)
            : (await movieCheck.FindProblemsAsync(await movies.GetAsync(items.Min(), ct), ct), await renamer.IsKnownToJellyfinAsync(movie, ct));
    }

    /// <inheritdoc cref="CheckMovieAsync"/>
    private async Task<(IReadOnlyList<FoundProblem> Found, bool IsKnown)> CheckSeriesAsync(int tvdbId, CancellationToken ct)
    {
        var show = await GetSeriesAsync(tvdbId, ct);
        var item = (await jellyfin.GetSeriesAsync(ct)).ItemsOf(show).MinBy(s => Guid.Parse(s.Id));
        return item is null ? ([], false) : (await seriesCheck.FindProblemsAsync(item, ct), await renamer.IsKnownToJellyfinAsync(show, ct));
    }

    private AdminReportView Get(Guid id) => reports.Find(id) ?? throw new ApiException(ErrorCode.ReportNotFound);

    private async Task<Movie> GetMovieAsync(int tmdbId, CancellationToken ct) => (await movieService.GetMovieAsync(tmdbId, ct)).Movie;

    private async Task<Series> GetSeriesAsync(int tvdbId, CancellationToken ct) =>
        (await tvdb.GetSeriesAsync(tvdbId, ct) ?? throw new ApiException(ErrorCode.SeriesNotFound)).Series;
}
