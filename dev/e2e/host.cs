#:sdk Microsoft.NET.Sdk.Web
#:project ../../src/Hopparr.Server/Hopparr.Server.csproj
#:property PublishAot=false

// The real Hopparr server with an invented torrent site, TMDB and Discord. Jellyfin and qBittorrent are the real ones.
// Used by run.sh, inside the Hopparr image.
using System.Net;
using Hopparr.Contracts;
using Hopparr.Server;
using Hopparr.Server.Sites;

Movie[] movies =
[
    new(1, "Vasrét", "Iron Meadow", "720p.BluRay.x264.HUN.ENG", "1080p.BluRay.x264.HUN.ENG"),
    new(2, "Elveszett hang", "Lost Voice", "HDCAM.x264.HUN"), // The default profile rejects it.
    new(3, "Harmadik part", "Third Shore", "720p.BluRay.x264.HUN.ENG"),
    new(4, "Negyedik kapu", "Fourth Gate", "720p.BluRay.x264.HUN.ENG"),
    new(5, "Ötödik út", "Fifth Road", "720p.BluRay.x264.HUN.ENG"), // From here on in the library already, see up.sh.
    new(6, "Hatodik hold", "Sixth Moon"),
    new(7, "Hetedik tó", "Seventh Lake"),
    new(8, "Nyolcadik hegy", "Eighth Hill", "720p.BluRay.x264.HUN.ENG", "1080p.WEB-DL.x264.HUN") { Minutes = 100 }, // Long enough to be watched early.
    new(9, "Kilencedik barlang", "Ninth Cave"),
];
var config = AppConfig.Read(Environment.GetEnvironmentVariable);
await ServerApp.Create(config, new FakeSite(movies), new FakeInternet(movies), TimeProvider.System).RunAsync();

sealed record Movie(int Id, string Hungarian, string English, params string[] Releases)
{
    public string ImdbId => $"tt000000{Id}";
    public int Minutes { get; init; } = 1;
}

/// <summary>The torrent of a movie's first release is /torrents/{id}-0.torrent, made by up.sh.</summary>
sealed class FakeSite(Movie[] movies) : ITorrentSite
{
    public string Id => "fake";

    public Task<IReadOnlyList<SiteTorrent>> SearchMovieAsync(MovieQuery query, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SiteTorrent>>(movies.Where(m => m.ImdbId == query.ImdbId).SelectMany(m => m.Releases.Select(
            (tags, index) => new SiteTorrent(
                $"{m.Id}-{index}", $"{m.English.Replace(' ', '.')}.2020.{tags}-E2E", 5L << 30, Seeders: 1, Leechers: 0,
                DateTimeOffset.UtcNow, m.ImdbId, IsHungarian: true, TorrentFormat.Hd))).ToList());

    public Task<IReadOnlyList<SiteTorrent>> SearchTextAsync(string text, CancellationToken ct) => throw new NotSupportedException();

    public Task<TechInfo?> GetTechInfoAsync(string torrentId, CancellationToken ct) => Task.FromResult<TechInfo?>(null);

    public Uri DetailsUrl(string torrentId) => new($"https://site.example/{torrentId}");

    public Task<byte[]> DownloadTorrentAsync(string torrentId, CancellationToken ct) =>
        File.ReadAllBytesAsync($"/torrents/{torrentId}.torrent", ct);

    public Task LoginAsync(SiteCredentials credentials, string? twoFactorCode, CancellationToken ct) => Task.CompletedTask;

    public TimeSpan RequiredSeedTime(long downloadedBytes, double ratio) => TimeSpan.FromHours(48);
}

/// <summary>Answers for TMDB, writes Discord messages to the log, and lets calls to Jellyfin and qBittorrent through.</summary>
sealed class FakeInternet(Movie[] movies) : DelegatingHandler(ServerApp.CreateHttpHandler())
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        switch (request.RequestUri!.Host)
        {
            case "api.themoviedb.org":
                var name = request.RequestUri.Segments[^1];
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(name switch
                    {
                        "movie" => $$"""{"results":[{{string.Join(',', movies.Select(Json))}}]}""",
                        ['t', 't', .. var id] => $$"""{"movie_results":[{"id":{{int.Parse(id)}}}]}""",
                        _ => Json(movies[int.Parse(name) - 1]),
                    }),
                };
            case "discord.com":
                Console.WriteLine("DISCORD " + await request.Content!.ReadAsStringAsync(ct));
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            case "hopparr-e2e-jellyfin" or "hopparr-e2e-qbittorrent":
                return await base.SendAsync(request, ct);
            default:
                throw new InvalidOperationException($"the test must not contact {request.RequestUri.Host}");
        }
    }

    private static string Json(Movie movie) => $$$"""
        {
          "id": {{{movie.Id}}}, "imdb_id": "{{{movie.ImdbId}}}", "title": "{{{movie.Hungarian}}}", "original_title": "{{{movie.English}}}",
          "original_language": "en", "release_date": "2020-01-01", "runtime": {{{movie.Minutes}}}, "poster_path": null, "overview": null,
          "release_dates": {"results": []}, "watch/providers": {"results": {}}, "translations": {"translations": []}, "vote_count": 10, "keywords": {"keywords": []}
        }
        """;
}
