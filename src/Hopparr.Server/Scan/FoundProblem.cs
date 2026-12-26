namespace Hopparr.Server.Scan;

/// <summary>Something that a scan found, whether or not it was reported before.</summary>
public sealed record FoundProblem(ReportedItem Item, ReportProblem Problem, ScanFinding Finding)
{
    /// <summary>Hopparr is working on it, or waits for an admin. That is no new problem, but one that was reported before stays until it is gone.</summary>
    public bool IsRequested { get; init; }

    /// <summary>The same for some of the missing seasons.</summary>
    public IReadOnlyList<int> RequestedSeasons { get; init; } = [];

    /// <summary>For a quality that the profile does not allow: every version by its path in the library, and what the finding calls it.</summary>
    public IReadOnlyList<(string Path, string File)> Versions { get; init; } = [];

    public bool IsSameAs(ReportView report) => Problem == report.Problem && Item.Season == report.Item.Season && IsSameMedia(Item, report.Item);

    /// <summary>Whether both are about the same movie, or the same series. Jellyfin's own ID of it can change.</summary>
    public static bool IsSameMedia(ReportedItem one, ReportedItem other) =>
        (one.Kind == ReportedKind.Movie) == (other.Kind == ReportedKind.Movie)
        && (one.PosterItemId == other.PosterItemId
            || (one.TmdbId is not null && one.TmdbId == other.TmdbId)
            || (one.TvdbId is not null && one.TvdbId == other.TvdbId)
            || (one.ImdbId is not null && one.ImdbId == other.ImdbId));
}
