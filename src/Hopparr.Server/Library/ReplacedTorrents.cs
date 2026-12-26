using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Library;

/// <summary>Torrents whose videos the library has from elsewhere now. They are deleted when they have done their part for the site.</summary>
public sealed class ReplacedTorrents(
    ITorrentSite rules, QBittorrentClient qBittorrent, JellyfinClient jellyfin, LibraryFolders folders, ILogger<ReplacedTorrents> logger)
{
    /// <param name="library">The one that had its videos.</param>
    /// <returns>Whether it is settled: it is deleted, or the library needs it all the same.</returns>
    public async Task<bool> TryDeleteAsync(TorrentStatus torrent, LibraryFolder library, CancellationToken ct)
    {
        if (torrent.SeedingTime < rules.RequiredSeedTime(torrent.DownloadedBytes, torrent.Ratio) && !await qBittorrent.IsUnregisteredAsync(torrent.Hash, ct))
            return false;
        if (!library.HasContent || await IsDiskMissingAsync(ct)) return false;
        if ((await GetLinkedFilesAsync(torrent, ct)).Count > 0) return true;

        logger.LogInformation("'{Name}' has been replaced and is deleted", torrent.Name);
        await qBittorrent.RemoveAsync(torrent.Hash, deleteFiles: true, ct);
        return true;
    }

    /// <summary>
    /// Whether a library is empty although Jellyfin has something there. While its disk is not mounted, nobody can tell what is still
    /// needed. One that is not used is empty as well.
    /// </summary>
    public async Task<bool> IsDiskMissingAsync(CancellationToken ct)
    {
        var empty = folders.All.Where(f => !f.HasContent).ToList();
        if (empty.Count == 0) return false;
        var known = (await jellyfin.GetLibraryAsync(ct)).Paths.Concat((await jellyfin.GetSeriesAsync(ct)).All.Select(s => s.Path).OfType<string>());
        return known.Any(path => empty.Exists(f => f.Contains(path)));
    }

    /// <summary>The videos of a torrent that either library links to.</summary>
    public async Task<IReadOnlySet<string>> GetLinkedFilesAsync(TorrentStatus torrent, CancellationToken ct)
    {
        var paths = await qBittorrent.GetPathsAsync(torrent, ct);
        return folders.All.SelectMany(f => f.LinksTo(paths)).Select(link => LibraryFolder.TargetOf(link)!).Where(t => !Subtitle.IsSubtitle(t)).ToHashSet();
    }
}
