// The series of the stand-in, which stub.cs includes. A season's request walks through its statuses as a movie's does. A search that
// ends with "late" takes its time here, and one that ends with "slow" at the movies.
// Those from 201 on are for the admin's side, which is in stub-series-admin.cs.
// POST /stub/series/{tvdbId}/{season}/{status} sets the status of its latest request; POST .../arrive airs its next episode and puts
// it in the library.
using System.Collections.Concurrent;
using Hopparr.Contracts;
using static Hopparr.Contracts.RequestStatus;

/// <param name="aired">How many of its episodes, one a week.</param>
/// <param name="statuses">Of a request for it.</param>
sealed class StubSeason(int number, int episodes, int aired, params RequestStatus[] statuses)
{
    public int Number => number;
    public int Episodes => episodes;
    public int Aired { get; set; } = aired;
    /// <summary>Without what a request has brought.</summary>
    public int InLibrary { get; set; }
    public RequestStatus[] Statuses => statuses;
    public DateTimeOffset? FirstAirsAt { get; init; } = DateTimeOffset.UtcNow.AddDays(3 - 7 * aired);
    public DateTimeOffset? NextAirsAt => Aired < Episodes ? FirstAirsAt?.AddDays(7 * Aired) : null;
}

/// <param name="Refusal">What every request for it gets, although its seasons look as if they could be requested.</param>
sealed record StubShow(int TvdbId, string Title, string OriginalTitle, int Year, string? Overview, string? Color, StubSeason[] Seasons, RefusalReason? Refusal = null)
{
    public string? ImdbId => Color is null ? null : $"tt{TvdbId:0000000}";

    public string? PosterUrl => Color is null ? null : "data:image/svg+xml," + Uri.EscapeDataString(
        $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 200 300'><rect width='200' height='300' fill='{Color}'/><path d='M40 90h120v80H40zM70 190h60' fill='white' stroke='white' stroke-width='8' opacity='.4'/></svg>");
}

/// <param name="WatchableEpisode">In Jellyfin already, while it still downloads.</param>
sealed record StubSeasonRequest(Guid Id, ConcurrentDictionary<string, bool> UserIds, string UserName, StubShow Show, StubSeason Season, DateTimeOffset CreatedAt, int? WatchableEpisode = null)
{
    public RequestStatus[] Statuses { get; private set; } = Season.Statuses;
    public DateTimeOffset StartedAt { get; private set; } = CreatedAt;
    public string? DenialReason { get; set; }
    /// <summary>While it downloads: what, if not just the whole season.</summary>
    public SeasonDownload[] Downloads { get; set; } = [];
    public FailureReason? Failure { get; set; }
    public ImportFailure? ImportFailure { get; set; }
    public string? FailureDetail { get; set; }
    public bool IsPaused { get; set; }
    public bool IsAllowed { get; set; }

    public void Restart(params RequestStatus[] statuses)
    {
        (Statuses, StartedAt, Downloads) = (statuses, DateTimeOffset.UtcNow, []);
        (Failure, ImportFailure, FailureDetail) = (null, null, null);
        (IsPaused, IsAllowed) = (false, false);
    }
}

static class StubSeries
{
    public static readonly RequestStatus[] Complete = [Searching, Downloading, Downloading, Downloading, Ready];
    private static readonly RequestStatus[] Follow = [Searching, Downloading, Downloading, Airing];

    public static StubShow[] Shows { get; } =
    [
        new(101, "A világítótorony őrei", "The Lighthouse Keepers", 2011, "Öt évtized egy világítótoronyban, ahol minden viharral érkezik valaki.", "#355c7d",
            [new(1, 10, 10, Complete), new(2, 10, 10, Searching, Searching, Searching, NotFound), new(3, 8, 8, Complete), new(4, 8, 8, Failed), new(5, 1, 1, Complete)]),
        // The test server's library has this one, by its TVDB ID.
        new(102, "Különös égbolt", "Strange Skies", 2022, "A radio astronomer hears an answer, and it is in her own voice.", "#2a9d8f",
            [new(1, 8, 8, Complete), new(2, 10, 4, Follow), new(3, 10, 0) { FirstAirsAt = DateTimeOffset.UtcNow.AddDays(400) }, new(4, 0, 0) { FirstAirsAt = null }]),
        // And this one, by its IMDb ID.
        new(103, "Az éjszakai komp", "The Night Ferry", 2019, "The last crossing of the day never carries the same people twice.", "#6c5b7b",
            [new(1, 2, 2) { InLibrary = 2 }, new(2, 6, 6, Downloading) { InLibrary = 2 }, new(3, 8, 8, Complete) { InLibrary = 3 }]),
        new(104, "Tiltott történetek", "Forbidden Stories", 2015, "Refused as if the user were blocked.", "#264653", [new(1, 6, 6), new(2, 6, 6)], RefusalReason.UserBlocked),
        new(105, "Folyóparti történetek", "Riverside Stories", 2016, "Three families, one ferry.", "#c06c84",
            [new(1, 10, 10, Denied), new(2, 10, 10, WaitingForApproval), new(3, 10, 10, WaitingForApproval, WaitingForApproval, Denied), new(4, 10, 10, Complete)]),
        new(106, "A <b>titkos</b> csatorna", "The Secret Channel", 2018, "<img src=x onerror=\"document.title='hacked'\"> Ez a leírás szándékosan HTML-t tartalmaz.", "#f67280", [new(1, 6, 6, Complete)]),
        new(107, "A rendkívül hosszú című, minden évadában új helyszínen játszódó tengerparti krimisorozat", "The Extraordinarily Long-Titled Seaside Mystery That Moves to Another Town Every Season", 1999, "Every season has another town.", "#e76f51",
            [.. Enumerable.Range(1, 24).Select(n => new StubSeason(n, 22, 22, Complete))]),
        new(108, "Névtelen állomás", "Nameless Station", 2024, null, null, [new(1, 6, 6, Complete)]),

        new(201, "Rézvölgy", "Copper Valley", 2017, null, "#8d5524", [new(1, 8, 8) { InLibrary = 8 }, new(2, 8, 8) { InLibrary = 8 }, new(3, 10, 9, Downloading) { InLibrary = 3 }]),
        new(202, "Üvegkert", "Glass Orchard", 2020, null, "#588157", [new(1, 6, 6, Failed)]),
        new(203, "Az öreg malom", "The Old Mill", 2008, null, "#7f5539", [new(1, 6, 6) { InLibrary = 6 }, new(2, 6, 6) { InLibrary = 6 }]),
        new(204, "Közös föld", "Common Ground", 2014, null, "#457b9d", [new(1, 8, 8) { InLibrary = 8 }, new(2, 8, 8) { InLibrary = 8 }, new(3, 8, 8, NotFound)]),
        new(205, "Egy végeérhetetlenül hosszadalmas családi krónika, amelyben soha senkinek nem sikerül befejeznie egyetlen mondatot sem", "The Unreasonably Long-Winded Chronicle of a Family That Never Once Manages to Finish a Sentence", 1998, null, "#6d6875",
            [new(12, 22, 22, WaitingForApproval)]),
        new(206, "<b>Hangos</b> & <i>tiszta</i>", "<b>Loud</b> & <i>Clear</i>", 2011, null, "#bc4749", [new(1, 6, 6, Stopped)]),
        new(207, "Heti futár", "Weekly Courier", 2025, null, "#0081a7", [new(1, 10, 4, Airing) { InLibrary = 4 }]),
        new(208, "Csendes gép", "Quiet Engine", 2013, null, "#4a5759", [new(1, 6, 6, Ready) { InLibrary = 6 }]),
    ];

    public static ConcurrentDictionary<Guid, StubSeasonRequest> Requests { get; } = new(((StubSeasonRequest[])
    [
        Seed(103, 2, "bence", 0) with { WatchableEpisode = 2 },
        Seed(105, 1, "kata", 2) with { DenialReason = "It is on another service, <b>sorry</b>." },
        Seed(105, 2, "bence", 1),
        .. StubSeriesAdmin.Seed(),
    ]).ToDictionary(request => request.Id));

    private static TimeSpan step;
    private static Func<int?> denialDays = () => null;

    public static StubSeasonRequest Seed(int tvdbId, int season, string userName, int daysAgo)
    {
        var show = Shows.Single(show => show.TvdbId == tvdbId);
        return new(Guid.NewGuid(), [], userName, show, show.Seasons.Single(s => s.Number == season), DateTimeOffset.UtcNow.AddDays(-daysAgo));
    }

    public static void Map(WebApplication app, TimeSpan timePerStatus, Func<int?> daysOfDenial)
    {
        (step, denialDays) = (timePerStatus, daysOfDenial);
        var api = app.MapGroup("/api/series");
        api.MapGet("", (string q, string lang) => SearchAsync(q, lang, show => show.Seasons.Any(season => season.InLibrary < season.Episodes)));
        api.MapGet("/{tvdbId:int}", (int tvdbId, string lang, HttpContext context) => Find(tvdbId) is { } show ? Results.Ok(View(show, lang, context)) : Results.NotFound());
        api.MapPost("/{tvdbId:int}/requests", async (int tvdbId, CreateSeasonRequests body, string lang, HttpContext context) =>
        {
            var show = Find(tvdbId)!;
            var seasons = View(show, lang, context).Seasons.Where(season => body.Seasons.Contains(season.Number)).ToList();
            var refusal = show.Refusal ?? seasons.Select(season => Refusal(season.State)).FirstOrDefault(reason => reason is not null);
            if (refusal is { } reason) return Results.Conflict(new RequestRefusal(reason));
            var made = seasons.Select(season => season.State == SeasonState.Requested ? Requests[season.Request!.Id] : Create(show, season.Number)).ToList();
            foreach (var request in made) request.UserIds[User(context)] = true;
            for (var waited = 0; waited < 5 && made.Any(request => Status(request) == Searching); waited++) await Task.Delay(1000);
            return Results.Ok(made.Select(request => View(request, lang, User(context))));
        });
        api.MapGet("/requests", (string lang, HttpContext context) => Requests.Values
            .Where(request => request.UserIds.ContainsKey(User(context)))
            .OrderByDescending(request => request.CreatedAt)
            .Select(request => View(request, lang, User(context))));
        api.MapGet("/requests/{id:guid}", (Guid id, string lang, HttpContext context) =>
            Requests.TryGetValue(id, out var request) ? Results.Ok(View(request, lang, User(context))) : Results.NotFound());
        api.MapGet("/downloads", () => Requests.Values
            .Where(request => request.WatchableEpisode is not null && Status(request) == Downloading)
            .Select(request => new EpisodeDownload(request.Show.TvdbId, request.Show.ImdbId, request.Season.Number, request.WatchableEpisode!.Value, 0.95, false, 2700)));

        app.MapPost("/stub/series/{tvdbId:int}/{season:int}/{status}", (int tvdbId, int season, RequestStatus status) => Latest(tvdbId, season)!.Restart(status));
        app.MapPost("/stub/series/{tvdbId:int}/{season:int}/arrive", (int tvdbId, int season) =>
        {
            var arrived = Find(tvdbId)!.Seasons.Single(s => s.Number == season);
            arrived.Aired++;
            Latest(tvdbId, season)!.Restart(arrived.Aired == arrived.Episodes ? Ready : Airing);
        });
    }

    public static StubShow? Find(int tvdbId) => Shows.FirstOrDefault(show => show.TvdbId == tvdbId);

    public static StubSeasonRequest? Latest(int tvdbId, int season) => Requests.Values
        .Where(request => request.Show.TvdbId == tvdbId && request.Season.Number == season)
        .MaxBy(request => request.CreatedAt);

    public static StubSeasonRequest Create(StubShow show, int season)
    {
        var request = Seed(show.TvdbId, season, "anna", 0) with { DenialReason = "It is on another service, <b>sorry</b>." };
        return Requests[request.Id] = request;
    }

    public static async Task<IResult> SearchAsync(string q, string lang, Func<StubShow, bool> isShown)
    {
        if (q.EndsWith("late")) await Task.Delay(4000);
        if (q == "broken") return Results.Json(new ApiError(ErrorCode.ServiceUnavailable), statusCode: 503);
        var term = q.Replace("slow", "").Replace("late", "").Trim();
        return Results.Ok(Shows
            .Where(isShown)
            .Where(show => show.Title.Contains(term, StringComparison.OrdinalIgnoreCase) || show.OriginalTitle.Contains(term, StringComparison.OrdinalIgnoreCase) || show.ImdbId == term)
            .Select(show => Result(show, lang)));
    }

    /// <summary>The first is in the test server's library. So is the third in the container's, but no user of the test server may see it.</summary>
    public static IEnumerable<SeriesResult> Trending(string lang) =>
        new[] { 103, 101, 203, 107, 106, 108, 104, 105, 202, 204 }.Select(id => Result(Find(id)!, lang));

    private static SeriesResult Result(StubShow show, string lang) => new(show.TvdbId, show.ImdbId, Title(show, lang), show.OriginalTitle, show.Year, show.Overview, show.PosterUrl,
        show.Seasons.Any(season => season.InLibrary > 0));

    private static SeriesView View(StubShow show, string lang, HttpContext context) => new(Result(show, lang), [.. show.Seasons.Select(season =>
    {
        var request = Latest(show.TvdbId, season.Number) is { } latest ? View(latest, lang, User(context)) : null;
        var inLibrary = request?.InLibrary ?? season.InLibrary;
        var state = request switch
        {
            { Status: Denied, Block: not null } => SeasonState.Denied,
            { Status: not (Ready or Denied) } => SeasonState.Requested,
            _ => season.Aired == 0 ? SeasonState.NotAired : inLibrary >= season.Aired ? SeasonState.InLibrary : SeasonState.Requestable,
        };
        return new SeasonView(season.Number, season.Episodes, season.Aired, inLibrary, season.FirstAirsAt, state, request);
    })]);

    private static RefusalReason? Refusal(SeasonState state) => state switch
    {
        SeasonState.NotAired => RefusalReason.NotReleased,
        SeasonState.InLibrary => RefusalReason.AlreadyInLibrary,
        SeasonState.Denied => RefusalReason.Denied,
        _ => null,
    };

    public static RequestStatus Status(StubSeasonRequest request) =>
        request.Statuses[Math.Min((int)((DateTimeOffset.UtcNow - request.StartedAt) / step), request.Statuses.Length - 1)];

    public static SeasonRequestView View(StubSeasonRequest request, string lang, string user)
    {
        var (show, season, status) = (request.Show, request.Season, Status(request));
        var isPaused = status == Downloading && request.IsPaused;
        double? progress = status != Downloading ? null
            : request.Downloads.Length > 0 ? request.Downloads.Average(download => download.Progress)
            : isPaused ? 0.42 : Math.Min(0.95, (DateTimeOffset.UtcNow - request.StartedAt) / (5 * step));
        var inLibrary = status switch
        {
            Downloading when request.Downloads.Length == 0 => Math.Max(season.InLibrary, (int)(season.Aired * progress!.Value * 0.8)),
            Airing or Ready => season.Aired,
            _ => season.InLibrary,
        };
        return new(request.Id, show.TvdbId, show.ImdbId, Title(show, lang), show.Year, show.PosterUrl, season.Number, status, season.Episodes, season.Aired, inLibrary,
            season.NextAirsAt, progress, progress is null || isPaused ? null : (long)(4000 * (1 - progress)), request.CreatedAt, request.UserIds.ContainsKey(user),
            status == Denied ? request.DenialReason : null, status == Denied ? Block(request) : null, isPaused);
    }

    private static RequestBlock? Block(StubSeasonRequest request) => request.IsAllowed ? null : denialDays() is not { } days ? new RequestBlock(null)
        : request.StartedAt.AddDays(days) is var until && until > DateTimeOffset.UtcNow ? new RequestBlock(until) : null;

    private static string Title(StubShow show, string lang) => lang == "hu" ? show.Title : show.OriginalTitle;

    private static string User(HttpContext context) => context.Request.Headers[HopparrHeaders.UserId].ToString();
}
