#:sdk Microsoft.NET.Sdk.Web
#:project ../src/Hopparr.Contracts/Hopparr.Contracts.csproj
#:property PublishAot=false

// A stand-in for the Hopparr container, with invented movies: ./dev.sh run dev/stub.cs
// Each movie's request walks through the statuses listed for it, one step every few seconds.
// The admin's side starts with every problem there is: no nCore login, no webhook, and a request in each state that needs the admin.
// POST /stub/site/{status}, /stub/library/{status} and /stub/empty/{isEmpty} set the states that no admin call can reach.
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
var libraryMovies = StubLibrary.Create();
var isEmpty = false;

string Title(StubMovie movie, string lang) => lang == "hu" ? movie.Title : movie.OriginalTitle;

RequestBlock? Block(StubRequest request) => settings.DenialDays is not { } days ? new RequestBlock(null)
    : request.StartedAt.AddDays(days) is var until && until > DateTimeOffset.UtcNow ? new RequestBlock(until) : null;

RequestView View(StubRequest request, string lang, string user)
{
    var elapsed = DateTimeOffset.UtcNow - request.StartedAt;
    var index = Math.Min((int)(elapsed / step), request.Statuses.Length - 1);
    var status = request.Statuses[index];
    var isFirstDownloadStep = index == Array.IndexOf(request.Statuses, Downloading) && request.Statuses.Length > 1;
    return new RequestView(request.Id, request.Movie.TmdbId, request.Movie.ImdbId, Title(request.Movie, lang), request.Movie.Year, request.Movie.PosterUrl, status,
        status == Downloading ? Math.Min(0.95, elapsed.TotalSeconds / 20) : null,
        status == Downloading && !isFirstDownloadStep ? Math.Max(60, 4000 - (long)elapsed.TotalSeconds * 60) : null,
        request.CreatedAt, request.UserIds.ContainsKey(user), status == Denied ? request.DenialReason : null, status == Denied ? Block(request) : null);
}

MovieResult Result(StubMovie movie, string lang, HttpContext context) => new(movie.TmdbId, movie.ImdbId, movie.Title, movie.OriginalTitle, movie.Year, movie.Overview, movie.PosterUrl,
    requests.Values.Where(request => request.Movie.TmdbId == movie.TmdbId && (IsActive(request) || IsBlocking(request))).Select(request => View(request, lang, User(context))).FirstOrDefault());

bool IsBlocking(StubRequest request) => View(request, "en", "").Block is not null;

bool IsActive(StubRequest request) => View(request, "en", "").Status is not (Ready or Denied);

AdminRequestView AdminView(StubRequest request, string lang)
{
    var view = View(request, lang, "");
    return new AdminRequestView(view, [new(Guid.NewGuid(), request.UserName), .. request.UserIds.Keys.Skip(1).Select(id => new Requester(Guid.Parse(id), "admin"))], request.TorrentName,
        view.Status == Failed ? request.Failure ?? FailureReason.TorrentMissing : null, request.ImportFailure, request.FailureDetail, request.Replaces);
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
app.MapGet("/api/requests/{id:guid}", (Guid id, string lang, HttpContext context) =>
    requests.TryGetValue(id, out var request) ? Results.Ok(View(request, lang, User(context))) : Results.NotFound());

var admin = app.MapGroup("/api/admin").AddEndpointFilter(async (context, next) =>
    context.HttpContext.Request.Headers[HopparrHeaders.IsAdmin] == "true" ? await next(context) : Results.StatusCode(403));
admin.MapGet("/requests", (string lang) => requests.Values.OrderByDescending(request => request.CreatedAt).Select(request => AdminView(request, lang)));
admin.MapPost("/requests/{id:guid}/{action:regex(^(approve|deny)$)}", (Guid id, string action, DenyRequest? body, string lang) =>
{
    if (!requests.TryGetValue(id, out var request)) return Error(404, ErrorCode.RequestNotFound);
    var status = View(request, lang, "").Status;
    if (action == "approve" ? status != WaitingForApproval : status is not (WaitingForApproval or NotFound or Failed)) return Error(409, ErrorCode.WrongStatus);
    request.DenialReason = string.IsNullOrEmpty(body?.Reason) ? null : body.Reason;
    request.Restart(action == "approve" ? [Searching, Downloading, Downloading, Downloading, Importing, Ready] : [Denied]);
    return Results.Ok(AdminView(request, lang));
});
admin.MapGet("/movies/{tmdbId:int}/releases", async (int tmdbId) =>
{
    if (site.Status == SiteStatus.LoginRequired) return Error(503, ErrorCode.SiteLoginRequired);
    if (site.Status == SiteStatus.LayoutChanged) return Error(503, ErrorCode.SiteLayoutChanged);
    if (movies.FirstOrDefault(movie => movie.TmdbId == tmdbId) is not { } movie) return Error(404, ErrorCode.MovieNotFound);
    await Task.Delay(1500);
    return Results.Ok(tmdbId == 4 ? [] : Releases(movie.TmdbId, movie.OriginalTitle, movie.Year));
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
app.MapPost("/stub/denialDays/{days:int}", (int days) => { settings = settings with { DenialDays = days }; });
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

var inLibrary = admin.MapGroup("/library/movies");
inLibrary.MapGet("", (string? q, LibrarySort? sort, int? start) =>
{
    var found = libraryMovies.Where(movie => !isEmpty && (movie.Title.Contains(q ?? "", StringComparison.OrdinalIgnoreCase) || movie.ImdbId == q)).ToList();
    if (sort == LibrarySort.TitleDescending) found.Reverse();
    if (sort == LibrarySort.Newest) found = found.OrderByDescending(movie => movie.Year).ToList();
    return new LibraryPage(found.Skip(start ?? 0).Take(50).ToList(), found.Count);
});
inLibrary.MapGet("/{itemId:guid}/releases", (Guid itemId) =>
{
    var movie = libraryMovies.Single(movie => movie.ItemId == itemId);
    return movie.TmdbId is null ? Error(409, ErrorCode.MovieNotIdentified) : Results.Ok(Releases(movie.TmdbId.Value, movie.Title, movie.Year ?? 0).Select((release, i) => release with { IsInLibrary = i == 1 }));
});
inLibrary.MapPost("/{itemId:guid}/versions/{versionId:guid}/replace", (Guid itemId, Guid versionId, DownloadRelease release, string lang) =>
{
    var movie = libraryMovies.Single(movie => movie.ItemId == itemId);
    var stub = new StubMovie(movie.TmdbId!.Value, movie.Title, movie.Title, movie.Year ?? 0, null, null, []);
    var request = new StubRequest(Guid.NewGuid(), [], "admin", stub, DateTimeOffset.UtcNow) { TorrentName = release.Name, Replaces = movie.Versions.Single(version => version.VersionId == versionId).Path };
    request.Restart([Downloading, Downloading, Downloading, Importing, Ready]);
    requests[request.Id] = request;
    return Results.Ok(AdminView(request, lang));
});
inLibrary.MapGet("/{itemId:guid}/versions/{versionId:guid}/deletion", (Guid itemId, Guid versionId) =>
    libraryMovies.Find(movie => movie.ItemId == itemId) is { } movie ? Results.Ok(StubLibrary.Preview(movie, versionId)) : Error(404, ErrorCode.MovieNotFound));
inLibrary.MapPost("/{itemId:guid}/versions/{versionId:guid}/deletion", (Guid itemId, Guid versionId, DeleteLibraryFile body) =>
{
    Console.WriteLine($"DELETE {System.Text.Json.JsonSerializer.Serialize(body)}");
    var movie = libraryMovies.Single(movie => movie.ItemId == itemId);
    if (movie.Title == "Changing Tides" && StubLibrary.Changes++ == 0) return Error(409, ErrorCode.LibraryChanged);
    if (movie.Title == "Locked Door") return Error(503, ErrorCode.LibraryNotWritable);
    var preview = StubLibrary.Preview(movie, versionId);
    var withTorrents = body.Torrents.Count > 0;
    if (body.LinkTarget != preview.LinkTarget || (withTorrents && (!body.Torrents.SequenceEqual(preview.Torrents.Select(t => t.Hash)) || !body.OtherLinks.SequenceEqual(preview.OtherLinks))))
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
        DateTimeOffset.UnixEpoch.AddDays(i), IsInLibrary: false));
}

static string User(HttpContext context) => context.Request.Headers[HopparrHeaders.UserId].ToString();

sealed record StubMovie(int TmdbId, string Title, string OriginalTitle, int Year, string? Overview, string? Color, RequestStatus[] Statuses, RefusalReason? Refusal = null)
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
    public string? Replaces { get; init; }
    public string? DenialReason { get; set; } = Movie.TmdbId == 3 ? "It is on another service, <b>sorry</b>." : null;

    public void Restart(RequestStatus[] statuses)
    {
        (Statuses, StartedAt) = (statuses, DateTimeOffset.UtcNow);
        (Failure, ImportFailure, FailureDetail) = (null, null, null);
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
        Movie("Home Recording", 2008, Version("Home Recording (2008)", LibraryFileKind.RealFile)),
        Movie("Locked Door", 2017, Version("Locked Door (2017)", LibraryFileKind.Link)),
        Movie("No Identity", null, Version("No Identity", LibraryFileKind.Link)) with { TmdbId = null },
        Movie("Other Kinds", 1999, Version("Other Kinds (1999)", LibraryFileKind.Missing), Version("Other Kinds (1999) - outside", LibraryFileKind.OutsideLibrary),
            Version("Other Kinds (1999) - linked", LibraryFileKind.InLinkedFolder), Version("Other Kinds (1999) - disc", LibraryFileKind.Folder)),
        Movie("Two Cuts", 2011, Version("Two Cuts (2011) - 1080p", LibraryFileKind.Link), Version("Two Cuts (2011) - 720p", LibraryFileKind.Link) with { Height = 720, SizeBytes = 5L << 30, AudioLanguages = ["hu"] }),
        Movie("<img src=x onerror=\"document.title='hacked'\">", 2020, Version("<b>bold</b> \"quoted\" \u202Egnp.exe ../../etc", LibraryFileKind.Link) with { AudioLanguages = ["<i>x</i>", "hu"], SubtitleLanguages = [] }),
        .. Enumerable.Range(1, 120).Select(n => Movie($"Shelf Filler {n:000}", 1900 + n, Version($"Shelf Filler {n:000} ({1900 + n})", LibraryFileKind.Link))),
    ];

    public static DeletionPreview Preview(LibraryMovieView movie, Guid versionId)
    {
        var version = movie.Versions.Single(version => version.VersionId == versionId);
        var isDouble = movie.Title.StartsWith("Double Feature");
        return new DeletionPreview(version.Path,
            version.Kind == LibraryFileKind.RealFile ? null : version.Path.Replace("/media/movies", "/downloads") + (movie.Title == "Changing Tides" && Changes > 0 ? ".new" : ""),
            [version.Path, version.Path.Replace(".mkv", ".hu.srt")],
            version.Kind is LibraryFileKind.RealFile or LibraryFileKind.BrokenLink ? [] : [new($"{(isDouble ? "double" : versionId.ToString("N"))}", isDouble ? "Double.Feature.Collection.1080p-EXAMPLE" : $"{movie.Title.Replace(' ', '.')}.1080p-EXAMPLE", isDouble ? 187_000 : 0)],
            isDouble ? [movie.Title.EndsWith("One") ? "/media/movies/Double Feature Two (2003)/Double Feature Two (2003).mkv" : "/media/movies/Double Feature One (2001)/Double Feature One (2001).mkv"] : []);
    }

    private static LibraryMovieView Movie(string title, int? year, params LibraryVersion[] versions) =>
        new(Guid.NewGuid(), title, year, title == "Home Recording" ? "tt7777777" : null, 1000 + title.Length, versions);

    private static LibraryVersion Version(string name, LibraryFileKind kind) =>
        new(Guid.NewGuid(), $"/media/movies/{name.Split(" - ")[0]}/{name}.mkv", kind, kind == LibraryFileKind.BrokenLink ? null : 9L << 30, kind == LibraryFileKind.BrokenLink ? null : 1080, ["hu", "en"], ["hu"]);
}
