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

    /// <summary>Whether Jellyfin has the movie at its present paths, and not where it was before something was moved.</summary>
    public async Task<bool> IsKnownToJellyfinAsync(Movie movie, CancellationToken ct) =>
        (await jellyfin.GetMoviesAsync((await jellyfin.GetLibraryAsync(ct)).ItemsOf(movie), ct))
            .SelectMany(item => item.MediaSources)
            .All(source => folders.Movies.Current(source.Path) == source.Path);

    /// <inheritdoc cref="IsKnownToJellyfinAsync(Movie, CancellationToken)"/>
    public async Task<bool> IsKnownToJellyfinAsync(Series series, CancellationToken ct) =>
        (await jellyfin.GetSeriesAsync(ct)).ItemsOf(series).All(s => s.Path is null || folders.Series.Current(s.Path) == s.Path);

    /// <summary>Moves the files, and tells the requests where theirs are now.</summary>
    /// <param name="own">The request that this is done for. Its paths are not saved here, because whoever works on it saves it.</param>
    /// <exception cref="ImportException"/>
    public void Apply(FolderPlan plan, Guid? own = null)
    {
        if (plan.Moves.Count == 0 && plan.Wrong.Count == 0) return;
        try
        {
            folders.All.Single(f => f.Contains(plan.Folder)).Apply(plan);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImportException(ImportFailure.FileSystem, e.Message, e);
        }
        movieRequests.MovePaths(plan.Moves, own);
        seasonRequests.MovePaths(plan.Moves, own);
        reports.MovePaths(plan.Moves);
        logger.LogInformation("'{Folder}' is the only folder now, instead of {Wrong}", plan.Folder, plan.Wrong);
    }
}
