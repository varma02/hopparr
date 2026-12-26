using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Library;

/// <summary>What movies and series have in common: the files behind Jellyfin's items, and how these are deleted.</summary>
/// <param name="library">The folder of this kind.</param>
/// <param name="folders">Both, because a torrent can have links from either.</param>
public abstract class LibraryFiles(
    JellyfinClient jellyfin, LibraryFolder library, LibraryFolders folders, QBittorrentClient qBittorrent, ITorrentSite site, ILogger logger)
{
    /// <summary>Jellyfin takes about 3 ms per movie to put its media streams together, so they are never loaded for all.</summary>
    protected const int PageSize = 50;

    protected JellyfinClient Jellyfin { get; } = jellyfin;

    public static bool IsChangeable(LibraryFileKind kind) => kind is LibraryFileKind.Link or LibraryFileKind.BrokenLink or LibraryFileKind.RealFile;

    protected static void RequireChangeable(LibraryVersion version)
    {
        if (!IsChangeable(version.Kind)) throw new ApiException(ErrorCode.LibraryFileUntouchable);
    }

    /// <summary>What deleting these videos together would do, as things are now.</summary>
    protected Task<DeletionPreview> PreviewDeletionAsync(IReadOnlyList<string> paths, CancellationToken ct) =>
        PreviewDeletionAsync(paths.SelectMany(library.WithSubtitles).Distinct().ToList(), paths, ct);

    /// <param name="files">All that go.</param>
    /// <param name="videos">Those whose torrents can go, too.</param>
    private async Task<DeletionPreview> PreviewDeletionAsync(IReadOnlyList<string> files, IReadOnlyList<string> videos, CancellationToken ct)
    {
        var data = videos.Select(p => LibraryFolder.TargetOf(p) ?? p).ToList();
        var torrents = new List<LibraryTorrent>();
        var torrentPaths = new HashSet<string>();
        foreach (var torrent in (await qBittorrent.GetAllAsync(ct)).Where(t => data.Exists(t.MayContain)))
        {
            var pathsInTorrent = await qBittorrent.GetPathsAsync(torrent, ct);
            if (!data.Exists(pathsInTorrent.Contains)) continue;
            torrentPaths.UnionWith(pathsInTorrent);
            var seedTimeLeft = site.RequiredSeedTime(torrent.DownloadedBytes, torrent.Ratio) - torrent.SeedingTime;
            torrents.Add(new LibraryTorrent(torrent.Hash, torrent.Name, Math.Max(0, (long)seedTimeLeft.TotalSeconds)));
        }
        var otherLinks = folders.All.SelectMany(f => f.LinksTo(torrentPaths)).Except(files).ToList();
        return new DeletionPreview(files, torrents, otherLinks);
    }

    /// <summary>What deleting these files of a movie or series would do, as things are now.</summary>
    /// <param name="paths">Null for all, with the folders.</param>
    public async Task<MediaDeletionPreview> PreviewDeletionAsync(PresentMedia media, IReadOnlyList<string>? paths, CancellationToken ct)
    {
        var known = media.Files.ToDictionary(f => f.Path);
        List<string> files, videos;
        if (paths is null)
        {
            // In a folder that stays, these are only the videos and their subtitles. A link to a folder goes, and not what is in it.
            files = media.Files.Where(f => IsChangeable(f.Kind) || (f.Kind == LibraryFileKind.Folder && LibraryFolder.TargetOf(f.Path) is not null)).Select(f => f.Path).ToList();
            videos = files;
        }
        else
        {
            var chosen = paths.Distinct().Select(p => known.GetValueOrDefault(p) ?? throw new ApiException(ErrorCode.LibraryChanged)).ToList();
            if (!chosen.TrueForAll(f => IsChangeable(f.Kind))) throw new ApiException(ErrorCode.LibraryFileUntouchable);
            videos = chosen.Where(IsVideo).Select(f => f.Path).ToList();
            files = videos.SelectMany(library.WithSubtitles).Union(chosen.Select(f => f.Path)).ToList();
        }
        if (files.Count == 0) throw new ApiException(ErrorCode.LibraryFileUntouchable);
        var preview = await PreviewDeletionAsync(files, videos, ct);
        return new MediaDeletionPreview(
            preview.Files, files.Where(f => known.TryGetValue(f, out var file) && IsVideo(file) && file.Kind == LibraryFileKind.RealFile).ToList(), preview.Torrents, preview.OtherLinks);

        static bool IsVideo(MediaFile file) => file.Video is not null || TorrentContent.IsVideo(file.Path);
    }

    /// <summary>Deletes them, unless something is not as the admin saw it in the preview.</summary>
    public async Task<DeletionResult> DeleteAsync(PresentMedia media, DeleteMediaFiles accepted, CancellationToken ct)
    {
        var preview = await PreviewDeletionAsync(media, accepted.Paths, ct);
        if (!preview.Files.ToHashSet().SetEquals(accepted.Files) || !preview.RealVideos.ToHashSet().SetEquals(accepted.RealVideos)) throw new ApiException(ErrorCode.LibraryChanged);
        return await DeleteAsync(
            new DeletionPreview(preview.Files, preview.Torrents, preview.OtherLinks), accepted.Torrents, accepted.OtherLinks,
            accepted.Paths is null ? media.Folders.Where(f => f.Obstacle is null).Select(f => f.Path).ToList() : []);
    }

    /// <summary>Deletes what a preview says, unless the admin saw other torrents or links.</summary>
    /// <param name="torrents">Empty to keep them. The other links are ignored then.</param>
    /// <param name="whole">Folders that go as well, however deep the files in them are.</param>
    protected async Task<DeletionResult> DeleteAsync(
        DeletionPreview preview, IReadOnlyList<string> torrents, IReadOnlyList<string> otherLinks, IReadOnlyList<string>? whole = null)
    {
        var withTorrents = torrents.Count > 0;
        if (withTorrents
            && (!preview.Torrents.Select(t => t.Hash).ToHashSet().SetEquals(torrents) || !preview.OtherLinks.ToHashSet().SetEquals(otherLinks)))
        {
            throw new ApiException(ErrorCode.LibraryChanged);
        }

        // From here on it is finished even if the admin closes the page. The torrents go first: if something fails
        // after that, the videos are still listed, with broken links, and can be deleted again.
        foreach (var torrent in torrents)
            await qBittorrent.RemoveAsync(torrent, deleteFiles: true, CancellationToken.None);
        var deleted = withTorrents ? preview.Files.Concat(preview.OtherLinks).ToList() : preview.Files;
        var left = Delete(deleted, whole ?? []);
        foreach (var path in folders.All.Select(f => deleted.FirstOrDefault(f.Contains)).OfType<string>())
            await TellJellyfinAsync(path);
        return new DeletionResult(deleted, left);
    }

    /// <summary>The torrents that have these videos.</summary>
    public async Task<IReadOnlyList<string>> FindTorrentsAsync(IReadOnlyList<string> videos, CancellationToken ct) =>
        (await PreviewDeletionAsync(videos, ct)).Torrents.Select(t => t.Hash).ToList();

    /// <summary>Removes old versions for a better one. Their torrents stay, and so does what Hopparr cannot delete.</summary>
    public async Task ReplaceAsync(IReadOnlyList<string> videos, CancellationToken ct)
    {
        var old = videos.Select(library.Current).Where(path => IsChangeable(library.KindOf(path))).ToList();
        if (old.Count > 0) await DeleteAsync(await PreviewDeletionAsync(old, ct), torrents: [], otherLinks: []);
    }

    /// <summary>Takes back what an import linked. Does nothing when the video is no longer a link to that download.</summary>
    public async Task UnlinkAsync(string videoPath, string target)
    {
        // Another request can have renamed the folder a moment ago.
        videoPath = library.Current(videoPath);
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

    private IReadOnlyList<string> Delete(IReadOnlyList<string> files, IReadOnlyList<string> whole)
    {
        try
        {
            var left = folders.All.SelectMany(f => f.Delete(files.Where(f.Contains).ToList())).ToList();
            foreach (var folder in whole.Where(Directory.Exists)) LibraryFolder.DeleteEmpty(folder);
            return left.Where(path => File.Exists(path) || Directory.Exists(path)).ToList();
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
            await Jellyfin.ScanLibraryOfAsync(path, CancellationToken.None);
        }
        catch (Exception e) when (ServiceFailure.Is(e, CancellationToken.None))
        {
            logger.LogWarning("Jellyfin was not told about '{Path}': {Reason}", path, e.Message);
        }
    }

    protected IReadOnlyList<LibraryVersion> Show(IEnumerable<JellyfinMediaSource> versions) => versions.Select(source =>
    {
        var path = library.Current(source.Path);
        return new LibraryVersion(
            Guid.Parse(source.Id),
            path,
            library.KindOf(path),
            source.Size,
            source.MediaStreams.FirstOrDefault(s => s.Type == "Video") is { } video ? QualityResolver.ResolutionOf(video.Width, video.Height) : null,
            Languages(source, "Audio"),
            Languages(source, "Subtitle"));
    }).ToList();

    private static IReadOnlyList<string> Languages(JellyfinMediaSource source, string type) => source.MediaStreams
        .Where(s => s.Type == type && !s.IsForced && s.Language is not (null or "" or "und"))
        .Select(s => Subtitle.LanguageCode(s.Language!) ?? s.Language!)
        .Distinct()
        .ToList();
}
