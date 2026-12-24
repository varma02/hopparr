using Hopparr.Server.Library;

namespace Hopparr.Server.Shows;

/// <summary>How things are with a season at one moment, whether or not it is requested: what has aired, and what the library has.</summary>
public class SeasonFacts
{
    /// <param name="library">All episodes of the series that can be watched.</param>
    /// <param name="unfinished">Those of them that are still downloading. They may still fail or be stopped.</param>
    public SeasonFacts(SeriesDetails details, int season, IEnumerable<LibraryEpisode> library, IEnumerable<LinkedEpisode> unfinished, DateTimeOffset now)
    {
        Now = now;
        Season = season;
        Episodes = details.Episodes.Where(e => e.Season == season).ToList();
        Aired = Episodes.Where(e => e.HasAired(now)).ToList();
        IsOver = details.IsOver(season, now);

        var files = library.Where(e => e.Season == season).ToList();
        var unfinishedPaths = unfinished.Select(l => l.VideoPath).ToHashSet();
        InLibrary = files.Where(e => !unfinishedPaths.Contains(e.File.Path)).SelectMany(e => e.Numbers).ToHashSet();
        LibraryPaths = files.Select(e => e.File.Path).ToHashSet();
    }

    protected DateTimeOffset Now { get; }

    public int Season { get; }

    /// <summary>As far as they are announced.</summary>
    public IReadOnlyList<Episode> Episodes { get; }

    public IReadOnlyList<Episode> Aired { get; }

    /// <summary>See <see cref="SeriesDetails.IsOver"/>.</summary>
    public bool IsOver { get; }

    /// <summary>The numbers of the complete episodes that Jellyfin has.</summary>
    public IReadOnlySet<int> InLibrary { get; }

    /// <summary>All videos of the season in Jellyfin.</summary>
    public IReadOnlySet<string> LibraryPaths { get; }

    public DateTimeOffset? LastAiredAt => Aired.Max(e => e.AirsAt);

    public DateTimeOffset? NextAirsAt => Episodes.Where(e => !e.HasAired(Now)).Min(e => e.AirsAt);

    /// <summary>What has aired and is not in the library.</summary>
    public IEnumerable<Episode> NotInLibrary => Aired.Where(e => !InLibrary.Contains(e.Number));

    /// <summary>Nothing is left to request.</summary>
    public bool IsComplete => IsOver && !NotInLibrary.Any();
}
