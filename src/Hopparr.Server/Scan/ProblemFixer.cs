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
    LibraryFolders folders,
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

    /// <summary>For Jellyfin to notice that files were moved or deleted. It can take long to scan a large library.</summary>
    private static readonly TimeSpan ScanPatience = TimeSpan.FromMinutes(30);

    /// <summary>It may have been down when it was asked to scan.</summary>
    private static readonly TimeSpan AskAgainAfter = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim running = new(1);

    /// <summary>When Jellyfin was asked to scan each library, since Hopparr was started.</summary>
    private readonly Dictionary<LibraryFiles, DateTimeOffset> askedAt = [];

    /// <summary>What was wrong with the library of the movies (true) or of the series in this round. Its fixes wait.</summary>
    private readonly Dictionary<bool, LibraryUnavailableException> unavailable = [];

    private readonly DateTimeOffset startedAt = clock.GetUtcNow();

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
    /// <exception cref="LibraryUnavailableException">The fixes for one library have to wait. Those for the other one were done.</exception>
    public async Task RunDueAsync(CancellationToken ct)
    {
        if (!await running.WaitAsync(0, ct)) return;
        try
        {
            unavailable.Clear();
            var tried = new HashSet<Guid>();
            while (!scan.View.IsRunning)
            {
                var fixes = reports.GetFixes().Where(f => !unavailable.ContainsKey(IsMovie(f.Report))).ToList();
                var waiting = fixes.Where(f => f.Fix.Status == FixStatus.Waiting).ToLookup(f => f.Report.Report.Problem == ReportProblem.Folder);
                await FixFoldersAsync(waiting[true], ct);
                foreach (var (report, fix) in fixes.Where(f => f.Fix.Status == FixStatus.Running)) await TryAsync(report, fix, FinishAsync, ct);

                // One that has to wait for Jellyfin is tried again in the next round.
                if (waiting[false].FirstOrDefault(f => !tried.Contains(f.Report.Report.Id)) is not { Report: { } next } download) break;
                tried.Add(next.Report.Id);
                await TryAsync(next, download.Fix, DownloadAsync, ct);
            }
            if (unavailable.Count > 0) throw unavailable.Values.First();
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
        if (unavailable.ContainsKey(IsMovie(report))) return;
        try
        {
            await work(report, fix, ct);
        }
        catch (LibraryUnavailableException e)
        {
            unavailable[IsMovie(report)] = e;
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
        try
        {
            foreach (var (report, fix) in fixes)
            {
                await TryAsync(report, fix, async (view, current, token) =>
                {
                    scan.Require(IsMovie(view));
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
        }
        finally
        {
            // Once for all of them: Jellyfin looks at its whole library each time. Also when a service is down for the next one.
            foreach (var (library, folder) in changed) await AskToScanAsync(library, folder);
        }

        void Apply(FolderPlan plan, LibraryFiles library)
        {
            // Also when it fails, because some files can have been moved by then.
            changed[library] = plan.Folder;
            renamer.Apply(plan);
        }
    }

    /// <summary>
    /// Looks again first, because the report can be old: an admin may have solved the problem in another way since, and what they have added
    /// must not be replaced.
    /// </summary>
    private async Task DownloadAsync(AdminReportView view, ProblemFix fix, CancellationToken ct)
    {
        // Its files can have been renamed since the list of the fixes was read.
        var (report, finding) = (view.Report, Get(view.Report.Id).Finding!);
        var (found, isKnown) = await CheckAsync(report.Item, ct);
        if (!isKnown)
        {
            fix = WaitForJellyfin(report, fix);
            if (IsWithin(found is null ? Patience : ScanPatience, fix)) return;
        }
        else if (fix.DoneAt is not null)
        {
            // It can still have to wait for the site for days, and for Jellyfin again after that.
            fix = fix with { DoneAt = null };
            reports.SaveFix(report.Id, fix);
        }
        var problem = found?.FirstOrDefault(p => p.IsSameAs(report));
        // A season of which something has come is not complete all the same.
        var missing = report.Problem == ReportProblem.MissingSeasons
            ? found?.SelectMany(p => p.Problem switch
            {
                ReportProblem.MissingSeasons => p.Finding.Numbers,
                ReportProblem.MissingEpisodes => [p.Item.Season!.Value],
                _ => [],
            })
            : problem?.Finding.Numbers;
        var wanted = finding.Numbers.Intersect(missing ?? []).ToList();
        var isLeft = report.Problem switch
        {
            // Jellyfin forgets a movie whose files are gone.
            ReportProblem.NoMedia => problem is not null || found is null,
            ReportProblem.Quality => problem is not null,
            _ => wanted.Count > 0,
        };
        if (!isLeft)
        {
            End(report, fix, isKnown ? found : null);
            return;
        }

        List<Guid> requests = [];
        var isPartial = false;
        if (report.Item.TmdbId is { } tmdbId)
        {
            var old = report.Problem == ReportProblem.Quality ? fix.OldVersions : OldVersions.Keep;
            var bad = problem?.Versions.Where(v => finding.Files.Contains(v.File)).Select(v => v.Path).ToList() ?? [];
            if (await movieService.DownloadBetterAsync(tmdbId, bad, old, fix.Admin, ct) is { } request) requests.Add(request.Id);
            else isPartial = true;
        }
        else
        {
            // Of a season that the library has, only what the scan found is wanted: an admin may have ignored the rest.
            var isSeasonThere = report.Problem == ReportProblem.MissingEpisodes;
            foreach (var season in isSeasonThere ? [report.Item.Season!.Value] : wanted)
            {
                var coming = await seasonService.DownloadMissingAsync(report.Item.TvdbId!.Value, season, isSeasonThere ? wanted.ToHashSet() : null, fix.Admin, ct);
                if (coming.Request is not null) requests.Add(coming.Request.Id);
                isPartial |= !coming.IsAll;
            }
        }
        reports.SaveFix(report.Id, fix with
        {
            Status = isPartial && requests.Count == 0 ? FixStatus.NothingFound : FixStatus.Running, Requests = requests, IsPartial = isPartial, DoneAt = null,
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

        fix = WaitForJellyfin(report, fix);
        var (found, isKnown) = await CheckAsync(report.Item, ct);
        if ((!isKnown || found!.Any(p => p.IsSameAs(report))) && IsWithin(isKnown ? Patience : ScanPatience, fix)) return;
        End(report, fix, isKnown ? found : null);
    }

    private ProblemFix WaitForJellyfin(ReportView report, ProblemFix fix)
    {
        if (fix.DoneAt is not null) return fix;
        fix = fix with { DoneAt = clock.GetUtcNow() };
        reports.SaveFix(report.Id, fix);
        return fix;
    }

    /// <summary>Whether Jellyfin gets more time. While Hopparr was not running, nobody has looked.</summary>
    private bool IsWithin(TimeSpan patience, ProblemFix fix) => clock.GetUtcNow() < (fix.DoneAt > startedAt ? fix.DoneAt : startedAt) + patience;

    /// <param name="found">Null when nobody can tell. Then no problem is resolved or added.</param>
    private void End(ReportView report, ProblemFix fix, IReadOnlyList<FoundProblem>? found)
    {
        // What is left of the problem stays open and says so.
        reports.SaveFix(report.Id, fix with { Status = fix.IsPartial ? FixStatus.NothingFound : FixStatus.NotSolved });
        if (found is not null) reports.Save(found, item => FoundProblem.IsSameMedia(item, report.Item), clock.GetUtcNow());
    }

    /// <summary>Looks at a movie or series like a scan. Has Jellyfin scan its library when it does not know where everything is now.</summary>
    /// <returns>Null when Jellyfin does not have it, which it does not know then either.</returns>
    /// <exception cref="LibraryUnavailableException"/>
    private async Task<(IReadOnlyList<FoundProblem>? Found, bool IsKnown)> CheckAsync(ReportedItem item, CancellationToken ct)
    {
        scan.Require(item.TmdbId is not null);
        var (found, isKnown) = item.TmdbId is { } tmdbId ? await CheckMovieAsync(tmdbId, ct) : await CheckSeriesAsync(item.TvdbId!.Value, ct);
        if (isKnown && found is not null) return (found, true);

        var (library, folder) = item.TmdbId is not null ? ((LibraryFiles)movies, folders.Movies) : (series, folders.Series);
        if (!askedAt.TryGetValue(library, out var at) || at + AskAgainAfter <= clock.GetUtcNow()) await AskToScanAsync(library, Path.Combine(folder.Root, "any"));
        return (found, false);
    }

    private async Task AskToScanAsync(LibraryFiles library, string path)
    {
        askedAt[library] = clock.GetUtcNow();
        await library.TellJellyfinAsync(path);
    }

    /// <returns>Also whether Jellyfin knows where everything is now.</returns>
    private async Task<(IReadOnlyList<FoundProblem>? Found, bool IsKnown)> CheckMovieAsync(int tmdbId, CancellationToken ct)
    {
        var movie = await GetMovieAsync(tmdbId, ct);
        // First, because what is found is only right when this is.
        var isKnown = await renamer.IsKnownToJellyfinAsync(movie, ct);
        // A movie that was moved gets another ID, so the one in the list can be gone.
        var item = (await movies.GetAsync((await jellyfin.GetLibraryAsync(ct)).ItemsOf(movie), ct)).MinBy(m => m.ItemId);
        return (item is null ? null : await movieCheck.FindProblemsAsync(item, ct), isKnown);
    }

    /// <inheritdoc cref="CheckMovieAsync"/>
    private async Task<(IReadOnlyList<FoundProblem>? Found, bool IsKnown)> CheckSeriesAsync(int tvdbId, CancellationToken ct)
    {
        var show = await GetSeriesAsync(tvdbId, ct);
        var isKnown = await renamer.IsKnownToJellyfinAsync(show, ct);
        var item = (await jellyfin.GetSeriesAsync(ct)).ItemsOf(show).MinBy(s => Guid.Parse(s.Id));
        return (item is null ? null : await seriesCheck.FindProblemsAsync(item, ct), isKnown);
    }

    private static bool IsMovie(AdminReportView report) => report.Report.Item.TmdbId is not null;

    private AdminReportView Get(Guid id) => reports.Find(id) ?? throw new ApiException(ErrorCode.ReportNotFound);

    private async Task<Movie> GetMovieAsync(int tmdbId, CancellationToken ct) => (await movieService.GetMovieAsync(tmdbId, ct)).Movie;

    private async Task<Series> GetSeriesAsync(int tvdbId, CancellationToken ct) =>
        (await tvdb.GetSeriesAsync(tvdbId, ct) ?? throw new ApiException(ErrorCode.SeriesNotFound)).Series;
}
