using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Library;

/// <summary>The movies that Jellyfin has: lists them and deletes their files.</summary>
public sealed class LibraryService(
    JellyfinClient jellyfin, LibraryFolder library, QBittorrentClient qBittorrent, ITorrentSite site, ILogger<LibraryService> logger)
{
    /// <summary>Jellyfin takes about 3 ms per movie to put its media streams together, so they are never loaded for all.</summary>
    private const int PageSize = 50;

    public async Task<LibraryPage> GetPageAsync(string? search, LibrarySort sort, int start, CancellationToken ct)
    {
        if (ImdbId.In(search) is { } imdbId)
        {
            var found = await jellyfin.GetMoviesAsync((await jellyfin.GetLibraryAsync(ct)).ImdbIds[imdbId], ct);
            return new LibraryPage(found.Skip(start).Select(Show).ToList(), found.Count);
        }
        var page = await jellyfin.GetMoviesAsync(search, sort, start, PageSize, ct);
        return new LibraryPage(page.Items.Select(Show).ToList(), page.TotalRecordCount);
    }

    /// <summary>The videos that Jellyfin has of a movie. Those that were deleted a moment ago can still be among them.</summary>
    public async Task<IReadOnlyList<(Guid ItemId, LibraryVersion Version)>> GetVersionsAsync(Movie movie, CancellationToken ct) =>
        (await jellyfin.GetMoviesAsync((await jellyfin.GetLibraryAsync(ct)).ItemsOf(movie), ct))
            .Select(Show)
            .SelectMany(item => item.Versions.Select(version => (item.ItemId, version)))
            .ToList();

    public async Task<LibraryMovieView> GetAsync(Guid itemId, CancellationToken ct) =>
        (await jellyfin.GetMoviesAsync([itemId], ct)).SingleOrDefault() is { } movie ? Show(movie) : throw new ApiException(ErrorCode.MovieNotFound);

    /// <summary>A version whose file may be deleted.</summary>
    private static LibraryVersion GetChangeable(LibraryMovieView movie, Guid versionId)
    {
        var version = movie.Versions.FirstOrDefault(v => v.VersionId == versionId) ?? throw new ApiException(ErrorCode.MovieNotFound);
        return version.Kind is LibraryFileKind.Link or LibraryFileKind.BrokenLink or LibraryFileKind.RealFile
            ? version
            : throw new ApiException(ErrorCode.LibraryFileUntouchable);
    }

    /// <summary>What deleting this version would do, as things are now.</summary>
    public async Task<DeletionPreview> PreviewDeletionAsync(Guid itemId, Guid versionId, CancellationToken ct)
    {
        var path = GetChangeable(await GetAsync(itemId, ct), versionId).Path;
        var target = LibraryFolder.TargetOf(path);
        var files = library.WithSubtitles(path);

        var torrents = new List<LibraryTorrent>();
        var torrentPaths = new HashSet<string>();
        foreach (var torrent in (await qBittorrent.GetAllAsync(ct)).Where(t => t.MayContain(target ?? path)))
        {
            var paths = await qBittorrent.GetPathsAsync(torrent, ct);
            if (!paths.Contains(target ?? path)) continue;
            torrentPaths.UnionWith(paths);
            var seedTimeLeft = site.RequiredSeedTime(torrent.DownloadedBytes, torrent.Ratio) - torrent.SeedingTime;
            torrents.Add(new LibraryTorrent(torrent.Hash, torrent.Name, Math.Max(0, (long)seedTimeLeft.TotalSeconds)));
        }
        return new DeletionPreview(path, target, files, torrents, library.LinksTo(torrentPaths).Except(files).ToList());
    }

    /// <summary>Deletes a version, unless something is not as the admin saw it in the preview.</summary>
    public async Task<DeletionResult> DeleteAsync(Guid itemId, Guid versionId, DeleteLibraryFile accepted, CancellationToken ct)
    {
        var preview = await PreviewDeletionAsync(itemId, versionId, ct);
        var withTorrents = accepted.Torrents.Count > 0;
        if (accepted.LinkTarget != preview.LinkTarget
            || (withTorrents && !preview.Torrents.Select(t => t.Hash).ToHashSet().SetEquals(accepted.Torrents))
            || (withTorrents && !preview.OtherLinks.ToHashSet().SetEquals(accepted.OtherLinks)))
        {
            throw new ApiException(ErrorCode.LibraryChanged);
        }

        // From here on it is finished even if the admin closes the page. The torrents go first: if something fails
        // after that, the movie is still listed, with a broken link, and can be deleted again.
        foreach (var torrent in accepted.Torrents)
            await qBittorrent.RemoveAsync(torrent, deleteFiles: true, CancellationToken.None);
        var deleted = withTorrents ? preview.Files.Concat(preview.OtherLinks).ToList() : preview.Files;
        var left = Delete(deleted);
        await TellJellyfinAsync(preview.Path);
        return new DeletionResult(deleted, left);
    }

    /// <summary>Takes back what an import linked. Does nothing when the video is no longer a link to that download.</summary>
    public async Task UnlinkAsync(string videoPath, string target)
    {
        if (library.KindOf(videoPath) is not (LibraryFileKind.Link or LibraryFileKind.BrokenLink) || LibraryFolder.TargetOf(videoPath) != target) return;
        try
        {
            library.Delete(library.WithSubtitles(videoPath).Where(f => LibraryFolder.TargetOf(f) is not null).ToList());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogError(e, "The link '{Path}' could not be deleted", videoPath);
        }
        await TellJellyfinAsync(videoPath);
    }

    private IReadOnlyList<string> Delete(IReadOnlyList<string> files)
    {
        try
        {
            return library.Delete(files);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogError(e, "Library files could not be deleted");
            throw new ApiException(ErrorCode.LibraryNotWritable);
        }
    }

    /// <summary>Has Jellyfin look at a new or deleted video, now if it answers and else at its next scan.</summary>
    public async Task TellJellyfinAsync(string path)
    {
        try
        {
            await jellyfin.ScanLibraryOfAsync(path, CancellationToken.None);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Jellyfin was not told about '{Path}': {Reason}", path, e.Message);
        }
    }

    private LibraryMovieView Show(JellyfinMovie movie) => new(
        Guid.Parse(movie.Id),
        movie.Name,
        movie.ProductionYear,
        string.IsNullOrEmpty(movie.ProviderIds.Imdb) ? null : movie.ProviderIds.Imdb,
        int.TryParse(movie.ProviderIds.Tmdb, out var tmdbId) ? tmdbId : null,
        movie.MediaSources.Select(source => new LibraryVersion(
            Guid.Parse(source.Id),
            source.Path,
            library.KindOf(source.Path),
            source.Size,
            source.MediaStreams.FirstOrDefault(s => s.Type == "Video") is { } video ? QualityResolver.ResolutionOf(video.Width, video.Height) : null,
            Languages(source, "Audio"),
            Languages(source, "Subtitle"))).ToList());

    private static IReadOnlyList<string> Languages(JellyfinMediaSource source, string type) => source.MediaStreams
        .Where(s => s.Type == type && !s.IsForced && s.Language is not (null or "" or "und"))
        .Select(s => Subtitle.LanguageCode(s.Language!) ?? s.Language!)
        .Distinct()
        .ToList();
}
