using System.Net;
using Hopparr.Server.Downloads;

namespace Hopparr.Server;

/// <summary>Tells the failures of the services that Hopparr uses from its own mistakes: TMDB, TVDB, Jellyfin, qBittorrent, the site and Discord.</summary>
public static class ServiceFailure
{
    /// <summary>A service refused, or did not answer.</summary>
    /// <param name="ct">Of the call that failed. When it was cancelled, that was no failure.</param>
    public static bool Is(Exception e, CancellationToken ct) => e
        is HttpRequestException or QBittorrentUnreachableException or QBittorrentRejectedException
        || (e is TaskCanceledException && !ct.IsCancellationRequested);

    /// <summary>Of these, only those that go away by themselves: the service did not answer, or is overloaded or restarting.</summary>
    /// <inheritdoc cref="Is"/>
    public static bool IsTemporary(Exception e, CancellationToken ct) => !ct.IsCancellationRequested && e
        is QBittorrentUnreachableException
        or TaskCanceledException
        or HttpRequestException { StatusCode: null or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError };
}
