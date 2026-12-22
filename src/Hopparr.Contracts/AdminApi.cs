using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>GET /api/admin/requests?lang=hu returns all requests, newest first.</summary>
/// <remarks>
/// POST /api/admin/requests/{id}/approve starts the search; POST /api/admin/requests/{id}/deny closes a request that is
/// waiting for approval, not found or failed. Both answer with this type.
/// </remarks>
/// <param name="Requesters">Who made the request, and then who joined it.</param>
/// <param name="Failure">Set exactly when the status is Failed.</param>
/// <param name="ImportFailure">Why the import failed; set exactly when the failure is ImportFailed.</param>
/// <param name="FailureDetail">Technical text for the admin, not translated.</param>
public sealed record AdminRequestView(
    RequestView Request,
    IReadOnlyList<Requester> Requesters,
    string? TorrentName,
    FailureReason? Failure,
    ImportFailure? ImportFailure,
    string? FailureDetail);

public sealed record Requester(Guid UserId, string UserName);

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
public sealed record ReleaseView(
    string TorrentId,
    string Name,
    Quality Quality,
    IReadOnlyCollection<string> AudioLanguages,
    IReadOnlyCollection<string> SubtitleLanguages,
    long SizeBytes,
    int Seeders,
    IReadOnlyList<RejectionReason> Rejections,
    Uri DetailsUrl);

/// <summary>
/// POST /api/admin/movies/{tmdbId}/download?lang=hu downloads this release for the movie's active request, or for a new
/// request of the admin when there is none. Answers with an <see cref="AdminRequestView"/>.
/// </summary>
public sealed record DownloadRelease(string TorrentId, string Name);

/// <summary>GET and PUT /api/admin/settings.</summary>
/// <param name="GlobalLimit">For users without their own setting; null means unlimited.</param>
/// <param name="RetryHours">How long to wait before searching again for a movie that was not found.</param>
public sealed record ServerSettings(QualityProfile Profile, RequestLimit? GlobalLimit, int RetryHours)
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
