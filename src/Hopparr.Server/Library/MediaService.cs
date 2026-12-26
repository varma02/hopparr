using Hopparr.Server.Api;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Shows;

namespace Hopparr.Server.Library;

/// <summary>Everything about one movie or series, for its page in the panel: what it is, and its files.</summary>
public sealed class MediaService(
    JellyfinClient jellyfin, LibraryService movies, SeriesLibrary series, LibraryFolders folders, TmdbClient tmdb, TvdbClient tvdb,
    RequestWorkflow movieWorkflow, SeasonWorkflow seasonWorkflow, ILogger<MediaService> logger)
{
    public async Task<MediaPage> GetMovieAsync(MediaKey key, Language language, CancellationToken ct)
    {
        var (details, items) = await FindMovieAsync(key, ct);
        var present = await PresentAsync(items, ct);
        if (details is null)
        {
            var known = items.FirstOrDefault() ?? throw new ApiException(ErrorCode.MovieNotFound);
            return Page(new MediaInfo(known.TmdbId, known.ImdbId, known.Title, null, known.Year, null, null, [], null), present);
        }
        var hit = details.ShowIn(language);
        var genres = await TryAsync(async () => await tmdb.GetGenresAsync(details, language, ct), true, ct) ?? [];
        return Page(
            new MediaInfo(hit.TmdbId, details.Movie.ImdbId, hit.Title, details.Movie.OriginalTitle, details.Movie.Year, hit.Overview, details.Movie.RuntimeMinutes, genres, hit.PosterUrl),
            present);
    }

    public async Task<MediaPage> GetSeriesAsync(MediaKey key, Language language, CancellationToken ct)
    {
        var (details, items) = await FindSeriesAsync(key, ct);
        var present = await PresentAsync(items, ct);
        if (details is null)
        {
            var known = items.FirstOrDefault() ?? throw new ApiException(ErrorCode.SeriesNotFound);
            return Page(new MediaInfo(SeriesLibrary.TvdbIdOf(known), SeriesLibrary.ImdbIdOf(known), known.Name, null, known.ProductionYear, null, null, [], null), present);
        }
        var hit = details.ShowIn(language);
        var runtimes = details.Episodes.Select(e => e.RuntimeMinutes).OfType<int>().Order().ToList();
        return Page(
            new MediaInfo(hit.TvdbId, hit.ImdbId, hit.Title, hit.OriginalTitle, hit.Year, hit.Overview, runtimes.Count == 0 ? null : runtimes[runtimes.Count / 2], details.Genres, hit.PosterUrl),
            present);
    }

    public async Task<MediaDeletionPreview> PreviewMovieDeletionAsync(MediaFiles files, CancellationToken ct) =>
        await movies.PreviewDeletionAsync(await PresentAsync((await FindMovieAsync(files.Media, ct)).Items, ct), files.Paths, ct);

    public async Task<MediaDeletionPreview> PreviewSeriesDeletionAsync(MediaFiles files, CancellationToken ct) =>
        await series.PreviewDeletionAsync(await PresentAsync((await FindSeriesAsync(files.Media, ct)).Items, ct), files.Paths, ct);

    public async Task<DeletionResult> DeleteMovieAsync(DeleteMediaFiles accepted, CancellationToken ct)
    {
        // Otherwise an import could rename the folder in the middle of it.
        using var folder = accepted.Media.Id is { } id ? await movieWorkflow.HoldFolderAsync(id, ct) : null;
        return await movies.DeleteAsync(await PresentAsync((await FindMovieAsync(accepted.Media, ct)).Items, ct), accepted, ct);
    }

    public async Task<DeletionResult> DeleteSeriesAsync(DeleteMediaFiles accepted, CancellationToken ct)
    {
        using var requests = accepted.Media.Id is { } id ? await seasonWorkflow.HoldAsync(id, ct) : null;
        return await series.DeleteAsync(await PresentAsync((await FindSeriesAsync(accepted.Media, ct)).Items, ct), accepted, ct);
    }

    private static MediaPage Page(MediaInfo info, PresentMedia present) => new(info, present.Items, present.Folders, present.Files);

    private async Task<(MovieDetails? Details, IReadOnlyList<LibraryMovieView> Items)> FindMovieAsync(MediaKey key, CancellationToken ct)
    {
        var item = key.ItemId is { } itemId ? (await movies.GetAsync([itemId], ct)).SingleOrDefault() : null;
        var library = await jellyfin.GetLibraryAsync(ct);
        IReadOnlyList<LibraryMovieView> known = item is not null ? [item] : await movies.GetAsync(library.TmdbIds[$"{key.Id}"], ct);
        var details = await TryAsync(async () =>
            (key.Id ?? item?.TmdbId ?? (item?.ImdbId is { } imdbId ? await tmdb.FindAsync(imdbId, ct) : null)) is { } id ? await tmdb.GetMovieAsync(id, ct) : null, known.Count > 0, ct);
        return details is null ? (null, known) : (details, await movies.GetAsync(library.ItemsOf(details.Movie), ct));
    }

    private async Task<(SeriesDetails? Details, IReadOnlyList<JellyfinSeries> Items)> FindSeriesAsync(MediaKey key, CancellationToken ct)
    {
        var index = await jellyfin.GetSeriesAsync(ct);
        var item = index.All.FirstOrDefault(s => Guid.Parse(s.Id) == key.ItemId);
        IReadOnlyList<JellyfinSeries> known = item is not null ? [item] : key.Id is { } tvdbId ? index.ItemsOf(tvdbId, imdbId: null) : [];
        var details = await TryAsync(async () =>
            (key.Id ?? (item is null ? null : SeriesLibrary.TvdbIdOf(item))
                ?? (item is not null && SeriesLibrary.ImdbIdOf(item) is { } imdbId ? await tvdb.FindAsync(imdbId, ct) : null)) is { } id
                ? await tvdb.GetSeriesAsync(id, ct) : null, known.Count > 0, ct);
        return details is null ? (null, known) : (details, index.ItemsOf(details.Series));
    }

    private async Task<PresentMedia> PresentAsync(IReadOnlyList<LibraryMovieView> items, CancellationToken ct)
    {
        var library = folders.Movies;
        var videos = items.SelectMany(i => i.Versions).Select(v => new PresentVideo(v, null, [], null)).ToList();
        if (videos.Count == 0) return new([], [], []);
        var others = (await jellyfin.GetLibraryAsync(ct)).Paths.Select(library.Current).Except(videos.Select(v => v.File.Path)).ToList();
        var own = videos
            .Where(v => v.File.Kind is not (LibraryFileKind.OutsideLibrary or LibraryFileKind.Missing))
            .Select(v => v.File.Kind == LibraryFileKind.Folder ? v.File.Path : Path.GetDirectoryName(v.File.Path)!);
        return Present(library, items.Select(i => i.ItemId), own, others, videos);
    }

    private async Task<PresentMedia> PresentAsync(IReadOnlyList<JellyfinSeries> items, CancellationToken ct)
    {
        if (items.Count == 0) return new([], [], []);
        var library = folders.Series;
        var videos = (await Task.WhenAll(items.Select(i => series.GetEpisodesAsync(Guid.Parse(i.Id), ct))))
            .SelectMany(e => e)
            .Select(e => new PresentVideo(e.File, e.Season, e.Numbers, e.Title))
            .ToList();
        var own = PathsOf(items).Where(p => library.Contains(p) || p == library.Root).ToList();
        return Present(library, items.Select(i => Guid.Parse(i.Id)), own, PathsOf((await jellyfin.GetSeriesAsync(ct)).All).Except(own).ToList(), videos);

        IEnumerable<string> PathsOf(IEnumerable<JellyfinSeries> all) =>
            all.Select(s => s.Path).OfType<string>().Select(p => library.Current(Path.GetFullPath(p).TrimEnd('/')));
    }

    /// <param name="own">The folders, some maybe several times.</param>
    /// <param name="others">Where the other movies or series are.</param>
    private static PresentMedia Present(
        LibraryFolder library, IEnumerable<Guid> items, IEnumerable<string> own, IReadOnlyCollection<string> others, IReadOnlyList<PresentVideo> videos)
    {
        var present = own.Distinct().Where(Directory.Exists).Select(f => new MediaFolder(f, library.ObstacleOf(f, others))).ToList();
        // A file with several episodes is one video for each of them.
        var known = videos.GroupBy(v => v.File.Path).ToDictionary(g => g.Key, g => g.First());
        var shown = present
            .SelectMany(f => f.Obstacle is null ? library.AllIn(f.Path) : [])
            .Concat(known.Values.SelectMany(v => library.WithSubtitles(v.File.Path).Append(v.File.Path)))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .Select(path => known.TryGetValue(path, out var video)
                ? new MediaFile(path, video.File.Kind, SizeOf(video.File), video.Season, video.File, video.Episodes, video.Title)
                : new MediaFile(path, library.KindOf(path), LibraryFolder.SizeOf(path), SeasonOf(path), null, [], null))
            .ToList();
        return new PresentMedia(items.ToList(), present, shown);

        // Jellyfin still knows the size of what is gone.
        static long? SizeOf(LibraryVersion file) =>
            file.Kind is LibraryFileKind.Missing or LibraryFileKind.BrokenLink ? null : LibraryFolder.SizeOf(file.Path) ?? file.SizeBytes;

        int? SeasonOf(string path)
        {
            // What is named after an episode is with it, and the rest is where its folder says.
            if (known.Values.FirstOrDefault(v => path.StartsWith(Path.ChangeExtension(v.File.Path, null) + ".", StringComparison.Ordinal)) is { } video) return video.Season;
            var parts = present.Where(f => path.StartsWith(f.Path + "/", StringComparison.Ordinal)).Select(f => Path.GetRelativePath(f.Path, path).Split('/')).FirstOrDefault();
            return parts is { Length: > 1 } ? EpisodeName.Parse(parts[0]).Season : null;
        }
    }

    /// <summary>Null when the service does not answer, if there is something to show without it.</summary>
    private async Task<T?> TryAsync<T>(Func<Task<T?>> ask, bool isOptional, CancellationToken ct) where T : class
    {
        try
        {
            return await ask();
        }
        catch (Exception e) when (isOptional && ServiceFailure.Is(e, ct))
        {
            logger.LogWarning("The page is shown without what is missing: {Reason}", e.Message);
            return null;
        }
    }

    private sealed record PresentVideo(LibraryVersion File, int? Season, IReadOnlyList<int> Episodes, string? Title);
}

/// <summary>What the library has of a movie or series.</summary>
public sealed record PresentMedia(IReadOnlyList<Guid> Items, IReadOnlyList<MediaFolder> Folders, IReadOnlyList<MediaFile> Files);
