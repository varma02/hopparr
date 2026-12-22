using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>GET /api/admin/requests?lang=hu returns all requests, newest first.</summary>
/// <remarks>
/// POST /api/admin/requests/{id}/approve starts the search; POST /api/admin/requests/{id}/deny closes a request that is
/// waiting for approval, not found or failed, and takes a <see cref="DenyRequest"/> or no body. Both answer with this type.
/// </remarks>
/// <param name="Requesters">Who made the request, and then who joined it.</param>
/// <param name="Failure">Set exactly when the status is Failed.</param>
/// <param name="ImportFailure">Why the import failed; set exactly when the failure is ImportFailed.</param>
/// <param name="FailureDetail">Technical text for the admin, not translated.</param>
/// <param name="Replaces">The library file that this release takes the place of; null for a movie that is new.</param>
public sealed record AdminRequestView(
    RequestView Request,
    IReadOnlyList<Requester> Requesters,
    string? TorrentName,
    FailureReason? Failure,
    ImportFailure? ImportFailure,
    string? FailureDetail,
    string? Replaces);

public sealed record Requester(Guid UserId, string UserName);

/// <param name="Reason">Shown to the requesters. Up to 500 characters; null or empty for none.</param>
public sealed record DenyRequest(string? Reason);

[JsonConverter(typeof(JsonStringEnumConverter<FailureReason>))]
public enum FailureReason
{
    /// <summary>qBittorrent keeps refusing the torrent.</summary>
    QBittorrentRefused,

    /// <summary>The torrent is no longer in qBittorrent.</summary>
    TorrentMissing,

    /// <summary>qBittorrent reports an error or missing files.</summary>
    TorrentBroken,
    ImportFailed,
    Unexpected,
}

[JsonConverter(typeof(JsonStringEnumConverter<ImportFailure>))]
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

/// <summary>
/// GET /api/admin/movies/{tmdbId}/releases searches the site for any movie, requested or not. Acceptable releases come
/// first, best first.
/// </summary>
/// <param name="Rejections">Empty when Hopparr could pick this release by itself.</param>
/// <param name="DetailsUrl">The torrent's page on the site.</param>
/// <param name="IsInLibrary">Only when searching for a movie of the library: this is the release that it has already.</param>
public sealed record ReleaseView(
    string TorrentId,
    string Name,
    Quality Quality,
    IReadOnlyCollection<string> AudioLanguages,
    IReadOnlyCollection<string> SubtitleLanguages,
    long SizeBytes,
    int Seeders,
    IReadOnlyList<RejectionReason> Rejections,
    Uri DetailsUrl,
    DateTimeOffset UploadedAt,
    bool IsInLibrary);

/// <summary>
/// POST /api/admin/movies/{tmdbId}/download?lang=hu downloads this release for the movie's active request, or for a new
/// request of the admin when there is none. Answers with an <see cref="AdminRequestView"/>.
/// </summary>
public sealed record DownloadRelease(string TorrentId, string Name);

/// <summary>GET and PUT /api/admin/settings. A profile that contradicts itself, such as a minimum size above the maximum, is InvalidInput.</summary>
/// <param name="GlobalLimit">For users without their own setting; null means unlimited.</param>
/// <param name="RetryHours">How long to wait before searching again for a movie that was not found.</param>
/// <param name="AlertLanguage">Of the Discord messages: the name of one of the files in translations/.</param>
/// <param name="DenialDays">
/// For how long nobody can request a movie after a request for it was denied; null means forever. It also applies to earlier
/// denials. An admin can still download the movie.
/// </param>
public sealed record ServerSettings(
    QualityProfile Profile, RequestLimit? GlobalLimit, int RetryHours, string AlertLanguage = "hu", int? DenialDays = 90)
{
    public static ServerSettings Default { get; } = new(QualityProfile.Default, GlobalLimit: null, RetryHours: 6);
}

public sealed record RequestLimit(int Movies, int Days);

/// <summary>GET /api/admin/users/limits lists the users that differ from the global limit; PUT /api/admin/users/limits sets one.</summary>
/// <param name="Limit">Set exactly when the mode is Custom.</param>
public sealed record UserLimit(Guid UserId, UserLimitMode Mode, RequestLimit? Limit);

[JsonConverter(typeof(JsonStringEnumConverter<UserLimitMode>))]
public enum UserLimitMode { Global, Custom, Unlimited, Blocked }

/// <summary>GET /api/admin/site.</summary>
/// <param name="UserName">Null while no user name and password are set. The password is never returned.</param>
public sealed record SiteView(string Id, SiteStatus Status, string? UserName);

/// <summary>PUT /api/admin/site/credentials. Answers with a <see cref="SiteView"/>. This does not log in.</summary>
public sealed record SiteCredentials(string UserName, string Password)
{
    public override string ToString() => UserName;
}

[JsonConverter(typeof(JsonStringEnumConverter<SiteStatus>))]
public enum SiteStatus { Ok, LoginRequired, LayoutChanged }

/// <summary>POST /api/admin/site/login.</summary>
public sealed record SiteLogin(string? TwoFactorCode);

/// <summary>GET /api/admin/library checks now whether downloads can be linked into the library.</summary>
/// <param name="Detail">Technical text for the admin, not translated. Null when all is well.</param>
public sealed record LibraryView(LibraryCheckStatus Status, string? Detail);

[JsonConverter(typeof(JsonStringEnumConverter<LibraryCheckStatus>))]
public enum LibraryCheckStatus { Ok, Missing, DownloadsNotReadable, CannotLink }

/// <summary>GET /api/admin/discord. POST /api/admin/discord/test sends a test message and takes no body.</summary>
public sealed record DiscordView(bool IsWebhookSet);

/// <summary>PUT /api/admin/discord. Answers with a <see cref="DiscordView"/>; the address is never returned.</summary>
/// <param name="WebhookUrl">https://discord.com/api/webhooks/... Null or empty removes it.</param>
public sealed record DiscordSettings(string? WebhookUrl);

/// <summary>
/// GET /api/admin/library/movies?q=...&amp;sort=Title&amp;start=0 returns up to 50 of the movies that Jellyfin has, starting with
/// this position. Without q these are all movies; an IMDb ID or address finds that movie.
/// </summary>
/// <remarks>
/// GET /api/admin/library/movies/{itemId}/releases searches the site for one of them and returns <see cref="ReleaseView"/>s.
/// POST /api/admin/library/movies/{itemId}/versions/{versionId}/replace?lang=hu takes a <see cref="DownloadRelease"/> and
/// answers with an <see cref="AdminRequestView"/>: the release is downloaded like any request, and then takes the place of this
/// version, which can be played until then. Both fail with MovieNotIdentified when Jellyfin has no ID for the movie.
/// </remarks>
/// <param name="Total">On all pages.</param>
public sealed record LibraryPage(IReadOnlyList<LibraryMovieView> Movies, int Total);

/// <summary>By title, by when it was added (latest first), or by the movie's year.</summary>
public enum LibrarySort { Title, TitleDescending, Added, Newest, Oldest }

/// <param name="Title">As Jellyfin shows it, whatever the language of the UI.</param>
/// <param name="Versions">Usually one.</param>
public sealed record LibraryMovieView(
    Guid ItemId,
    string Title,
    int? Year,
    string? ImdbId,
    int? TmdbId,
    IReadOnlyList<LibraryVersion> Versions);

/// <param name="Height">Of the picture, in pixels. Jellyfin's knowledge, like the size and the languages.</param>
/// <param name="SubtitleLanguages">Without forced subtitles.</param>
public sealed record LibraryVersion(
    Guid VersionId,
    string Path,
    LibraryFileKind Kind,
    long? SizeBytes,
    int? Height,
    IReadOnlyList<string> AudioLanguages,
    IReadOnlyList<string> SubtitleLanguages);

/// <summary>What Hopparr finds at the path of a library video. Only a link, a broken link or a real file can be replaced or deleted.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LibraryFileKind>))]
public enum LibraryFileKind
{
    Link,

    /// <summary>A link whose target is gone. Jellyfin still lists the movie but cannot play it.</summary>
    BrokenLink,

    /// <summary>The library holds the movie's data itself, so deleting it loses the data.</summary>
    RealFile,

    /// <summary>Jellyfin lists it, but there is nothing at its path.</summary>
    Missing,

    /// <summary>Not in Hopparr's library folder.</summary>
    OutsideLibrary,

    /// <summary>In a folder that is a link, so the files in it are really those of a download.</summary>
    InLinkedFolder,

    /// <summary>A DVD or Blu-ray folder.</summary>
    Folder,
}

/// <summary>
/// GET /api/admin/library/movies/{itemId}/versions/{versionId}/deletion tells what deleting this version would do. It
/// changes nothing.
/// </summary>
/// <param name="LinkTarget">The file the library entry points to, which stays unless its torrent is deleted too. Null when the
/// library holds the data itself, which is then lost.</param>
/// <param name="Files">The library entry: the video and its subtitles.</param>
/// <param name="Torrents">Those in qBittorrent that have this file. Usually one, or none.</param>
/// <param name="OtherLinks">The other library links into these torrents. They are deleted together with the torrents, because
/// they would not work any more.</param>
public sealed record DeletionPreview(
    string Path,
    string? LinkTarget,
    IReadOnlyList<string> Files,
    IReadOnlyList<LibraryTorrent> Torrents,
    IReadOnlyList<string> OtherLinks);

/// <param name="RequiredSeedSeconds">How much longer it has to seed by the site's rule; 0 when it has done its part. Hopparr
/// cannot tell whether a torrent is from the site, and for others this means nothing.</param>
public sealed record LibraryTorrent(string Hash, string Name, long RequiredSeedSeconds);

/// <summary>
/// POST /api/admin/library/movies/{itemId}/versions/{versionId}/deletion deletes this version. Answers with a
/// <see cref="DeletionResult"/>. The call repeats what the preview said and the admin accepted; when that is no longer true, it
/// fails with LibraryChanged and deletes nothing.
/// </summary>
/// <param name="LinkTarget">From the preview, null included.</param>
/// <param name="Torrents">Empty to delete only the library entry. The hashes of all torrents in the preview to delete these with
/// their files as well.</param>
/// <param name="OtherLinks">All from the preview when torrents are deleted; else ignored.</param>
public sealed record DeleteLibraryFile(string? LinkTarget, IReadOnlyList<string> Torrents, IReadOnlyList<string> OtherLinks);

/// <param name="Deleted">Library files and links.</param>
/// <param name="LeftBehind">What else is in their folders, such as pictures or another version. Empty folders are deleted.</param>
public sealed record DeletionResult(IReadOnlyList<string> Deleted, IReadOnlyList<string> LeftBehind);
