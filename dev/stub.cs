#:sdk Microsoft.NET.Sdk.Web
#:project ../src/Hopparr.Contracts/Hopparr.Contracts.csproj
#:property PublishAot=false

// A stand-in for the Hopparr container, with invented movies: ./dev.sh run dev/stub.cs
// Each movie's request walks through the statuses listed for it, one step every few seconds.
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
    new(5, "A tél <b>királynője</b>", "Queen of Winter", 2018, "<img src=x onerror=\"document.title='hacked'\"> Ez a leírás szándékosan HTML-t tartalmaz.", "#f67280", [Downloading, Downloading, Importing, Ready]),
    new(6, "Slow Winter", "Slow Winter", 2020, "The search for this one takes longer than five seconds.", "#2a9d8f", [Searching, Searching, Downloading, Ready]),
];
var requests = new ConcurrentDictionary<Guid, StubRequest>();

RequestView View(StubRequest request)
{
    var elapsed = DateTimeOffset.UtcNow - request.CreatedAt;
    var index = Math.Min((int)(elapsed / step), request.Movie.Statuses.Length - 1);
    var status = request.Movie.Statuses[index];
    var isFirstDownloadStep = index == Array.IndexOf(request.Movie.Statuses, Downloading);
    return new RequestView(request.Id, request.Movie.TmdbId, null, request.Movie.Title, request.Movie.Year, request.Movie.PosterUrl, status,
        status == Downloading ? Math.Min(0.95, elapsed.TotalSeconds / 20) : null,
        status == Downloading && !isFirstDownloadStep ? 4000 - (long)elapsed.TotalSeconds * 60 : null,
        request.CreatedAt);
}

var app = WebApplication.CreateBuilder(args).Build();
app.Use((context, next) =>
{
    // Shows what the plugin sent, so the forwarded identity can be checked.
    Console.WriteLine($"{context.Request.Method} {context.Request.Path}{context.Request.QueryString} user={context.Request.Headers[HopparrHeaders.UserId]} admin={context.Request.Headers[HopparrHeaders.IsAdmin]}");
    if (context.Request.Headers[HopparrHeaders.Secret] == secret) return next(context);
    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
    return Task.CompletedTask;
});
app.MapGet("/api/search", async (string q, string lang) =>
{
    if (q.EndsWith("slow")) await Task.Delay(3000);
    var term = q.Replace("slow", "").Trim();
    return movies
        .Select(movie => lang == "hu" ? movie : movie with { Title = movie.OriginalTitle })
        .Where(movie => movie.Title.Contains(term, StringComparison.OrdinalIgnoreCase) || movie.OriginalTitle.Contains(term, StringComparison.OrdinalIgnoreCase))
        .Select(movie => new MovieResult(movie.TmdbId, null, movie.Title, movie.OriginalTitle, movie.Year, movie.Overview, movie.PosterUrl,
            requests.Values.Where(request => request.Movie.TmdbId == movie.TmdbId).Select(View).FirstOrDefault()));
});
app.MapPost("/api/requests", async (CreateRequest create, HttpContext context) =>
{
    var request = new StubRequest(Guid.NewGuid(), User(context), movies.Single(movie => movie.TmdbId == create.TmdbId), DateTimeOffset.UtcNow);
    requests[request.Id] = request;
    for (var waited = 0; waited < 5 && View(request).Status == Searching; waited++) await Task.Delay(1000);
    return View(request);
});
app.MapGet("/api/requests", (HttpContext context) =>
    requests.Values.Where(request => request.UserId == User(context)).OrderByDescending(request => request.CreatedAt).Select(View));
app.MapGet("/api/requests/{id:guid}", (Guid id, HttpContext context) =>
    requests.TryGetValue(id, out var request) && request.UserId == User(context) ? Results.Ok(View(request)) : Results.NotFound());
app.Run("http://127.0.0.1:8080");

static string User(HttpContext context) => context.Request.Headers[HopparrHeaders.UserId].ToString();

sealed record StubMovie(int TmdbId, string Title, string OriginalTitle, int Year, string? Overview, string? Color, RequestStatus[] Statuses)
{
    public string? PosterUrl => Color is null ? null : "data:image/svg+xml," + Uri.EscapeDataString(
        $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 200 300'><rect width='200' height='300' fill='{Color}'/><circle cx='100' cy='130' r='50' fill='white' opacity='.4'/></svg>");
}

sealed record StubRequest(Guid Id, string UserId, StubMovie Movie, DateTimeOffset CreatedAt);
