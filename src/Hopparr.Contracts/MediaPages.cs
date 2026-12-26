namespace Hopparr.Contracts;

/// <summary>Which movie or series is meant. At least one is set.</summary>
/// <param name="Id">Of TMDB for a movie and of TVDB for a series. It wins, because Jellyfin gives a renamed one a new item.</param>
/// <param name="ItemId">In Jellyfin, for what has no such ID.</param>
public sealed record MediaKey(int? Id, Guid? ItemId);

/// <summary>
/// GET /api/admin/media/movies?id=1&amp;itemId=...&amp;lang=hu, or /media/series, returns all about a movie or series, whether or not it
/// is in the library. When TMDB or TVDB does not answer, it says what Jellyfin knows.
/// </summary>
/// <param name="Items">In Jellyfin. Empty when it is not in the library, several when it has several folders.</param>
/// <param name="Files">Everything in the folders, and what else Jellyfin has of it.</param>
public sealed record MediaPage(MediaInfo Info, IReadOnlyList<Guid> Items, IReadOnlyList<MediaFolder> Folders, IReadOnlyList<MediaFile> Files);

/// <param name="Id">As in the <see cref="MediaKey"/>. Null when nobody knows it.</param>
/// <param name="RuntimeMinutes">Of a movie, or usually of an episode.</param>
/// <param name="Genres">A movie's are in the language that was asked for, a series' in English.</param>
public sealed record MediaInfo(
    int? Id, string? ImdbId, string Title, string? OriginalTitle, int? Year, string? Overview, int? RuntimeMinutes, IReadOnlyList<string> Genres,
    string? PosterUrl);

/// <param name="Obstacle">Why it is not removed as a whole. Then only the videos and their subtitles are.</param>
public sealed record MediaFolder(string Path, FolderObstacle? Obstacle);

/// <param name="SizeBytes">Of what a link leads to. Null when that is gone.</param>
/// <param name="Season">Of a series; 0 for specials. Null for what belongs to no season.</param>
/// <param name="Video">What Jellyfin knows about it. Null for other files.</param>
/// <param name="Episodes">In this video.</param>
/// <param name="Title">Of the episode.</param>
public sealed record MediaFile(
    string Path, LibraryFileKind Kind, long? SizeBytes, int? Season, LibraryVersion? Video, IReadOnlyList<int> Episodes, string? Title);

/// <summary>
/// POST /api/admin/media/movies/deletion-preview, or /media/series, tells what deleting these files would do. It changes nothing and
/// answers with a <see cref="MediaDeletionPreview"/>.
/// </summary>
/// <param name="Paths">Of the <see cref="MediaFile"/>s. A video goes with its subtitles. Null for all, with the folders.</param>
public sealed record MediaFiles(MediaKey Media, IReadOnlyList<string>? Paths);

/// <param name="RealVideos">Those that are no links, so deleting them loses them.</param>
public sealed record MediaDeletionPreview(
    IReadOnlyList<string> Files, IReadOnlyList<string> RealVideos, IReadOnlyList<LibraryTorrent> Torrents, IReadOnlyList<string> OtherLinks);

/// <summary>
/// POST /api/admin/media/movies/deletion, or /media/series, deletes them and answers with a <see cref="DeletionResult"/>. The call repeats
/// what the preview said; when that is no longer true, it fails with LibraryChanged and deletes nothing.
/// </summary>
/// <param name="RealVideos">All from the preview, because a link can have become a real file since.</param>
/// <param name="Torrents">All hashes of the preview to delete these with their files, or none.</param>
/// <param name="OtherLinks">All from the preview when torrents are deleted; else ignored.</param>
public sealed record DeleteMediaFiles(
    MediaKey Media, IReadOnlyList<string>? Paths, IReadOnlyList<string> Files, IReadOnlyList<string> RealVideos, IReadOnlyList<string> Torrents,
    IReadOnlyList<string> OtherLinks);
