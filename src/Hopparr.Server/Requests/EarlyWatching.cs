using Hopparr.Server.Movies;

namespace Hopparr.Server.Requests;

/// <summary>When a movie can be watched while it still downloads.</summary>
public static class EarlyWatching
{
    /// <summary>How far Jellyfin reads ahead of the viewer when it converts a movie, measured with 12.4.</summary>
    private static readonly TimeSpan ReadAhead = TimeSpan.FromMinutes(4);

    private static readonly TimeSpan UsualRunningTime = TimeSpan.FromMinutes(90);

    /// <param name="progress">Of the video file, 0 to 1.</param>
    /// <param name="percent">See <see cref="ServerSettings.WatchablePercent"/>.</param>
    public static bool IsEnough(double progress, int percent, Movie movie) =>
        progress * 100 >= percent && progress * RunningTime(movie) > ReadAhead;

    /// <summary>How long to wait, so that the viewer never catches up with the download.</summary>
    /// <param name="eta">Time until the download completes.</param>
    public static TimeSpan WaitFor(TimeSpan eta, Movie movie)
    {
        var wait = eta - (RunningTime(movie) - ReadAhead);
        return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
    }

    private static TimeSpan RunningTime(Movie movie) =>
        movie.RuntimeMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : UsualRunningTime;
}
