// The scan of the library in the stand-in, which stub.cs includes. It takes 5 seconds and has a problem of each kind, but only the first time.
// POST /stub/scan/{outcome} sets how the next scans end.
using Hopparr.Contracts;

static class StubScan
{
    private const int Total = 340;
    private static readonly TimeSpan duration = TimeSpan.FromSeconds(5);

    /// <summary>What it found, by the ID of the report.</summary>
    public static Dictionary<Guid, ScanFinding> Findings { get; } = [];

    private static ScanOutcome outcome = ScanOutcome.Finished;
    private static DateTimeOffset? startedAt;
    private static ScanResult? last;

    public static void Map(RouteGroupBuilder admin, WebApplication app, Action<ReportView> report)
    {
        admin.MapPost("/scan", () =>
        {
            startedAt ??= DateTimeOffset.UtcNow;
            return Show(report);
        });
        admin.MapGet("/scan", () => Show(report));
        app.MapPost("/stub/scan/{next}", (ScanOutcome next) => { outcome = next; });
    }

    private static ScanView Show(Action<ReportView> report)
    {
        if (DateTimeOffset.UtcNow - startedAt >= duration) Finish(report);
        var progress = (DateTimeOffset.UtcNow - startedAt) / duration ?? 1;
        // At first, everything is counted.
        return new ScanView(startedAt is not null, progress < 0.3 ? 0 : (int)(progress * Total), progress < 0.3 ? 0 : Total, last);
    }

    private static void Finish(Action<ReportView> report)
    {
        startedAt = null;
        var isNew = outcome == ScanOutcome.Finished && Findings.Count == 0;
        last = new ScanResult(outcome, DateTimeOffset.UtcNow, isNew ? 5 : 0, isNew ? 2 : 0, isNew ? 3 : 0);
        if (!isNew) return;

        Add(ReportProblem.WrongTitle, Series(ReportedKind.Season, 2), new([], ["Copper.Lane.S02.720p.WEB-DL.x264.HUN-EXAMPLE", "<b>Copper</b>.Lane.S02E03.720p"], []));
        Add(ReportProblem.MissingSeasons, Series(ReportedKind.Series, null), new([1, 2], [], []));
        Add(ReportProblem.MissingEpisodes, Series(ReportedKind.Season, 3), new([4, 5, 6, 9], [], []));
        Add(ReportProblem.Quality, Movie("Winter Harbor", 2021, 2), new([], ["Winter.Harbor.2021.HDCAM.x264.ENG-EXAMPLE"], [RejectionReason.QualityNotAllowed, RejectionReason.LanguageNotAccepted]));
        Add(ReportProblem.NoMedia, Movie("Broken Compass", 2014, null), new([], ["/media/movies/Broken Compass (2014)/Broken Compass (2014).mkv"], []));

        void Add(ReportProblem problem, ReportedItem item, ScanFinding finding)
        {
            var added = new ReportView(Guid.NewGuid(), item, problem, null, ReportStatus.Open, DateTimeOffset.UtcNow);
            Findings[added.Id] = finding;
            report(added);
        }
    }

    private static ReportedItem Movie(string title, int year, int? tmdbId) =>
        new(Guid.NewGuid(), ReportedKind.Movie, title, year, null, null, null, Guid.NewGuid(), tmdbId, null);

    private static ReportedItem Series(ReportedKind kind, int? season) =>
        new(Guid.NewGuid(), kind, "Copper Valley", 2017, season, null, null, Guid.NewGuid(), null, null, 201);
}
