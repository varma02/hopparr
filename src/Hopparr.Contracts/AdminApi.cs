using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>
/// GET /api/admin/requests?lang=hu&amp;finished=50 returns every request that is still open or keeps its movie from being
/// requested, and this many of the others: those that are Ready, or Denied without a <see cref="RequestView.Block"/>.
/// </summary>
/// <param name="Requests">Newest first.</param>
/// <param name="HasMore">Whether there are more finished ones.</param>
public sealed record AdminRequests(IReadOnlyList<AdminRequestView> Requests, bool HasMore);

/// <summary>A request as admins see it.</summary>
/// <remarks>
/// All of these answer with this type. They are WrongStatus when the request's status does not allow them.
/// <list type="bullet">
/// <item>POST /api/admin/requests/{id}/approve starts the automatic search of a request that is waiting for approval, stopped or
/// failed.</item>
/// <item>POST /api/admin/requests/{id}/deny closes a request that is waiting for approval, not found, stopped or failed. It takes
/// a <see cref="DenyRequest"/> or no body.</item>
/// <item>POST /api/admin/requests/{id}/allow lets a denied movie be requested again before its time is over. The request stays
/// denied, without its <see cref="RequestView.Block"/>.</item>
/// <item>POST /api/admin/requests/{id}/pause and /resume are for a download.</item>
/// <item>POST /api/admin/requests/{id}/stop ends a download: the torrent is removed from qBittorrent, and the request becomes
/// Stopped. It takes a <see cref="StopDownload"/>.</item>
/// </list>
/// </remarks>
/// <param name="Requesters">Who made the request, and then who joined it.</param>
/// <param name="Failure">Set exactly when the status is Failed.</param>
/// <param name="ImportFailure">Why the import failed; set exactly when the failure is ImportFailed.</param>
/// <param name="FailureDetail">Technical text for the admin, not translated.</param>
/// <param name="TorrentHash">Set once qBittorrent has the torrent, for <see cref="DownloadedVideo"/>.</param>
/// <param name="SizeBytes">Of the whole torrent. Only while downloading.</param>
/// <param name="IsExtra">Another version of a movie that is in the library or downloading already, picked by an admin.</param>
public sealed record AdminRequestView(
    RequestView Request,
    IReadOnlyList<Requester> Requesters,
    string? TorrentName,
    FailureReason? Failure,
    ImportFailure? ImportFailure,
    string? FailureDetail,
    string? TorrentHash,
    long? SizeBytes,
    bool IsExtra);

public sealed record Requester(Guid UserId, string UserName);

/// <param name="Reason">Shown to the requesters. Up to 500 characters; null or empty for none.</param>
public sealed record DenyRequest(string? Reason);

/// <param name="DeleteFiles">Whether to delete what was downloaded so far. If it stays, the same release continues from there.</param>
public sealed record StopDownload(bool DeleteFiles);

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

    /// <summary>The movie's library folder is itself a symlink, so changing files in it would change what it points to.</summary>
    LinkedFolder,

    /// <summary>Any other disk error, such as missing permissions or a full disk.</summary>
    FileSystem,
}

/// <summary>
/// GET /api/admin/movies/{tmdbId}/releases searches the site for any movie, whether or not it is requested or in the library.
/// Acceptable releases come first, best first. With ?q=... the site is searched for that text instead of for the movie, for a
/// release that is not named or marked as expected.
/// </summary>
/// <param name="Copy">The library's version that was downloaded from this release; null when there is none.</param>
public sealed record MovieReleaseView(ReleaseView Release, LibraryCopy? Copy);

/// <summary>What the site and the profile say about a release.</summary>
/// <param name="Rejections">Empty when Hopparr could pick this release by itself.</param>
/// <param name="DetailsUrl">The torrent's page on the site.</param>
/// <param name="IsAudioGuessed">The release has no readable tech info, so the audio languages are only a guess from its name.</param>
/// <param name="IsDownloading">A request is downloading this release for this movie or season now.</param>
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
    bool IsAudioGuessed,
    bool IsDownloading);

/// <summary>Identifies a version for the deletion endpoints below.</summary>
public sealed record LibraryCopy(Guid ItemId, Guid VersionId);

/// <summary>
/// GET /api/admin/movies?q=...&amp;lang=hu finds movies by title, or by an IMDb ID or address: also those that are not released or
/// are in the library.
/// </summary>
public sealed record AdminMovie(
    int TmdbId, string? ImdbId, string Title, string OriginalTitle, int Year, string? PosterUrl, bool IsInLibrary);

/// <summary>GET /api/admin/downloads returns every torrent in qBittorrent, newest first, whoever added it.</summary>
public sealed record DownloadView(string Hash, string Name, long SizeBytes, double Progress);

/// <summary>GET /api/admin/downloads/{hash}/videos returns the torrent's videos, largest first.</summary>
/// <param name="Path">In the torrent.</param>
public sealed record DownloadedVideo(string Path, long SizeBytes);

/// <summary>
/// POST /api/admin/movies/{tmdbId}/import?lang=hu puts this file of a torrent in qBittorrent into the library as this movie, once
/// it is complete. It is used for the movie's request like a <see cref="DownloadRelease"/>. Answers with an
/// <see cref="AdminRequestView"/>.
/// </summary>
/// <param name="Path">One of the <see cref="DownloadedVideo"/>s.</param>
public sealed record ImportVideo(string Hash, string Path);

/// <summary>
/// POST /api/admin/movies/{tmdbId}/download?lang=hu downloads this release for the movie's active request, or for a new
/// request of the admin when there is none. When that request is downloading already, or the movie is in the library, the release
/// becomes another version of the movie. Answers with an <see cref="AdminRequestView"/>.
/// </summary>
public sealed record DownloadRelease(string TorrentId, string Name);

/// <summary>
/// GET /api/admin/settings. PATCH /api/admin/settings takes an object with only the settings to change, where null is a value like any other,
/// and answers with all of them. A profile that contradicts itself, such as a minimum size above the maximum, is InvalidInput, and nothing is
/// changed then.
/// </summary>
/// <param name="GlobalLimit">For users without their own setting; null means unlimited.</param>
/// <param name="RetryHours">How long to wait before searching again for a movie that was not found.</param>
/// <param name="AlertLanguage">Of the Discord messages: the name of one of the files in translations/.</param>
/// <param name="DenialDays">
/// For how long nobody can request a movie after a request for it was denied; null means forever. It also applies to earlier
/// denials. An admin can still download the movie.
/// </param>
/// <param name="WatchablePercent">
/// From how much of the file on a movie can be watched while it still downloads, 1 to 99; null means only when it is complete.
/// </param>
public sealed record ServerSettings(
    QualityProfile Profile,
    RequestLimit? GlobalLimit,
    int RetryHours,
    string AlertLanguage = "hu",
    int? DenialDays = 90,
    int? WatchablePercent = 30)
{
    /// <summary>For series. Its sizes are for one episode.</summary>
    public QualityProfile SeriesProfile { get; init; } = QualityProfile.SeriesDefault;

    /// <summary>Like <see cref="GlobalLimit"/>, for seasons.</summary>
    public RequestLimit? GlobalSeriesLimit { get; init; }

    /// <summary>Discord is told about an episode that is still missing this long after it aired. At least 1.</summary>
    public int MissingEpisodeDays { get; init; } = 1;

    /// <summary>
    /// Whether a complete torrent that is given more files also gets a peer that nobody can reach. qBittorrent 5.2 sometimes does not
    /// connect again to the seeds that it knows, for up to half an hour, and any new peer makes it do so.
    /// </summary>
    public bool AddsUnreachablePeer { get; init; }

    public static ServerSettings Default { get; } = new(QualityProfile.Default, GlobalLimit: null, RetryHours: 6);
}

/// <param name="Count">Of movies or of seasons.</param>
public sealed record RequestLimit(int Count, int Days);

/// <summary>
/// GET /api/admin/users/limits returns all limits. PUT /api/admin/users/limits saves limits, all of them or none, and answers like GET.
/// </summary>
public sealed record RequestLimits(KindLimits Movies, KindLimits Series);

/// <summary>The limits for movies, or for series, which are counted in seasons.</summary>
/// <param name="Global">For users without their own setting; null means unlimited.</param>
/// <param name="Users">
/// GET lists the users that differ from the global limit. PUT changes only the users that are listed; the mode Global makes one follow the
/// global limit again.
/// </param>
public sealed record KindLimits(RequestLimit? Global, IReadOnlyList<UserLimit> Users);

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

/// <summary>GET /api/admin/library checks now whether downloads can be linked into the libraries: the movies' and the series'.</summary>
/// <param name="Detail">Technical text for the admin, not translated. Null when all is well.</param>
/// <param name="Folder">The library that the status is about when it is not Ok; the movies' when both are broken.</param>
public sealed record LibraryView(LibraryCheckStatus Status, string? Detail, string? Folder = null);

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

/// <param name="Resolution">
/// 2160, 1080, 720, or 480 for anything lower, as releases are named: a wide movie of 1280x690 is 720. From what Jellyfin knows,
/// like the size and the languages.
/// </param>
/// <param name="SubtitleLanguages">Without forced subtitles.</param>
public sealed record LibraryVersion(
    Guid VersionId,
    string Path,
    LibraryFileKind Kind,
    long? SizeBytes,
    int? Resolution,
    IReadOnlyList<string> AudioLanguages,
    IReadOnlyList<string> SubtitleLanguages);

/// <summary>What Hopparr finds at the path of a library video. Only a link, a broken link or a real file can be deleted.</summary>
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
public sealed record VersionDeletionPreview(string Path, string? LinkTarget, DeletionPreview Deletion);

/// <summary>What a deletion takes with it.</summary>
/// <param name="Files">The library entries: the videos and their subtitles.</param>
/// <param name="Torrents">Those in qBittorrent that have these files. Usually one, or none.</param>
/// <param name="OtherLinks">The other library links into these torrents. They are deleted together with the torrents, because
/// they would not work any more.</param>
public sealed record DeletionPreview(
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
