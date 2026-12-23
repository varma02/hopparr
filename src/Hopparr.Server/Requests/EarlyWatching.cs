using Hopparr.Server.Downloads;
using Hopparr.Server.Movies;

namespace Hopparr.Server.Requests;

/// <summary>When a movie can be watched while it still downloads.</summary>
public static class EarlyWatching
{
    /// <summary>How far Jellyfin reads ahead of the viewer when it converts a movie, measured with 12.4.</summary>
    private static readonly TimeSpan ReadAhead = TimeSpan.FromMinutes(4);

    private static readonly TimeSpan UsualRunningTime = TimeSpan.FromMinutes(90);

    /// <summary>
    /// How much of a torrent can come after the part that is enough until the movie is linked, before that means that it
    /// cannot be watched early. Its torrent is looked at every few seconds, and has other files as well.
    /// </summary>
    private const double Delay = 0.02;

    /// <param name="progress">Of the video file, 0 to 1.</param>
    /// <param name="percent">See <see cref="ServerSettings.WatchablePercent"/>.</param>
    public static bool IsEnough(double progress, int percent, Movie movie) => IsEnough(progress, percent, RunningTime(movie));

    /// <inheritdoc cref="IsEnough(double, int, Movie)"/>
    public static bool IsEnough(double progress, int percent, TimeSpan runningTime) =>
        progress * 100 >= percent && progress * runningTime > ReadAhead;

    /// <summary>
    /// How long to wait until a movie that is downloading can be watched without catching up with the download. Null when
    /// nobody can tell.
    /// </summary>
    /// <param name="percent">See <see cref="ServerSettings.WatchablePercent"/>.</param>
    public static TimeSpan? WaitFor(MovieRequest request, TorrentStatus torrent, int? percent) =>
        WaitFor(torrent, RunningTime(request.Movie), request.VideoPath is not null, percent);

    /// <inheritdoc cref="WaitFor(MovieRequest, TorrentStatus, int?)"/>
    /// <param name="isLinked">The video is in the library already.</param>
    public static TimeSpan? WaitFor(TorrentStatus torrent, TimeSpan runningTime, bool isLinked, int? percent)
    {
        if (torrent is { State: TorrentState.Stopped } or { Eta: null }) return null;
        var eta = torrent.Eta.Value;
        var untilFastEnough = Max(eta - (runningTime - ReadAhead), TimeSpan.Zero);
        if (isLinked) return untilFastEnough;

        var enough = Math.Max((percent ?? 100) / 100d, ReadAhead / runningTime);
        if (!torrent.IsInOrder || enough >= 1 || torrent.Progress > enough + Delay) return eta;
        var untilEnough = torrent.Progress < enough ? eta * ((enough - torrent.Progress) / (1 - torrent.Progress)) : TimeSpan.Zero;
        return Max(untilEnough, untilFastEnough);
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static TimeSpan RunningTime(Movie movie) =>
        movie.RuntimeMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : UsualRunningTime;
}
