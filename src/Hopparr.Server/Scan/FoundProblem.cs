namespace Hopparr.Server.Scan;

/// <summary>Something that a scan found, whether or not it was reported before.</summary>
public sealed record FoundProblem(ReportedItem Item, ReportProblem Problem, ScanFinding Finding)
{
    public bool IsSameAs(ReportView report) => Problem == report.Problem && Item.Season == report.Item.Season && IsSameMedia(Item, report.Item);

    /// <summary>Whether both are about the same movie, or the same series. Jellyfin's own ID of it can change.</summary>
    public static bool IsSameMedia(ReportedItem one, ReportedItem other) =>
        (one.Kind == ReportedKind.Movie) == (other.Kind == ReportedKind.Movie)
        && (one.PosterItemId == other.PosterItemId
            || (one.TmdbId is not null && one.TmdbId == other.TmdbId)
            || (one.TvdbId is not null && one.TvdbId == other.TvdbId)
            || (one.ImdbId is not null && one.ImdbId == other.ImdbId));
}
