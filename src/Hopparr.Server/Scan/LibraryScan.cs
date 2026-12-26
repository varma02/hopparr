using System.Collections.Concurrent;
using System.Text.Json;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Scan;

/// <summary>Looks through the whole library when an admin asks for it. That can take minutes, so it runs in the background.</summary>
public sealed class LibraryScan(
    LibraryService movies,
    JellyfinClient jellyfin,
    MovieCheck movieCheck,
    SeriesCheck seriesCheck,
    LibraryMonitor monitor,
    LibraryFolders folders,
    ReportStore reports,
    AppConfig config,
    IHostApplicationLifetime lifetime,
    TimeProvider clock,
    ILogger<LibraryScan> logger)
{
    /// <summary>TMDB and TVDB are asked about each movie and series.</summary>
    private const int ParallelChecks = 4;

    /// <summary>When so many in a row cannot be checked, a service is down, and the others would only take long to fail as well.</summary>
    private const int MaxFailuresInARow = 10;

    private readonly Lock starting = new();
    private volatile ScanView view = new(IsRunning: false, 0, 0, Last: null);
    private int done, failuresInARow;

    public ScanView View => view with { Checked = Volatile.Read(ref done) };

    /// <summary>Does nothing when one is running already.</summary>
    public ScanView Start()
    {
        lock (starting)
        {
            if (view.IsRunning) return View;
            (done, failuresInARow) = (0, 0);
            view = view with { IsRunning = true, Total = 0 };
            Running = Task.Run(() => RunAsync(lifetime.ApplicationStopping));
            return View;
        }
    }

    /// <summary>The latest scan. It never fails.</summary>
    internal Task Running { get; private set; } = Task.CompletedTask;

    private async Task RunAsync(CancellationToken ct)
    {
        ScanResult result;
        try
        {
            result = await ScanAsync(ct);
        }
        catch (Exception e)
        {
            var outcome = e is LibraryUnavailableException ? ScanOutcome.LibraryUnavailable : IsServiceFailure(e, ct) ? ScanOutcome.ServiceUnavailable : ScanOutcome.Failed;
            if (!ct.IsCancellationRequested) logger.LogError(e, "The library scan did not finish");
            result = new ScanResult(outcome, clock.GetUtcNow(), 0, 0, 0);
        }
        view = view with { IsRunning = false, Last = result };
    }

    private async Task<ScanResult> ScanAsync(CancellationToken ct)
    {
        var (allMovies, allSeries) = (await GetMoviesAsync(ct), (await jellyfin.GetSeriesAsync(ct)).All);
        if (allMovies.Count > 0) Require(isMovies: true);
        if (allSeries.Count > 0) Require(isMovies: false);
        view = view with { Total = allMovies.Count + allSeries.Count };
        // Jellyfin may still have their old paths, where nothing is left.
        var renamed = reports.GetFixes().Where(f => f is { Fix.Status: FixStatus.Running, Report.Report.Problem: ReportProblem.Folder }).Select(f => f.Report.Report.Item).ToList();

        var found = new ConcurrentBag<FoundProblem>();
        var uncheckedItems = new ConcurrentBag<ReportedItem>();
        var checks = allMovies.Select(m => new Check(MovieCheck.ItemOf(m, m.TmdbId), token => movieCheck.FindProblemsAsync(m, token)))
            .Concat(allSeries.Select(s => new Check(SeriesCheck.ItemOf(s), token => seriesCheck.FindProblemsAsync(s, token))));
        await Parallel.ForEachAsync(checks, new ParallelOptions { MaxDegreeOfParallelism = ParallelChecks, CancellationToken = ct }, async (check, token) =>
        {
            try
            {
                var isRenamed = renamed.Exists(item => FoundProblem.IsSameMedia(item, check.Item));
                if (isRenamed) uncheckedItems.Add(check.Item);
                foreach (var problem in isRenamed ? [] : await check.FindProblemsAsync(token) ?? []) found.Add(problem);
                Volatile.Write(ref failuresInARow, 0);
            }
            catch (Exception e) when (IsServiceFailure(e, token))
            {
                if (Interlocked.Increment(ref failuresInARow) >= MaxFailuresInARow) throw;
                logger.LogWarning("'{Title}' could not be checked: {Reason}", check.Item.Title, e.Message);
                uncheckedItems.Add(check.Item);
            }
            Interlocked.Increment(ref done);
        });

        var (added, resolved) = reports.Save(
            found.OrderBy(p => p.Item.Title, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Item.Season).ToList(), item => !uncheckedItems.Any(u => FoundProblem.IsSameMedia(u, item)), clock.GetUtcNow());
        return new ScanResult(ScanOutcome.Finished, clock.GetUtcNow(), added, resolved, uncheckedItems.Count);
    }

    private async Task<IReadOnlyList<LibraryMovieView>> GetMoviesAsync(CancellationToken ct)
    {
        List<LibraryMovieView> all = [];
        LibraryPage page;
        do
        {
            page = await movies.GetPageAsync(search: null, LibrarySort.Title, all.Count, ct);
            all.AddRange(page.Movies);
        } while (page.Movies.Count > 0 && all.Count < page.Total);
        return all.DistinctBy(m => m.ItemId).ToList();
    }

    /// <summary>Without its disk, or that of the downloads, everything in a library would seem to be missing.</summary>
    /// <param name="isMovies">Or the library of the series.</param>
    /// <exception cref="LibraryUnavailableException"/>
    public void Require(bool isMovies)
    {
        var (folder, check) = isMovies ? (folders.Movies, monitor.CheckMovies()) : (folders.Series, monitor.CheckSeries());
        if (check.Status != LibraryCheckStatus.Ok || !folder.HasContent)
            throw new LibraryUnavailableException(check.Detail ?? $"'{folder.Root}' is empty, although Jellyfin has something there");
        var downloads = Path.GetFullPath(config.DownloadsPath).TrimEnd('/') + "/";
        if (!Directory.EnumerateFileSystemEntries(downloads).Any()
            && folder.AllIn(folder.Root).Any(file => LibraryFolder.TargetOf(file)?.StartsWith(downloads, StringComparison.Ordinal) == true))
        {
            throw new LibraryUnavailableException($"'{downloads}' is empty, although '{folder.Root}' has links to it");
        }
    }

    /// <summary>Also an answer that nobody can read.</summary>
    private static bool IsServiceFailure(Exception e, CancellationToken ct) => ServiceFailure.Is(e, ct) || e is JsonException;

    /// <summary>Of one movie or series.</summary>
    private sealed record Check(ReportedItem Item, Func<CancellationToken, Task<IReadOnlyList<FoundProblem>?>> FindProblemsAsync);
}

/// <summary>A folder is not mounted or not usable, so nobody can tell what is missing.</summary>
public sealed class LibraryUnavailableException(string message) : Exception(message);
