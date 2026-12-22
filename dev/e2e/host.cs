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
    new(1, "Vasrét", "Iron Meadow", "720p.BluRay.x264.HUN.ENG"),
    new(2, "Elveszett hang", "Lost Voice", "HDCAM.x264.HUN"), // The default profile rejects it.
    new(3, "Harmadik part", "Third Shore", "720p.BluRay.x264.HUN.ENG"),
    new(4, "Negyedik kapu", "Fourth Gate", "720p.BluRay.x264.HUN.ENG"),
];
var config = AppConfig.Read(Environment.GetEnvironmentVariable);
await ServerApp.Create(config, new FakeSite(movies), new FakeInternet(movies), TimeProvider.System).RunAsync();

sealed record Movie(int Id, string Hungarian, string English, string Tags)
{
    public string ImdbId => $"tt000000{Id}";
}

/// <summary>Offers one torrent per movie: /torrents/{id}.torrent, made by run.sh.</summary>
sealed class FakeSite(Movie[] movies) : ITorrentSite
{
    public string Id => "fake";

    public Task<IReadOnlyList<SiteTorrent>> SearchMovieAsync(MovieQuery query, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SiteTorrent>>(movies.Where(m => m.ImdbId == query.ImdbId).Select(m => new SiteTorrent(
            $"{m.Id}", $"{m.English.Replace(' ', '.')}.2020.{m.Tags}-E2E", 5L << 30, Seeders: 1, Leechers: 0,
            DateTimeOffset.UtcNow, m.ImdbId, IsHungarian: true, TorrentFormat.Hd)).ToList());

    public Task<TechInfo?> GetTechInfoAsync(string torrentId, CancellationToken ct) => Task.FromResult<TechInfo?>(null);

    public Uri DetailsUrl(string torrentId) => new($"https://site.example/{torrentId}");

    public Task<byte[]> DownloadTorrentAsync(string torrentId, CancellationToken ct) =>
        File.ReadAllBytesAsync($"/torrents/{torrentId}.torrent", ct);

    public Task LoginAsync(SiteCredentials credentials, string? twoFactorCode, CancellationToken ct) => Task.CompletedTask;

    public TimeSpan RequiredSeedTime(long downloadedBytes, double ratio) => TimeSpan.Zero;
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
                    Content = new StringContent(name == "movie" ? $$"""{"results":[{{string.Join(',', movies.Select(Json))}}]}""" : Json(movies[int.Parse(name) - 1])),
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
          "original_language": "en", "release_date": "2020-01-01", "runtime": 1, "poster_path": null, "overview": null,
          "release_dates": {"results": []}, "watch/providers": {"results": {}}, "translations": {"translations": []}
        }
        """;
}
