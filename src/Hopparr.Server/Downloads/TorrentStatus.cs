namespace Hopparr.Server.Downloads;

/// <param name="SavePath">The folder with the torrent's files once it is complete.</param>
/// <param name="Progress">0 to 1, of the wanted files, like <paramref name="State"/>.</param>
/// <param name="Eta">Time until the download completes. Null while unknown and once it is complete.</param>
/// <param name="ContentPath">The torrent's file or folder, as qBittorrent sees it.</param>
/// <param name="Ratio">Infinity when something was uploaded without downloading anything.</param>
/// <param name="SeedingTime">Without the time in which it downloaded more files.</param>
/// <param name="SizeBytes">Of the wanted files, in whole pieces.</param>
/// <param name="IsInOrder">Its files are downloaded from the beginning on, with their ends first, as players need them.</param>
public sealed record TorrentStatus(
    string Hash,
    string Name,
    string SavePath,
    TorrentState State,
    double Progress,
    TimeSpan? Eta,
    long DownloadBytesPerSecond,
    string ContentPath,
    long DownloadedBytes,
    TimeSpan SeedingTime,
    double Ratio,
    long SizeBytes,
    DateTimeOffset AddedAt,
    bool IsInOrder)
{
    /// <summary>
    /// False when a file is certainly not in this torrent. A torrent with several files and no folder of its own has the
    /// whole downloads folder as its content.
    /// </summary>
    public bool MayContain(string filePath) => filePath == ContentPath || filePath.StartsWith(ContentPath + "/", StringComparison.Ordinal);
}

/// <param name="Name">The path in the torrent, with its folder.</param>
/// <param name="Path">The absolute path once the torrent is complete, as qBittorrent sees it.</param>
/// <param name="Progress">0 to 1. A file that is not wanted can have some, because pieces reach into the files next to them.</param>
public sealed record TorrentFile(string Name, string Path, long SizeBytes, double Progress, FilePriority Priority)
{
    /// <summary>False when it is not downloaded.</summary>
    public bool IsWanted => Priority != FilePriority.None;
}

/// <summary>How soon a file is downloaded, with qBittorrent's numbers.</summary>
public enum FilePriority
{
    None = 0,
    Normal = 1,
    High = 6,
    Maximum = 7,
}

public enum TorrentState
{
    Downloading,

    /// <summary>Downloading, but no peer is sending data.</summary>
    Stalled,

    /// <summary>Someone stopped it in qBittorrent before it finished.</summary>
    Stopped,

    /// <summary>qBittorrent is verifying or moving the files, so they must not be used yet.</summary>
    Checking,

    /// <summary>All data of the wanted files is there and in its final place, whether or not it is seeding now.</summary>
    Complete,

    MissingFiles,
    Error,
}
