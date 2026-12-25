// The scan of the library in the stand-in, which stub.cs includes. It takes 5 seconds and has a problem of each kind, but only the first time.
// POST /stub/scan/{outcome} sets how the next scans end.
// A fix takes 6 seconds. Then the problem is resolved, except that the site has nothing for the missing seasons and the renaming of "Copper Valley" fails.
using Hopparr.Contracts;

static class StubScan
{
    private const int Total = 340;
    private static readonly TimeSpan duration = TimeSpan.FromSeconds(5);

    /// <summary>What it found, by the ID of the report.</summary>
    public static Dictionary<Guid, ScanFinding> Findings { get; } = [];

    /// <summary>The fixes that were asked for, by the ID of the report.</summary>
    private static readonly Dictionary<Guid, (DateTimeOffset StartedAt, ReportProblem Problem)> fixes = [];
    private static readonly TimeSpan fixDuration = TimeSpan.FromSeconds(6);

    /// <summary>What the panel sent last.</summary>
    private static FixProblems? lastFix;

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
        app.MapGet("/stub/fix", () => lastFix);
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
        last = new ScanResult(outcome, DateTimeOffset.UtcNow, isNew ? 8 : 0, isNew ? 2 : 0, isNew ? 3 : 0);
        if (!isNew) return;

        const string valley = "/media/series/Copper Valley (2017) [tvdbid-201]";
        Add(ReportProblem.Folder, Series(ReportedKind.Series, null), new([], ["/media/series/Copper Valley", "/media/series/Copper.Valley.S03"], []) { Folder = valley });
        Add(ReportProblem.Folder, Movie("Winter Harbor", 2021, 2), new([], ["/media/movies/Winter Harbor"], [])
        {
            Folder = "/media/movies/Winter Harbor (2021) [imdbid-tt0000002]", Blocked = [new("/media/movies/Mixed", FolderObstacle.SeveralMedia)],
        });
        Add(ReportProblem.Folder, Movie("Home Video", 2014, null), new([], [], []) { Blocked = [new("/media/movies/Home Video.mkv", FolderObstacle.NoOwnFolder)] });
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

    public static FixPreview Preview(ReportView report) => report.Problem == ReportProblem.Folder
        ? new([
            new("/media/movies/Winter Harbor/winter.mkv", "/media/movies/Winter Harbor (2021) [imdbid-tt0000002]/Winter Harbor (2021) [imdbid-tt0000002] - BluRay-720p.mkv"),
            new("/media/movies/Winter Harbor/poster.jpg", "/media/movies/Winter Harbor (2021) [imdbid-tt0000002]/poster.jpg")], [], [])
        : new([], ["/media/movies/Winter Harbor (2021)/<b>winter</b>.mkv"], []);

    public static void Fix(FixProblems wanted, IEnumerable<ReportView> reports)
    {
        lastFix = wanted;
        foreach (var report in reports) fixes[report.Id] = (DateTimeOffset.UtcNow, report.Problem);
    }

    /// <returns>Also whether the report is resolved by now.</returns>
    public static (FixStatus? Status, bool IsSolved) FixOf(ReportView report)
    {
        if (!fixes.TryGetValue(report.Id, out var fix)) return (null, false);
        if (DateTimeOffset.UtcNow - fix.StartedAt < fixDuration) return (FixStatus.Running, false);
        return fix.Problem == ReportProblem.MissingSeasons ? (FixStatus.NothingFound, false)
            : report is { Problem: ReportProblem.Folder, Item.TvdbId: not null } ? (FixStatus.Failed, false)
            : (null, true);
    }

    private static ReportedItem Movie(string title, int year, int? tmdbId) =>
        new(Guid.NewGuid(), ReportedKind.Movie, title, year, null, null, null, Guid.NewGuid(), tmdbId, null);

    private static ReportedItem Series(ReportedKind kind, int? season) =>
        new(Guid.NewGuid(), kind, "Copper Valley", 2017, season, null, null, Guid.NewGuid(), null, null, 201);
}
