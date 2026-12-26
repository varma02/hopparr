using Hopparr.Server.Jellyfin;
using Hopparr.Server.Movies;
using Hopparr.Server.Shows;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Library;

/// <summary>Gives every movie and series one folder with the right name.</summary>
/// <remarks>Whoever applies a plan keeps the other requests for the same movie or series from taking a step meanwhile.</remarks>
public sealed class LibraryRenamer(
    JellyfinClient jellyfin,
    LibraryService movies,
    LibraryFolders folders,
    MovieStore movieRequests,
    SeasonStore seasonRequests,
    ReportStore reports,
    AppConfig config,
    ILogger<LibraryRenamer> logger)
{
    public async Task<FolderPlan> PlanAsync(Movie movie, CancellationToken ct)
    {
        var videos = (await movies.GetVersionsAsync(movie, ct)).Select(v => new KnownVideo(v.Version.Path, v.Version.Resolution)).ToList();
        var others = (await jellyfin.GetLibraryAsync(ct)).Paths.Select(folders.Movies.Current).Except(videos.Select(v => v.Path)).ToList();
        return new FolderPlanner(folders.Movies, config.DownloadsPath).PlanMovie(
            MovieImporter.FolderName(new LibraryMovie(movie.EnglishTitle, movie.Year, movie.ImdbId, movie.TmdbId)), videos, others);
    }

    public async Task<FolderPlan> PlanAsync(Series series, CancellationToken ct)
    {
        var index = await jellyfin.GetSeriesAsync(ct);
        var own = PathsOf(index.ItemsOf(series));
        return new FolderPlanner(folders.Series, config.DownloadsPath).PlanSeries(
            SeriesImporter.FolderName(series), own, PathsOf(index.All).Except(own).ToList());

        List<string> PathsOf(IEnumerable<JellyfinSeries> items) =>
            items.Select(s => s.Path).OfType<string>().Select(p => folders.Series.Current(Path.GetFullPath(p).TrimEnd('/'))).Distinct().ToList();
    }

    /// <summary>Whether Jellyfin has the movie at its present paths, and not where it was before something was moved or deleted.</summary>
    public async Task<bool> IsKnownToJellyfinAsync(Movie movie, CancellationToken ct)
    {
        var ids = (await jellyfin.GetLibraryAsync(ct)).ItemsOf(movie).Distinct().ToList();
        var items = await jellyfin.GetMoviesAsync(ids, ct);
        return items.Count == ids.Count
            && items.SelectMany(item => item.MediaSources).All(source => IsPresent(folders.Movies, source.Path));
    }

    /// <inheritdoc cref="IsKnownToJellyfinAsync(Movie, CancellationToken)"/>
    public async Task<bool> IsKnownToJellyfinAsync(Series series, CancellationToken ct) =>
        (await jellyfin.GetSeriesAsync(ct)).ItemsOf(series).All(s => s.Path is null || IsPresent(folders.Series, s.Path));

    /// <summary>After a restart nobody knows any more what was moved, but then nothing is left at the old path. A broken link is something.</summary>
    private static bool IsPresent(LibraryFolder library, string path) => library.Current(path) == path && library.KindOf(path) != LibraryFileKind.Missing;

    /// <summary>Moves the files, and tells the requests where theirs are now.</summary>
    /// <exception cref="ImportException">What was moved until then stays there, and the requests know it.</exception>
    public void Apply(FolderPlan plan)
    {
        if (plan.Moves.Count == 0 && plan.Wrong.Count == 0) return;
        var library = folders.All.Single(f => f.Contains(plan.Folder));
        try
        {
            library.Apply(plan);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImportException(ImportFailure.FileSystem, e.Message, e);
        }
        finally
        {
            var moves = plan.Moves.Keys.Select(from => (From: from, To: library.Current(from))).Where(m => m.From != m.To).ToDictionary(m => m.From, m => m.To);
            movieRequests.MovePaths(moves);
            seasonRequests.MovePaths(moves);
            reports.MovePaths(moves);
        }
        logger.LogInformation("'{Folder}' is the only folder now, instead of {Wrong}", plan.Folder, plan.Wrong);
    }
}
