#!/usr/bin/env dotnet
#:sdk Microsoft.NET.Sdk.Web
#:project ../src/Hopparr.Contracts/Hopparr.Contracts.csproj
#:property PublishAot=false
#:include stub-series.cs
#:include stub-series-admin.cs
#:include stub-scan.cs

// A stand-in for the Hopparr container, with invented movies: ./dev.sh run dev/stub.cs. The series are in stub-series.cs and stub-series-admin.cs.
// Each movie's request walks through the statuses listed for it, one step every few seconds.
// The admin's side starts with every problem there is: no nCore login, no webhook, and a request in each state that needs the admin.
// POST /stub/site/{status}, /stub/library/{status}, /stub/empty/{isEmpty} and /stub/requests/{tmdbId}/{status} set the states that no
// admin call can reach. POST /stub/finished/{count} adds that many finished requests; GET /stub/stops tells how downloads were stopped.
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hopparr.Contracts;
using static Hopparr.Contracts.RequestStatus;

const string secret = "stub-secret";
var step = TimeSpan.FromSeconds(4);

StubMovie[] movies =
[
    new(1, "Az elveszett tél", "The Lost Winter", 2023, "Egy meteorológus eltűnt húga nyomába ered a befagyott Balatonon.", "#355c7d", [Searching, Downloading, Downloading, Downloading, Importing, Ready]),
    new(2, "Winter Harbor", "Winter Harbor", 2021, "A lighthouse keeper finds letters addressed to the future.", "#6c5b7b", [NotFound]),
    new(3, "Téli mesék a folyóról", "Winter Tales of the River", 2019, "Három generáció, egy komp és egy hosszú tél.", "#c06c84", [WaitingForApproval, WaitingForApproval, Denied]),
    new(4, "Winterland", "Winterland", 2024, null, null, [Searching, Failed]),
    new(5, "A tél <b>királynője</b>", "Queen of Winter", 2018, "<img src=x onerror=\"document.title='hacked'\"> Ez a leírás szándékosan HTML-t tartalmaz.", "#f67280", [Downloading, Downloading, Downloading, Downloading, Downloading, Importing, Ready]),
    new(6, "Slow Winter", "Slow Winter", 2020, "The search for this one takes longer than five seconds.", "#2a9d8f", [Searching, Searching, Downloading, Ready]),
    new(7, "Jövő nyár", "Next Summer", 2027, "In cinemas only.", "#e9c46a", [], RefusalReason.NotReleased),
    new(8, "Régi nyár", "Old Summer", 1999, "Added to the library a moment ago.", "#e76f51", [], RefusalReason.AlreadyInLibrary),
    new(9, "Tiltott nyár", "Forbidden Summer", 2015, "Refused as if the user were blocked.", "#264653", [], RefusalReason.UserBlocked),
    new(10, "Papírlámpások", "Paper Lanterns", 2016, null, "#8d6a9f", [WaitingForApproval]),
    new(11, "A néma kikötő", "The Silent Quay", 2012, null, "#457b9d", [NotFound]),
    new(12, "Utolsó villamos", "Last Tram Home", 2022, null, "#bc4749", [Failed]),
    new(13, "Kilenc híd", "Nine Bridges", 2009, null, "#6a994e", [Downloading]),
    new(14, "Hajnali járat", "The Dawn Flight", 2020, null, "#f4a261", [Ready]),
    // These can be watched while they download. The test server's library has them too.
    new(15, "Korai vetítés", "Early Show", 2021, "The projectionist starts before the last reel arrives.", "#3d5a80", [Downloading], WaitSeconds: 0),
    new(16, "Lassú folyó", "Slow River", 2017, null, "#5e8c61", [Downloading], WaitSeconds: 2700),
    new(17, "Félbehagyott dal", "Unfinished Song", 2014, null, "#9d4edd", [Downloading], WaitSeconds: 0),
    new(18, "Megállt óra", "Stopped Clock", 2013, null, "#7f5539", [Stopped]),
    new(19, "Két part", "Two Shores", 2010, null, "#0081a7", [Failed]),
    new(20, "Zárt kapu", "Closed Gate", 2005, null, "#6d6875", [Denied]),
    new(21, "Gyors vetítés", "Quick Show", 2022, null, "#ee6c4d", [Downloading, Downloading, Downloading, Downloading, Downloading, Importing, Ready], WaitSeconds: 0),
    // Stays where it is: enough is downloaded long before all is.
    new(22, "Hosszú tekercs", "The Long Reel", 2011, "Three hours, one shot.", "#577590", [Downloading], WaitSeconds: 1500, Progress: 0.12),
];
DownloadView[] torrents =
[
    new("1f0000000000000000000000000000000000000a", "Two.Shores.2010.Double.Pack.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE", 14L << 30, 1),
    new("1f0000000000000000000000000000000000000b", "Holiday_Pictures_2019", 3L << 30, 1),
    new("1f0000000000000000000000000000000000000c", "xyz-0042-<b>unreadable</b>.name", 6L << 30, 0.37),
    .. Enumerable.Range(1, 40).Select(n => new DownloadView($"2f{n:00000000000000000000000000000000000000}", $"Some.Other.Torrent.{n:00}.720p.BluRay.x264.HUN-EXAMPLE", (long)n << 29, 1)),
    StubSeriesAdmin.Torrent,
];
DownloadedVideo[] Videos(string hash) => hash[^1] switch
{
    'a' => [new("Two.Shores.2010.Double.Pack/Two.Shores.2010.Part.One.1080p.mkv", 7L << 30), new("Two.Shores.2010.Double.Pack/Two.Shores.2010.Part.Two.1080p.mkv", 6L << 30), new("Two.Shores.2010.Double.Pack/Extras/making-of.mkv", 1L << 30)],
    'b' => [],
    _ => [new("video.mkv", 6L << 30)],
};
var requests = new ConcurrentDictionary<Guid, StubRequest>();
void Seed(int tmdbId, string userName, int daysAgo, Action<StubRequest>? set = null)
{
    var request = new StubRequest(Guid.NewGuid(), [], userName, movies.Single(movie => movie.TmdbId == tmdbId), DateTimeOffset.UtcNow.AddDays(-daysAgo));
    set?.Invoke(request);
    requests[request.Id] = request;
}
Seed(10, "bence", 0);
Seed(11, "kata", 2);
Seed(12, "bence", 3, request =>
{
    request.TorrentName = "Last.Tram.Home.2022.720p.BluRay.x264.HUN.ENG-EXAMPLE";
    (request.Failure, request.ImportFailure, request.FailureDetail) = (FailureReason.ImportFailed, ImportFailure.ContentMissing, "'/downloads/Last.Tram.Home.2022.720p.BluRay.x264.HUN.ENG-EXAMPLE' does not exist");
});
Seed(13, "kata", 0, request => request.TorrentName = "Nine.Bridges.2009.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE");
Seed(14, "kata", 9, request => request.TorrentName = "The.Dawn.Flight.2020.1080p.WEB-DL.H264.HUN-EXAMPLE");
Seed(15, "bence", 0);
Seed(16, "bence", 0);
Seed(17, "bence", 0, request => request.IsPaused = true);
Seed(18, "kata", 1, request => request.TorrentName = "Stopped.Clock.2013.720p.BluRay.x264.HUN-EXAMPLE");
Seed(19, "bence", 1, request =>
{
    (request.TorrentName, request.TorrentHash) = (torrents[0].Name, torrents[0].Hash);
    (request.Failure, request.ImportFailure) = (FailureReason.ImportFailed, ImportFailure.SeveralVideos);
});
Seed(20, "kata", 2, request => request.DenialReason = "Not for children");
Seed(22, "bence", 0, request => request.TorrentName = "The.Long.Reel.2011.2160p.WEB-DL.DDP5.1.Atmos.DV.HDR.H265.HUN.ENG-EXAMPLE");

var settings = ServerSettings.Default;
var reports = new List<(ReportView Report, string User)>();
var limits = new RequestLimits(new(null, []), new(null, []));
var site = new SiteView("ncore", SiteStatus.LoginRequired, null);
var discord = new DiscordView(false);
var library = LibraryCheckStatus.Ok;
var libraryMovies = StubLibrary.Create();
var isEmpty = false;
var password = "";
var stops = new ConcurrentQueue<StopDownload>();

string Title(StubMovie movie, string lang) => lang == "hu" ? movie.Title : movie.OriginalTitle;

RequestBlock? Block(StubRequest request) => request.IsAllowed ? null : settings.DenialDays is not { } days ? new RequestBlock(null)
    : request.StartedAt.AddDays(days) is var until && until > DateTimeOffset.UtcNow ? new RequestBlock(until) : null;

RequestView View(StubRequest request, string lang, string user)
{
    var elapsed = DateTimeOffset.UtcNow - request.StartedAt;
    var index = Math.Min((int)(elapsed / step), request.Statuses.Length - 1);
    var status = request.Statuses[index];
    var isFirstDownloadStep = index == Array.IndexOf(request.Statuses, Downloading) && request.Statuses.Length > 1;
    double? progress = status != Downloading ? null : request.IsPaused ? 0.42 : request.Movie.Progress ?? Math.Min(0.95, elapsed.TotalSeconds / 20);
    var isPaused = status == Downloading && request.IsPaused;
    var isWatchable = request.Movie.WaitSeconds is not null && progress * 100 >= settings.WatchablePercent;
    long? eta = status != Downloading || isFirstDownloadStep || isPaused ? null : request.Movie.Progress is null ? Math.Max(60, 4000 - (long)elapsed.TotalSeconds * 60) : 5400;
    var wait = isWatchable ? request.Movie.WaitSeconds : eta is null ? null : request.Movie.WaitSeconds is { } seconds ? seconds + 60 : eta;
    return new RequestView(request.Id, request.Movie.TmdbId, request.Movie.ImdbId, Title(request.Movie, lang), request.Movie.Year, request.Movie.PosterUrl, status,
        progress,
        eta,
        request.CreatedAt, request.UserIds.ContainsKey(user), status == Denied ? request.DenialReason : null, status == Denied ? Block(request) : null,
        isPaused, isWatchable, isPaused ? null : wait);
}

MovieResult Result(StubMovie movie, string lang, HttpContext context) => new(movie.TmdbId, movie.ImdbId, movie.Title, movie.OriginalTitle, movie.Year, movie.Overview, movie.PosterUrl,
    requests.Values.Where(request => request.Movie.TmdbId == movie.TmdbId && (IsActive(request) || IsBlocking(request))).Select(request => View(request, lang, User(context))).FirstOrDefault());

bool IsBlocking(StubRequest request) => View(request, "en", "").Block is not null;

bool IsActive(StubRequest request) => View(request, "en", "").Status is not (Ready or Denied);

AdminRequestView AdminView(StubRequest request, string lang)
{
    var view = View(request, lang, "");
    return new AdminRequestView(view, [new(request.Id, request.UserName), .. request.UserIds.Keys.Skip(1).Select(id => new Requester(Guid.Parse(id), "admin"))], request.TorrentName,
        view.Status == Failed ? request.Failure ?? FailureReason.TorrentMissing : null, request.ImportFailure, request.FailureDetail, request.TorrentHash,
        view.Status == Downloading ? (long)((2 + request.Movie.TmdbId * 0.7) * (1L << 30)) : null, request.IsExtra);
}

// Any movie an admin can find: also one that is only in the library.
StubMovie? Find(int tmdbId) => movies.FirstOrDefault(movie => movie.TmdbId == tmdbId)
    ?? libraryMovies.Where(movie => movie.TmdbId == tmdbId).Select(movie => new StubMovie(tmdbId, movie.Title, movie.Title, movie.Year ?? 0, null, null, [])).FirstOrDefault();

bool IsInLibrary(int tmdbId) => libraryMovies.Any(movie => movie.TmdbId == tmdbId);

// The movie's active request, or a new one of the admin; another version when there is one already.
StubRequest Adopt(StubMovie movie)
{
    var active = requests.Values.FirstOrDefault(request => request.Movie.TmdbId == movie.TmdbId && IsActive(request));
    var isExtra = IsInLibrary(movie.TmdbId) || active is not null && View(active, "en", "").Status == Downloading;
    if (active is not null && !isExtra) return active;
    var request = new StubRequest(Guid.NewGuid(), [], "admin", movie, DateTimeOffset.UtcNow) { IsExtra = isExtra };
    return requests[request.Id] = request;
}

var app = WebApplication.CreateBuilder(args).Build();
app.Use((context, next) =>
{
    // Shows what the plugin sent, so the forwarded identity can be checked.
    Console.WriteLine($"{context.Request.Method} {context.Request.Path}{context.Request.QueryString} user={context.Request.Headers[HopparrHeaders.UserId]} admin={context.Request.Headers[HopparrHeaders.IsAdmin]}");
    if (context.Request.Path.StartsWithSegments("/stub")) return next(context);
    if (context.Request.Headers[HopparrHeaders.Secret] == secret) return next(context);
    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
    return Task.CompletedTask;
});
app.MapGet("/api/search", async (string q, string lang, HttpContext context) =>
{
    if (q.EndsWith("slow")) await Task.Delay(3000);
    var term = q.Replace("slow", "").Replace("late", "").Trim();
    return movies
        .Select(movie => movie with { Title = Title(movie, lang) })
        .Where(movie => movie.Title.Contains(term, StringComparison.OrdinalIgnoreCase) || movie.OriginalTitle.Contains(term, StringComparison.OrdinalIgnoreCase) || movie.ImdbId == term)
        .Select(movie => Result(movie, lang, context));
});
app.MapGet("/api/movies/{tmdbId:int}", (int tmdbId, string lang, HttpContext context) =>
    movies.FirstOrDefault(movie => movie.TmdbId == tmdbId) is { } movie ? Results.Ok(Result(movie with { Title = Title(movie, lang) }, lang, context)) : Error(404, ErrorCode.MovieNotFound));
app.MapPost("/api/requests", async (CreateRequest create, string? lang, HttpContext context) =>
{
    var movie = movies.Single(movie => movie.TmdbId == create.TmdbId);
    if (movie.Refusal is { } reason) return Results.Conflict(new RequestRefusal(reason));
    if (requests.Values.Any(request => request.Movie == movie && IsBlocking(request))) return Results.Conflict(new RequestRefusal(RefusalReason.Denied));
    var user = User(context);
    var request = requests.Values.FirstOrDefault(request => request.Movie == movie && IsActive(request)) ?? new StubRequest(Guid.NewGuid(), [], "anna", movie, DateTimeOffset.UtcNow);
    request.UserIds[user] = true;
    requests[request.Id] = request;
    for (var waited = 0; waited < 5 && View(request, "en", user).Status == Searching; waited++) await Task.Delay(1000);
    return Results.Ok(View(request, lang ?? "en", user));
});
app.MapGet("/api/requests", (string lang, HttpContext context) =>
    requests.Values.Where(request => request.UserIds.ContainsKey(User(context))).OrderByDescending(request => request.CreatedAt).Select(request => View(request, lang, User(context))));
app.MapGet("/api/downloads", (string lang, HttpContext context) =>
    requests.Values.Select(request => View(request, lang, User(context))).Where(view => view.IsWatchable));
app.MapGet("/api/requests/{id:guid}", (Guid id, string lang, HttpContext context) =>
    requests.TryGetValue(id, out var request) ? Results.Ok(View(request, lang, User(context))) : Results.NotFound());

StubSeries.Map(app, step, () => settings.DenialDays);

app.MapGet("/api/reports", (HttpContext context) => reports.Where(r => r.User == User(context)).Select(r => r.Report).Reverse());
app.MapPost("/api/reports", (CreateReport body, HttpContext context) =>
{
    if (body.Problem == ReportProblem.Other && string.IsNullOrWhiteSpace(body.Message)) return Error(400, ErrorCode.InvalidInput);
    var report = new ReportView(Guid.NewGuid(), body.Item, body.Problem, string.IsNullOrWhiteSpace(body.Message) ? null : body.Message, ReportStatus.Open, DateTimeOffset.UtcNow);
    reports.Add((report, User(context)));
    return Results.Ok(report);
});

var admin = app.MapGroup("/api/admin").AddEndpointFilter(async (context, next) =>
    context.HttpContext.Request.Headers[HopparrHeaders.IsAdmin] == "true" ? await next(context) : Results.StatusCode(403));
admin.MapGet("/requests", (string lang, int finished) =>
{
    var newest = requests.Values.OrderByDescending(request => request.CreatedAt).ToList();
    var closed = newest.Where(request => !IsActive(request) && !IsBlocking(request)).ToList();
    return new AdminRequests([.. newest.Except(closed.Skip(finished)).Select(request => AdminView(request, lang))], closed.Count > finished);
});
admin.MapPost("/requests/{id:guid}/stop", (Guid id, StopDownload body, string lang) =>
{
    if (!requests.TryGetValue(id, out var request)) return Error(404, ErrorCode.RequestNotFound);
    if (View(request, lang, "").Status != Downloading) return Error(409, ErrorCode.WrongStatus);
    stops.Enqueue(body);
    request.Restart([Stopped]);
    return Results.Ok(AdminView(request, lang));
});
admin.MapPost("/requests/{id:guid}/{action:regex(^(approve|deny|allow|pause|resume)$)}", (Guid id, string action, DenyRequest? body, string lang) =>
{
    if (!requests.TryGetValue(id, out var request)) return Error(404, ErrorCode.RequestNotFound);
    RequestStatus[] allowed = action switch
    {
        "approve" => [WaitingForApproval, Stopped, Failed],
        "deny" => [WaitingForApproval, NotFound, Stopped, Failed],
        "allow" => [Denied],
        _ => [Downloading],
    };
    if (!allowed.Contains(View(request, lang, "").Status)) return Error(409, ErrorCode.WrongStatus);
    switch (action)
    {
        case "approve": request.Restart([Searching, Downloading, Downloading, Downloading, Importing, Ready]); break;
        case "deny":
            request.DenialReason = string.IsNullOrEmpty(body?.Reason) ? null : body.Reason;
            request.Restart([Denied]);
            break;
        case "allow": request.IsAllowed = true; break;
        default: request.IsPaused = action == "pause"; break;
    }
    return Results.Ok(AdminView(request, lang));
});
AdminReportView ShowReport((ReportView Report, string User) r) => StubScan.Findings.TryGetValue(r.Report.Id, out var finding)
    ? new(r.Report, null, finding) { Fix = StubScan.FixOf(r.Report).Status }
    : new(r.Report, new Requester(Guid.Parse(r.User), "anna"));
StubScan.Map(admin, app, report => reports.Add((report, "")));
admin.MapGet("/reports", (int closed) =>
{
    foreach (var (report, user) in reports.Where(r => r.Report.Status == ReportStatus.Open && StubScan.FixOf(r.Report).IsSolved).ToList())
        reports[reports.IndexOf((report, user))] = (report with { Status = ReportStatus.Resolved }, user);
    var others = reports.Where(r => r.Report.Status != ReportStatus.Open).Reverse().ToList();
    return new AdminReports([.. reports.Where(r => r.Report.Status == ReportStatus.Open).Concat(others.Take(closed)).OrderByDescending(r => r.Report.CreatedAt).Select(ShowReport)], others.Count > closed);
});
admin.MapGet("/reports/{id:guid}/fix", (Guid id) => StubScan.Preview(reports.Single(r => r.Report.Id == id).Report));
admin.MapPost("/reports/fix", (FixProblems body) =>
{
    var chosen = reports.Where(r => body.Reports.Contains(r.Report.Id)).ToList();
    StubScan.Fix(body, chosen.Select(r => r.Report));
    return chosen.Select(ShowReport);
});
admin.MapPost("/reports/{id:guid}/{action:regex(^(resolve|ignore)$)}", (Guid id, string action) =>
{
    var i = reports.FindIndex(r => r.Report.Id == id);
    if (i < 0) return Error(404, ErrorCode.ReportNotFound);
    if (reports[i].Report.Status != ReportStatus.Open) return Error(409, ErrorCode.WrongStatus);
    reports[i] = (reports[i].Report with { Status = action == "resolve" ? ReportStatus.Resolved : ReportStatus.Ignored }, reports[i].User);
    return Results.Ok(ShowReport(reports[i]));
});
// Closed ones, of a movie that is no longer there.
app.MapPost("/stub/reports/{count:int}", (int count) => reports.InsertRange(0, Enumerable.Range(1, count).Select(n => (new ReportView(Guid.NewGuid(),
    new ReportedItem(Guid.NewGuid(), ReportedKind.Movie, $"Old Movie {n:000}", 1900 + n, null, null, null, Guid.NewGuid(), null, null), ReportProblem.Audio, null,
    ReportStatus.Resolved, DateTimeOffset.UtcNow.AddDays(n - count - 1)), Guid.Empty.ToString()))));
admin.MapGet("/movies", async (string q, string lang) =>
{
    if (q.EndsWith(" slow")) await Task.Delay(3000);
    var term = q.Replace(" slow", "").Replace(" late", "");
    return movies
        .Concat(libraryMovies.Where(movie => movie.TmdbId is { } id && movies.All(known => known.TmdbId != id)).Select(movie => Find(movie.TmdbId!.Value)!))
        .Where(movie => movie.Title.Contains(term, StringComparison.OrdinalIgnoreCase) || movie.OriginalTitle.Contains(term, StringComparison.OrdinalIgnoreCase) || movie.ImdbId == q)
        .Select(movie => new AdminMovie(movie.TmdbId, movie.ImdbId, Title(movie, lang), movie.OriginalTitle, movie.Year, movie.PosterUrl, IsInLibrary(movie.TmdbId)));
});
admin.MapGet("/movies/{tmdbId:int}/releases", async (int tmdbId, string? q) =>
{
    if (site.Status == SiteStatus.LoginRequired) return Error(503, ErrorCode.SiteLoginRequired);
    if (site.Status == SiteStatus.LayoutChanged) return Error(503, ErrorCode.SiteLayoutChanged);
    if (Find(tmdbId) is not { } movie) return Error(404, ErrorCode.MovieNotFound);
    await Task.Delay(1500);
    if (q is not null) return Results.Ok(q == "nothing" ? [] : Releases(900, q, 2001).Take(2).Select(release => new MovieReleaseView(release with { Rejections = [RejectionReason.WrongMovie] }, null)));
    if (tmdbId == 4) return Results.Ok(Array.Empty<MovieReleaseView>());
    // The versions in the library come from the second release and those after it.
    var copies = libraryMovies.Where(m => m.TmdbId == tmdbId).SelectMany(m => m.Versions.Select(version => new LibraryCopy(m.ItemId, version.VersionId))).ToList();
    var downloading = requests.Values.Where(request => request.Movie.TmdbId == tmdbId && View(request, "en", "").Status == Downloading).Select(request => request.TorrentName).ToList();
    return Results.Ok(Releases(tmdbId, movie.OriginalTitle, movie.Year).Select((release, i) => new MovieReleaseView(
        release with { IsDownloading = downloading.Contains(release.Name) },
        i > 0 ? copies.ElementAtOrDefault(i - 1) : null)));
});
admin.MapPost("/movies/{tmdbId:int}/download", (int tmdbId, DownloadRelease release, string lang) =>
{
    if (Find(tmdbId) is not { } movie) return Error(404, ErrorCode.MovieNotFound);
    var request = Adopt(movie);
    request.Restart([Downloading, Downloading, Downloading, Importing, Ready]);
    (request.TorrentName, request.TorrentHash) = (release.Name, torrents[2].Hash);
    return Results.Ok(AdminView(request, lang));
});
admin.MapGet("/downloads", () => torrents);
admin.MapGet("/downloads/{hash}/videos", (string hash) => torrents.Any(torrent => torrent.Hash == hash) ? Results.Ok(Videos(hash)) : Error(404, ErrorCode.InvalidInput));
admin.MapPost("/movies/{tmdbId:int}/import", (int tmdbId, ImportVideo body, string lang) =>
{
    if (Find(tmdbId) is not { } movie) return Error(404, ErrorCode.MovieNotFound);
    if (torrents.FirstOrDefault(torrent => torrent.Hash == body.Hash) is not { } torrent || Videos(body.Hash).All(video => video.Path != body.Path)) return Error(400, ErrorCode.InvalidInput);
    var request = Adopt(movie);
    request.Restart([Importing, Importing, Ready]);
    (request.TorrentName, request.TorrentHash) = ($"{torrent.Name}: {body.Path}", torrent.Hash);
    return Results.Ok(AdminView(request, lang));
});
StubSeriesAdmin.Map(app, admin, () => site.Status);
app.MapPost("/stub/requests/{tmdbId:int}/{status}", (int tmdbId, RequestStatus status) => requests.Values.Single(request => request.Movie.TmdbId == tmdbId).Restart([status]));
app.MapPost("/stub/finished/{count:int}", (int count) =>
{
    foreach (var n in Enumerable.Range(1, count))
    {
        var movie = new StubMovie(5000 + n, $"Régi kérés {n:000}", $"Old Request {n:000}", 1900 + n % 120, null, "#4a5759", [Ready]);
        var request = new StubRequest(Guid.NewGuid(), [], "kata", movie, DateTimeOffset.UtcNow.AddDays(-10 - n)) { TorrentName = $"Old.Request.{n:000}.1080p.WEB-DL.H264.HUN-EXAMPLE" };
        requests[request.Id] = request;
    }
});
app.MapGet("/stub/stops", () => stops);
app.MapPost("/stub/denialDays/{days:int}", (int days) => { settings = settings with { DenialDays = days }; });
admin.MapGet("/settings", () => settings);
admin.MapPatch("/settings", (JsonObject body) =>
{
    var json = JsonSerializer.SerializeToNode(settings, JsonSerializerOptions.Web)!.AsObject();
    foreach (var (name, value) in body) json[name] = value?.DeepClone();
    var changed = json.Deserialize<ServerSettings>(JsonSerializerOptions.Web)!;
    return changed.RetryHours < 1 || changed.MissingEpisodeDays < 1 ? Error(400, ErrorCode.InvalidInput) : Results.Ok(settings = changed);
});
admin.MapGet("/users/limits", () => limits);
admin.MapPut("/users/limits", (RequestLimits body) =>
{
    if (body.Movies.Users.Concat(body.Series.Users).Any(user => (user.Mode == UserLimitMode.Custom) != (user.Limit is not null))) return Error(400, ErrorCode.InvalidInput);
    settings = settings with { GlobalLimit = body.Movies.Global, GlobalSeriesLimit = body.Series.Global };
    return Results.Ok(limits = new RequestLimits(Merge(limits.Movies, body.Movies), Merge(limits.Series, body.Series)));

    static KindLimits Merge(KindLimits old, KindLimits changed) => changed with
    {
        Users = [.. old.Users.ExceptBy(changed.Users.Select(user => user.UserId), user => user.UserId), .. changed.Users.Where(user => user.Mode != UserLimitMode.Global)],
    };
});
admin.MapGet("/site", () => site);
admin.MapPut("/site/credentials", (SiteCredentials body) =>
{
    if (body.UserName == "" || body.Password == "") return Error(400, ErrorCode.InvalidInput);
    password = body.Password;
    return Results.Ok(site = site with { UserName = body.UserName, Status = SiteStatus.LoginRequired });
});
admin.MapPost("/site/login", (SiteLogin body) =>
    site.UserName is null ? Error(409, ErrorCode.SiteCredentialsMissing) :
    body.TwoFactorCode == "123456" || password == "without-2fa" && body.TwoFactorCode is null ? Results.Ok(site = site with { Status = SiteStatus.Ok }) : Error(422, ErrorCode.SiteLoginRejected));
admin.MapGet("/discord", () => discord);
admin.MapPut("/discord", (DiscordSettings body) => body.WebhookUrl is null or "" || body.WebhookUrl.StartsWith("https://discord.com/api/webhooks/")
    ? Results.Ok(discord = new DiscordView(!string.IsNullOrEmpty(body.WebhookUrl)))
    : Error(400, ErrorCode.InvalidInput));
admin.MapPost("/discord/test", () => discord.IsWebhookSet ? Results.Ok() : Error(409, ErrorCode.DiscordWebhookMissing));
admin.MapGet("/library", () => library == LibraryCheckStatus.Ok
    ? new LibraryView(library, null)
    : new LibraryView(library, "Permission denied : '/media/series/.hopparr-probe'", "/media/series"));

var inLibrary = admin.MapGroup("/library/movies");
inLibrary.MapGet("", (string? q, LibrarySort? sort, int? start) =>
{
    var found = libraryMovies.Where(movie => !isEmpty && (movie.Title.Contains(q ?? "", StringComparison.OrdinalIgnoreCase) || movie.ImdbId == q)).ToList();
    if (sort == LibrarySort.TitleDescending) found.Reverse();
    if (sort == LibrarySort.Newest) found = found.OrderByDescending(movie => movie.Year).ToList();
    return new LibraryPage(found.Skip(start ?? 0).Take(50).ToList(), found.Count);
});
inLibrary.MapGet("/{itemId:guid}/versions/{versionId:guid}/deletion", (Guid itemId, Guid versionId) =>
    libraryMovies.Find(movie => movie.ItemId == itemId) is { } movie ? Results.Ok(StubLibrary.Preview(movie, versionId)) : Error(404, ErrorCode.MovieNotFound));
inLibrary.MapPost("/{itemId:guid}/versions/{versionId:guid}/deletion", (Guid itemId, Guid versionId, DeleteLibraryFile body) =>
{
    Console.WriteLine($"DELETE {JsonSerializer.Serialize(body)}");
    var movie = libraryMovies.Single(movie => movie.ItemId == itemId);
    if (movie.Title == "Changing Tides" && StubLibrary.Changes++ == 0) return Error(409, ErrorCode.LibraryChanged);
    if (movie.Title == "Locked Door") return Error(503, ErrorCode.LibraryNotWritable);
    var (_, linkTarget, preview) = StubLibrary.Preview(movie, versionId);
    var withTorrents = body.Torrents.Count > 0;
    if (body.LinkTarget != linkTarget || (withTorrents && (!body.Torrents.SequenceEqual(preview.Torrents.Select(t => t.Hash)) || !body.OtherLinks.SequenceEqual(preview.OtherLinks))))
        return Error(409, ErrorCode.LibraryChanged);
    var deleted = withTorrents ? [.. preview.Files, .. preview.OtherLinks] : preview.Files;
    libraryMovies = libraryMovies
        .Select(m => m with { Versions = m.Versions.Where(version => !deleted.Contains(version.Path)).ToList() })
        .Where(m => m.Versions.Count > 0).ToList();
    return Results.Ok(new DeletionResult(deleted, movie.Title == "Two Cuts" ? ["/media/movies/Two Cuts (2011)/poster.jpg"] : []));
});
app.MapPost("/stub/empty/{value:bool}", (bool value) => isEmpty = value);
app.MapPost("/stub/site/{status}", (SiteStatus status) => site = site with { Status = status });
app.MapPost("/stub/library/{status}", (LibraryCheckStatus status) => library = status);
app.Run("http://127.0.0.1:8080");

static IResult Error(int status, ErrorCode code) => Results.Json(new ApiError(code), statusCode: status);

/// <summary>A few good ones and many bad ones, as a popular movie has.</summary>
static IEnumerable<ReleaseView> Releases(int id, string title, int year)
{
    (string Tags, Quality Quality, string[] Audio, string[] Subtitles, double GiB, int Seeders, RejectionReason[] Rejections)[] releases =
    [
        ("720p.BluRay.x264.HUN.ENG", Quality.BluRay720, ["hu", "en"], ["hu", "en"], 5.4, 214, []),
        ("1080p.WEB-DL.DDP5.1.H264.HUN.ENG", Quality.WebDl1080, ["hu", "en"], ["hu"], 6.8, 131, []),
        ("1080p.BluRay.x264.HUN", Quality.BluRay1080, ["hu"], [], 9.6, 48, []),
        ("2160p.WEB-DL.DV.HDR.H265.HUN.ENG", Quality.WebDl2160, ["hu", "en"], ["hu", "en"], 18.3, 77, [RejectionReason.QualityNotAllowed]),
        ("1080p.BluRay.REMUX.AVC.DTS-HD.MA.5.1.HUN.ENG", Quality.Remux1080, ["hu", "en"], ["hu", "en", "de"], 31.2, 35, [RejectionReason.TooLarge]),
        ("720p.WEB-DL.H264.ENG", Quality.WebDl720, ["en"], [], 3.1, 0, [RejectionReason.TooFewSeeders, RejectionReason.LanguageNotAccepted]),
        ("DVDRip.XviD.HUN", Quality.Sd, ["hu"], [], 1.4, 12, [RejectionReason.QualityNotAllowed]),
        ("CAM.x264.GERMAN.BLOCKED", Quality.Cam, ["de"], [], 0.7, 3, [RejectionReason.QualityNotAllowed, RejectionReason.TooSmall, RejectionReason.BlockedWord, RejectionReason.LanguageNotAccepted]),
        ("EXTRAS.ONLY", Quality.Unknown, [], [], 0.9, 1, [RejectionReason.WrongMovie, RejectionReason.ExtrasOnly, RejectionReason.QualityUnknown, RejectionReason.LanguageNotAccepted]),
    ];
    var more = Enumerable.Range(1, 30).Select(n => releases[3 + n % 6] with { Seeders = n, Tags = $"{releases[3 + n % 6].Tags}.v{n}" });
    return releases.Concat(more).Select((release, i) => new ReleaseView($"{id}{i:000}",
        $"{title.Replace(' ', '.')}.{year}.{release.Tags}-EXAMPLE", release.Quality, release.Audio, release.Subtitles,
        (long)(release.GiB * (1L << 30)), release.Seeders, release.Rejections, new Uri($"https://site.example/torrent/{id}{i:000}"),
        new DateTimeOffset(2024, 3, 5, 12, 0, 0, TimeSpan.Zero).AddDays(i), IsAudioGuessed: i % 3 == 2, IsDownloading: false));
}

static string User(HttpContext context) => context.Request.Headers[HopparrHeaders.UserId].ToString();

sealed record StubMovie(int TmdbId, string Title, string OriginalTitle, int Year, string? Overview, string? Color, RequestStatus[] Statuses, RefusalReason? Refusal = null, long? WaitSeconds = null, double? Progress = null)
{
    public string? ImdbId => TmdbId == 4 ? null : $"tt{TmdbId:0000000}";

    public string? PosterUrl => Color is null ? null : "data:image/svg+xml," + Uri.EscapeDataString(
        $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 200 300'><rect width='200' height='300' fill='{Color}'/><circle cx='100' cy='130' r='50' fill='white' opacity='.4'/></svg>");
}

sealed record StubRequest(Guid Id, ConcurrentDictionary<string, bool> UserIds, string UserName, StubMovie Movie, DateTimeOffset CreatedAt)
{
    public RequestStatus[] Statuses { get; private set; } = Movie.Statuses;
    public DateTimeOffset StartedAt { get; private set; } = CreatedAt;
    public string? TorrentName { get; set; }
    public FailureReason? Failure { get; set; }
    public ImportFailure? ImportFailure { get; set; }
    public string? FailureDetail { get; set; }
    public string? TorrentHash { get; set; }
    public bool IsExtra { get; init; }
    public bool IsPaused { get; set; }
    public bool IsAllowed { get; set; }
    public string? DenialReason { get; set; } = Movie.TmdbId == 3 ? "It is on another service, <b>sorry</b>." : null;

    public void Restart(RequestStatus[] statuses)
    {
        (Statuses, StartedAt) = (statuses, DateTimeOffset.UtcNow);
        (Failure, ImportFailure, FailureDetail) = (null, null, null);
        (IsPaused, IsAllowed) = (false, false);
    }
}

/// <summary>Movies already in the library: one of every kind, hostile names, and many ordinary ones.</summary>
static class StubLibrary
{
    /// <summary>How often the deletion of "Changing Tides" was tried; the first time something has changed.</summary>
    public static int Changes { get; set; }

    public static List<LibraryMovieView> Create() =>
    [
        Movie("A Plain Link", 2019, Version("A Plain Link (2019)", LibraryFileKind.Link)),
        Movie("Broken Compass", 2014, Version("Broken Compass (2014)", LibraryFileKind.BrokenLink)),
        Movie("Changing Tides", 2016, Version("Changing Tides (2016)", LibraryFileKind.Link)),
        Movie("Double Feature One", 2001, Version("Double Feature One (2001)", LibraryFileKind.Link)),
        Movie("Double Feature Two", 2003, Version("Double Feature Two (2003)", LibraryFileKind.Link)),
        Movie("Home Recording", 2008, Version("Home Recording (2008)", LibraryFileKind.RealFile) with { Resolution = 480 }),
        Movie("Locked Door", 2017, Version("Locked Door (2017)", LibraryFileKind.Link) with { Resolution = 720 }),
        Movie("No Identity", null, Version("No Identity", LibraryFileKind.Link)) with { TmdbId = null },
        Movie("No TMDB ID", 2006, Version("No TMDB ID (2006)", LibraryFileKind.Link)) with { TmdbId = null, ImdbId = "tt0000002" },
        Movie("Old Summer", 1999, Version("Old Summer (1999)", LibraryFileKind.Link)) with { TmdbId = 8, ImdbId = "tt0000008" },
        Movie("Other Kinds", 1999, Version("Other Kinds (1999)", LibraryFileKind.Missing), Version("Other Kinds (1999) - outside", LibraryFileKind.OutsideLibrary),
            Version("Other Kinds (1999) - linked", LibraryFileKind.InLinkedFolder), Version("Other Kinds (1999) - disc", LibraryFileKind.Folder)),
        Movie("Two Cuts", 2011, Version("Two Cuts (2011) - 1080p", LibraryFileKind.Link), Version("Two Cuts (2011) - 720p", LibraryFileKind.Link) with { Resolution = 720, SizeBytes = 5L << 30, AudioLanguages = ["hu"] }),
        Movie("<img src=x onerror=\"document.title='hacked'\">", 2020, Version("<b>bold</b> \"quoted\" \u202Egnp.exe ../../etc", LibraryFileKind.Link) with { AudioLanguages = ["<i>x</i>", "hu"], SubtitleLanguages = [] }),
        .. Enumerable.Range(1, 120).Select(n => Movie($"Shelf Filler {n:000}", 1900 + n, Version($"Shelf Filler {n:000} ({1900 + n})", LibraryFileKind.Link))),
    ];

    public static VersionDeletionPreview Preview(LibraryMovieView movie, Guid versionId)
    {
        var version = movie.Versions.Single(version => version.VersionId == versionId);
        var isDouble = movie.Title.StartsWith("Double Feature");
        return new VersionDeletionPreview(version.Path,
            version.Kind == LibraryFileKind.RealFile ? null : version.Path.Replace("/media/movies", "/downloads") + (movie.Title == "Changing Tides" && Changes > 0 ? ".new" : ""),
            new DeletionPreview([version.Path, version.Path.Replace(".mkv", ".hu.srt")],
            version.Kind is LibraryFileKind.RealFile or LibraryFileKind.BrokenLink ? [] : [new($"{(isDouble ? "double" : versionId.ToString("N"))}", isDouble ? "Double.Feature.Collection.1080p-EXAMPLE" : $"{movie.Title.Replace(' ', '.')}.1080p-EXAMPLE", isDouble ? 187_000 : 0)],
            isDouble ? [movie.Title.EndsWith("One") ? "/media/movies/Double Feature Two (2003)/Double Feature Two (2003).mkv" : "/media/movies/Double Feature One (2001)/Double Feature One (2001).mkv"] : []));
    }

    private static int lastId = 1000;

    private static LibraryMovieView Movie(string title, int? year, params LibraryVersion[] versions) =>
        new(Guid.NewGuid(), title, year, title == "Home Recording" ? "tt7777777" : null, ++lastId, versions);

    private static LibraryVersion Version(string name, LibraryFileKind kind) =>
        new(Guid.NewGuid(), $"/media/movies/{name.Split(" - ")[0]}/{name}.mkv", kind, kind == LibraryFileKind.BrokenLink ? null : 9L << 30, kind == LibraryFileKind.BrokenLink ? null : 1080, ["hu", "en"], ["hu"]);
}
