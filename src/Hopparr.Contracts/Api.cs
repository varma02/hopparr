using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>Headers the plugin sets on every call to the container. The browser never talks to the container.</summary>
public static class HopparrHeaders
{
    public const string Secret = "X-Hopparr-Secret";
    public const string UserId = "X-Hopparr-User";
    public const string IsAdmin = "X-Hopparr-Admin";
}

/// <summary>
/// GET /api/search?q=...&amp;lang=hu returns a list of these: released movies that are not in the library. An IMDb ID or address
/// as the query finds that movie. GET /api/movies/{tmdbId}?lang=hu returns any one movie.
/// </summary>
/// <remarks>Every endpoint that returns titles takes lang=hu or lang=en; without it they are English.</remarks>
/// <param name="Request">
/// The active request for this movie, if anyone made one; it is not mine when the user could still join it. Or the denied one
/// that keeps the movie from being requested.
/// </param>
public sealed record MovieResult(
    int TmdbId,
    string? ImdbId,
    string Title,
    string OriginalTitle,
    int Year,
    string? Overview,
    string? PosterUrl,
    RequestView? Request);

/// <summary>
/// GET /api/movies/trending?lang=hu returns a list of these: what TMDB counts as trending this week, of the movies that are in the
/// library or can be requested. GET /api/series/trending?lang=hu returns a list of <see cref="SeriesResult"/> in the same way, also of
/// series that are complete.
/// </summary>
public sealed record TrendingMovie(MovieResult Movie, bool IsInLibrary);

/// <summary>POST /api/requests?lang=hu. If the movie already has an active request, the caller joins that one. Answers with a <see cref="RequestView"/>, within about 5 seconds, with whatever status was reached by then.</summary>
public sealed record CreateRequest(int TmdbId);

/// <summary>The body of a 409 answer when a movie cannot be requested.</summary>
public sealed record RequestRefusal(RefusalReason Reason);

[JsonConverter(typeof(JsonStringEnumConverter<RefusalReason>))]
public enum RefusalReason
{
    /// <summary>Not out digitally, on a streaming platform or on disc yet.</summary>
    NotReleased,
    AlreadyInLibrary,
    UserBlocked,
    /// <summary>An admin denied it, and the time set for that is not over.</summary>
    Denied,
}

/// <summary>GET /api/requests?lang=hu returns the requests the calling user made or joined, newest first; GET /api/requests/{id} returns any one. GET /api/downloads?lang=hu returns everybody's requests that are watchable while they still download, without the extra versions of movies.</summary>
/// <param name="Progress">0 to 1 while downloading.</param>
/// <param name="EtaSeconds">Null while the download has no stable speed yet.</param>
/// <param name="IsMine">Whether the calling user made or joined it. Who else did is only shown to admins.</param>
/// <param name="DenialReason">What the admin wrote when denying it, if anything. Only for its requesters and admins.</param>
/// <param name="Block">Set while the movie can't be requested because this request was denied.</param>
/// <param name="IsPaused">The download was paused, in the admin panel or in qBittorrent.</param>
/// <param name="IsWatchable">Only while downloading: Jellyfin has the movie already, and its beginning can be played.</param>
/// <param name="WaitSeconds">
/// Only while downloading: how much longer to wait until it can be watched without catching up with the download, with a margin
/// for Jellyfin, which reads up to 4 minutes ahead when it converts a movie. Before <paramref name="IsWatchable"/> it includes the
/// time until enough is downloaded, or until all is when the movie can only be watched then. 0 when the download is fast enough;
/// null when nobody can tell, because it is paused or has no speed.
/// </param>
public sealed record RequestView(
    Guid Id,
    int TmdbId,
    string? ImdbId,
    string Title,
    int Year,
    string? PosterUrl,
    RequestStatus Status,
    double? Progress,
    long? EtaSeconds,
    DateTimeOffset CreatedAt,
    bool IsMine,
    string? DenialReason,
    RequestBlock? Block,
    bool IsPaused,
    bool IsWatchable,
    long? WaitSeconds);

/// <param name="Until">Null means forever.</param>
public sealed record RequestBlock(DateTimeOffset? Until);

/// <summary>GET /api/quota tells how many movies and seasons the calling user can request without an approval.</summary>
public sealed record RequestQuotas(RequestQuota Movies, RequestQuota Series);

/// <param name="IsBlocked">The user can't request any.</param>
/// <param name="Limit">Null when there is none, or when the user is blocked.</param>
/// <param name="Left">What is left of the limit now. 0 without a limit.</param>
public sealed record RequestQuota(bool IsBlocked, RequestLimit? Limit, int Left);
