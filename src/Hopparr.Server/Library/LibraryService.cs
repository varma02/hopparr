using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Movies;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Library;

/// <summary>The movies that Jellyfin has: lists them and deletes their files.</summary>
public sealed class LibraryService(
    JellyfinClient jellyfin, LibraryFolders folders, QBittorrentClient qBittorrent, ITorrentSite site, ILogger<LibraryService> logger)
    : LibraryFiles(jellyfin, folders.Movies, folders, qBittorrent, site, logger)
{
    public async Task<LibraryPage> GetPageAsync(string? search, LibrarySort sort, int start, CancellationToken ct)
    {
        if (ImdbId.In(search) is { } imdbId)
        {
            var found = await Jellyfin.GetMoviesAsync((await Jellyfin.GetLibraryAsync(ct)).ImdbIds[imdbId], ct);
            return new LibraryPage(found.Skip(start).Select(Show).ToList(), found.Count);
        }
        var page = await Jellyfin.GetMoviesAsync(search, sort, start, PageSize, ct);
        return new LibraryPage(page.Items.Select(Show).ToList(), page.TotalRecordCount);
    }

    /// <summary>The videos that Jellyfin has of a movie. Those that were deleted a moment ago can still be among them.</summary>
    public async Task<IReadOnlyList<(Guid ItemId, LibraryVersion Version)>> GetVersionsAsync(Movie movie, CancellationToken ct) =>
        (await Jellyfin.GetMoviesAsync((await Jellyfin.GetLibraryAsync(ct)).ItemsOf(movie), ct))
            .Select(Show)
            .SelectMany(item => item.Versions.Select(version => (item.ItemId, version)))
            .ToList();

    public async Task<IReadOnlyList<LibraryMovieView>> GetAsync(IEnumerable<Guid> itemIds, CancellationToken ct) =>
        (await Jellyfin.GetMoviesAsync(itemIds, ct)).Select(Show).ToList();

    public async Task<LibraryMovieView> GetAsync(Guid itemId, CancellationToken ct) =>
        (await GetAsync([itemId], ct)).SingleOrDefault() ?? throw new ApiException(ErrorCode.MovieNotFound);

    /// <summary>What deleting this version would do, as things are now.</summary>
    public async Task<VersionDeletionPreview> PreviewDeletionAsync(Guid itemId, Guid versionId, CancellationToken ct)
    {
        var version = (await GetAsync(itemId, ct)).Versions.FirstOrDefault(v => v.VersionId == versionId)
            ?? throw new ApiException(ErrorCode.MovieNotFound);
        RequireChangeable(version);
        return new VersionDeletionPreview(version.Path, LibraryFolder.TargetOf(version.Path), await PreviewDeletionAsync([version.Path], ct));
    }

    /// <summary>Deletes a version, unless something is not as the admin saw it in the preview.</summary>
    public async Task<DeletionResult> DeleteAsync(Guid itemId, Guid versionId, DeleteLibraryFile accepted, CancellationToken ct)
    {
        var preview = await PreviewDeletionAsync(itemId, versionId, ct);
        return accepted.LinkTarget == preview.LinkTarget
            ? await DeleteAsync(preview.Deletion, accepted.Torrents, accepted.OtherLinks)
            : throw new ApiException(ErrorCode.LibraryChanged);
    }

    private LibraryMovieView Show(JellyfinMovie movie) => new(
        Guid.Parse(movie.Id),
        movie.Name,
        movie.ProductionYear,
        string.IsNullOrEmpty(movie.ProviderIds.Imdb) ? null : movie.ProviderIds.Imdb,
        int.TryParse(movie.ProviderIds.Tmdb, out var tmdbId) ? tmdbId : null,
        Show(movie.MediaSources));
}
