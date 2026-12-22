namespace Hopparr.Server.Library;

/// <summary>The movie was not imported, and the library is unchanged unless the reason is <see cref="ImportFailure.FileSystem"/>.</summary>
public sealed class ImportException(ImportFailure reason, string detail, Exception? inner = null) : Exception(detail, inner)
{
    public ImportFailure Reason { get; } = reason;
}

public enum ImportFailure
{
    /// <summary>
    /// Hopparr sees nothing at the path qBittorrent reports. Most likely the downloads folder is not mounted
    /// at the same path in both containers.
    /// </summary>
    ContentMissing,
    NoVideo,

    /// <summary>Several videos of similar size: a movie split into parts, or a pack of movies.</summary>
    SeveralVideos,
    RarArchive,
    DiscFolder,
    DiscImage,

    /// <summary>The library already has other files for this movie. Only a replace may touch them.</summary>
    AlreadyInLibrary,

    /// <summary>The movie's library folder is itself a symlink, so changing files in it would change what it points to.</summary>
    LinkedFolder,

    /// <summary>Any other disk error, such as missing permissions or a full disk.</summary>
    FileSystem,
}
