namespace Hopparr.Contracts;

/// <summary>Headers the plugin sets on every call to the container. The browser never talks to the container.</summary>
public static class HopparrHeaders
{
    public const string Secret = "X-Hopparr-Secret";
    public const string UserId = "X-Hopparr-User";
    public const string IsAdmin = "X-Hopparr-Admin";
}

/// <summary>GET /api/search?q=...&amp;lang=hu returns a list of these: released movies that are not in the library.</summary>
/// <param name="Request">The current request for this movie, if anyone made one.</param>
public sealed record MovieResult(
    int TmdbId,
    string? ImdbId,
    string Title,
    string OriginalTitle,
    int Year,
    string? Overview,
    string? PosterUrl,
    RequestView? Request);

/// <summary>POST /api/requests. Answers within about 5 seconds, with whatever status was reached by then.</summary>
public sealed record CreateRequest(int TmdbId);

/// <summary>GET /api/requests returns the calling user's requests; GET /api/requests/{id} returns one.</summary>
/// <param name="Progress">0 to 1 while downloading.</param>
/// <param name="EtaSeconds">Null while the download has no stable speed yet.</param>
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
    DateTimeOffset CreatedAt);
