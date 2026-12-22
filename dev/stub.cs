#:sdk Microsoft.NET.Sdk.Web
#:project ../src/Hopparr.Contracts/Hopparr.Contracts.csproj
#:property PublishAot=false

// A stand-in for the Hopparr container, with invented movies: ./dev.sh run dev/stub.cs
// Each movie's request walks through the statuses listed for it, one step every few seconds.
// The admin's side starts with every problem there is: no nCore login, no webhook, and a request in each state that needs the admin.
// POST /stub/site/{status} and /stub/library/{status} set the states that no admin call can reach.
using System.Collections.Concurrent;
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
];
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

var settings = ServerSettings.Default;
var limits = new ConcurrentDictionary<Guid, UserLimit>();
var site = new SiteView("ncore", SiteStatus.LoginRequired, null);
var discord = new DiscordView(false);
var library = LibraryCheckStatus.Ok;

string Title(StubMovie movie, string lang) => lang == "hu" ? movie.Title : movie.OriginalTitle;

RequestView View(StubRequest request, string lang, string user)
{
    var elapsed = DateTimeOffset.UtcNow - request.StartedAt;
    var index = Math.Min((int)(elapsed / step), request.Statuses.Length - 1);
    var status = request.Statuses[index];
    var isFirstDownloadStep = index == Array.IndexOf(request.Statuses, Downloading) && request.Statuses.Length > 1;
    return new RequestView(request.Id, request.Movie.TmdbId, null, Title(request.Movie, lang), request.Movie.Year, request.Movie.PosterUrl, status,
        status == Downloading ? Math.Min(0.95, elapsed.TotalSeconds / 20) : null,
        status == Downloading && !isFirstDownloadStep ? Math.Max(60, 4000 - (long)elapsed.TotalSeconds * 60) : null,
        request.CreatedAt, request.UserIds.ContainsKey(user));
}

bool IsActive(StubRequest request) => View(request, "en", "").Status is not (Ready or Denied);

AdminRequestView AdminView(StubRequest request, string lang)
{
    var view = View(request, lang, "");
    return new AdminRequestView(view, [new(Guid.NewGuid(), request.UserName), .. request.UserIds.Keys.Skip(1).Select(id => new Requester(Guid.Parse(id), "admin"))], request.TorrentName,
        view.Status == Failed ? request.Failure ?? FailureReason.TorrentMissing : null, request.ImportFailure, request.FailureDetail);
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
    var term = q.Replace("slow", "").Trim();
    return movies
        .Select(movie => movie with { Title = Title(movie, lang) })
        .Where(movie => movie.Title.Contains(term, StringComparison.OrdinalIgnoreCase) || movie.OriginalTitle.Contains(term, StringComparison.OrdinalIgnoreCase))
        .Select(movie => new MovieResult(movie.TmdbId, null, movie.Title, movie.OriginalTitle, movie.Year, movie.Overview, movie.PosterUrl,
            requests.Values.Where(request => request.Movie.TmdbId == movie.TmdbId && IsActive(request)).Select(request => View(request, lang, User(context))).FirstOrDefault()));
});
app.MapPost("/api/requests", async (CreateRequest create, string? lang, HttpContext context) =>
{
    var movie = movies.Single(movie => movie.TmdbId == create.TmdbId);
    if (movie.Refusal is { } reason) return Results.Conflict(new RequestRefusal(reason));
    var user = User(context);
    var request = requests.Values.FirstOrDefault(request => request.Movie == movie && IsActive(request)) ?? new StubRequest(Guid.NewGuid(), [], "anna", movie, DateTimeOffset.UtcNow);
    request.UserIds[user] = true;
    requests[request.Id] = request;
    for (var waited = 0; waited < 5 && View(request, "en", user).Status == Searching; waited++) await Task.Delay(1000);
    return Results.Ok(View(request, lang ?? "en", user));
});
app.MapGet("/api/requests", (string lang, HttpContext context) =>
    requests.Values.Where(request => request.UserIds.ContainsKey(User(context))).OrderByDescending(request => request.CreatedAt).Select(request => View(request, lang, User(context))));
app.MapGet("/api/requests/{id:guid}", (Guid id, string lang, HttpContext context) =>
    requests.TryGetValue(id, out var request) ? Results.Ok(View(request, lang, User(context))) : Results.NotFound());

var admin = app.MapGroup("/api/admin").AddEndpointFilter(async (context, next) =>
    context.HttpContext.Request.Headers[HopparrHeaders.IsAdmin] == "true" ? await next(context) : Results.StatusCode(403));
admin.MapGet("/requests", (string lang) => requests.Values.OrderByDescending(request => request.CreatedAt).Select(request => AdminView(request, lang)));
admin.MapPost("/requests/{id:guid}/{action:regex(^(approve|deny)$)}", (Guid id, string action, string lang) =>
{
    if (!requests.TryGetValue(id, out var request)) return Error(404, ErrorCode.RequestNotFound);
    var status = View(request, lang, "").Status;
    if (action == "approve" ? status != WaitingForApproval : status is not (WaitingForApproval or NotFound or Failed)) return Error(409, ErrorCode.WrongStatus);
    request.Restart(action == "approve" ? [Searching, Downloading, Downloading, Downloading, Importing, Ready] : [Denied]);
    return Results.Ok(AdminView(request, lang));
});
admin.MapGet("/movies/{tmdbId:int}/releases", async (int tmdbId) =>
{
    if (site.Status == SiteStatus.LoginRequired) return Error(503, ErrorCode.SiteLoginRequired);
    if (site.Status == SiteStatus.LayoutChanged) return Error(503, ErrorCode.SiteLayoutChanged);
    if (movies.FirstOrDefault(movie => movie.TmdbId == tmdbId) is not { } movie) return Error(404, ErrorCode.MovieNotFound);
    await Task.Delay(1500);
    return Results.Ok(tmdbId == 4 ? [] : Releases(movie));
});
admin.MapPost("/movies/{tmdbId:int}/download", (int tmdbId, DownloadRelease release, string lang) =>
{
    var movie = movies.Single(movie => movie.TmdbId == tmdbId);
    if (movie.Refusal is { } reason) return Results.Conflict(new RequestRefusal(reason));
    var request = requests.Values.FirstOrDefault(request => request.Movie == movie && IsActive(request)) ?? new StubRequest(Guid.NewGuid(), [], "admin", movie, DateTimeOffset.UtcNow);
    requests[request.Id] = request;
    request.Restart([Downloading, Downloading, Downloading, Importing, Ready]);
    request.TorrentName = release.Name;
    return Results.Ok(AdminView(request, lang));
});
admin.MapGet("/settings", () => settings);
admin.MapPut("/settings", (ServerSettings body) => body.RetryHours < 1 ? Error(400, ErrorCode.InvalidInput) : Results.Ok(settings = body));
admin.MapGet("/users/limits", () => limits.Values);
admin.MapPut("/users/limits", (UserLimit body) =>
{
    if ((body.Mode == UserLimitMode.Custom) != (body.Limit is not null)) return Error(400, ErrorCode.InvalidInput);
    if (body.Mode == UserLimitMode.Global) limits.TryRemove(body.UserId, out _);
    else limits[body.UserId] = body;
    return Results.Ok(limits.Values);
});
admin.MapGet("/site", () => site);
admin.MapPut("/site/credentials", (SiteCredentials body) =>
    body.UserName == "" || body.Password == "" ? Error(400, ErrorCode.InvalidInput) : Results.Ok(site = site with { UserName = body.UserName, Status = SiteStatus.LoginRequired }));
admin.MapPost("/site/login", (SiteLogin body) =>
    site.UserName is null ? Error(409, ErrorCode.SiteCredentialsMissing) :
    body.TwoFactorCode == "123456" ? Results.Ok(site = site with { Status = SiteStatus.Ok }) : Error(422, ErrorCode.SiteLoginRejected));
admin.MapGet("/discord", () => discord);
admin.MapPut("/discord", (DiscordSettings body) => body.WebhookUrl is null or "" || body.WebhookUrl.StartsWith("https://discord.com/api/webhooks/")
    ? Results.Ok(discord = new DiscordView(!string.IsNullOrEmpty(body.WebhookUrl)))
    : Error(400, ErrorCode.InvalidInput));
admin.MapPost("/discord/test", () => discord.IsWebhookSet ? Results.Ok() : Error(409, ErrorCode.DiscordWebhookMissing));
admin.MapGet("/library", () => new LibraryView(library, library == LibraryCheckStatus.Ok ? null : "Permission denied : '/media/movies/.hopparr-probe'"));
app.MapPost("/stub/site/{status}", (SiteStatus status) => site = site with { Status = status });
app.MapPost("/stub/library/{status}", (LibraryCheckStatus status) => library = status);
app.Run("http://127.0.0.1:8080");

static IResult Error(int status, ErrorCode code) => Results.Json(new ApiError(code), statusCode: status);

/// <summary>A few good ones and many bad ones, as a popular movie has.</summary>
static IEnumerable<ReleaseView> Releases(StubMovie movie)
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
    return releases.Concat(more).Select((release, i) => new ReleaseView($"{movie.TmdbId}{i:000}",
        $"{movie.OriginalTitle.Replace(' ', '.')}.{movie.Year}.{release.Tags}-EXAMPLE", release.Quality, release.Audio, release.Subtitles,
        (long)(release.GiB * (1L << 30)), release.Seeders, release.Rejections, new Uri($"https://site.example/torrent/{movie.TmdbId}{i:000}")));
}

static string User(HttpContext context) => context.Request.Headers[HopparrHeaders.UserId].ToString();

sealed record StubMovie(int TmdbId, string Title, string OriginalTitle, int Year, string? Overview, string? Color, RequestStatus[] Statuses, RefusalReason? Refusal = null)
{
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

    public void Restart(RequestStatus[] statuses)
    {
        (Statuses, StartedAt) = (statuses, DateTimeOffset.UtcNow);
        (Failure, ImportFailure, FailureDetail) = (null, null, null);
    }
}
