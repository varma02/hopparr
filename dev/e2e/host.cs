#:sdk Microsoft.NET.Sdk.Web
#:project ../../src/Hopparr.Server/Hopparr.Server.csproj
#:property PublishAot=false

// The real Hopparr server with an invented torrent site, TMDB, TVDB and Discord. Jellyfin and qBittorrent are the real ones.
// Used by up.sh, inside the Hopparr image.
using System.Globalization;
using System.Net;
using System.Text.Json;
using Hopparr.Contracts;
using Hopparr.Server;
using Hopparr.Server.Shows;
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
// The first episode of Copper Lane aired the day before up.sh ran. The others follow only when a test moves the clock.
var today = DateOnly.Parse(Environment.GetEnvironmentVariable("E2E_TODAY")!, CultureInfo.InvariantCulture);
DateOnly[] copperLane = [today.AddDays(-2), today.AddDays(3), today.AddDays(10)];
var copperPack = Show.AirsAt(copperLane[2]).AddHours(2);
Show[] shows =
[
    new(101, "Ezüst kikötő", "Silver Harbor", [3, 3],
        new("silver-pack", "S01-S02.720p.WEB-DL.x264.HUN.ENG"), new("silver-1", "S01E01.720p.WEB-DL.x264.HUN.ENG")),
    new(102, "Réz utca", "Copper Lane", [],
        new("copper-1", "S01E01.720p.WEB-DL.x264.HUN.ENG") { Until = copperPack },
        new("copper-2", "S01E02.720p.WEB-DL.x264.HUN.ENG") { From = Show.AirsAt(copperLane[1]).AddMinutes(40), Until = copperPack },
        new("copper-3", "S01E03.720p.WEB-DL.x264.HUN.ENG") { From = Show.AirsAt(copperLane[2]).AddMinutes(5), Until = copperPack },
        new("copper-pack", "S01.720p.WEB-DL.x264.HUN.ENG") { From = copperPack }) { Airing = copperLane },
    new(103, "Borostyánmező", "Amber Field", [3], new SiteRelease("amber-pack", "S01.720p.WEB-DL.x264.HUN.ENG")),
    new(104, "Öreg folyó", "Old River", [4, 2], // In the library already, see test-series.sh.
        new("river-pack", "S01.720p.WEB-DL.x264.HUN.ENG"), new("river-other", "S01.1080p.BluRay.x264.HUN")),
    new(105, "Zöld torony", "Green Tower", [2, 2], new SiteRelease("green-pack", "S01-S02.720p.WEB-DL.x264.HUN.ENG")),
    new(106, "Csendes láp", "Quiet Marsh", [3, 1, 1],
        new("quiet-1", "S01.720p.WEB-DL.x264.HUN.ENG"), new("quiet-2", "S02.720p.WEB-DL.x264.HUN.ENG"), new("quiet-3", "S03.720p.WEB-DL.x264.HUN.ENG")),
    new(107, "Üres öböl", "Empty Bay", [2], new SiteRelease("empty-1", "S01.HDCAM.x264.HUN")), // The default profile rejects it.
    new(108, "Első fény", "First Light", [2], new SiteRelease("first-pack", "S01.720p.WEB-DL.x264.HUN.ENG")),
    new(109, "Kettévált patak", "Split Creek", [4], // The site has its only season as two.
        new("split-1", "S01.720p.WEB-DL.x264.HUN.ENG"), new("split-2", "S02.720p.WEB-DL.x264.HUN.ENG") { IsOld = true },
        new("split-cam", "S02.HDCAM.x264.HUN") { IsOld = true }) { AlternateSeasons = [2, 2] }, // The default profile rejects this one.
];
var config = AppConfig.Read(Environment.GetEnvironmentVariable);
var clock = new MovableClock(Path.Combine(config.DataPath, "e2e-clock"));
var site = new FakeSite(movies, shows, clock, Path.Combine(config.DataPath, "e2e-seed-seconds"));
var app = ServerApp.Create(config, site, new FakeInternet(movies, shows), clock);
// A tracker that has dropped its torrents.
app.MapGet("/unregistered", () => Results.Bytes("d14:failure reason20:Unregistered torrente"u8.ToArray(), "text/plain"));
await app.RunAsync();

/// <summary>The real time and the seconds in a file. A test writes the file; it survives a restart, as time does.</summary>
sealed class MovableClock(string file) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() =>
        base.GetUtcNow().AddSeconds(File.Exists(file) && long.TryParse(File.ReadAllText(file), out var seconds) ? seconds : 0);
}

sealed record Movie(int Id, string Hungarian, string English, params string[] Releases)
{
    public string ImdbId => $"tt000000{Id}";
    public int Minutes { get; init; } = 1;
}

/// <param name="Seasons">How many episodes each of them has. They aired years ago.</param>
sealed record Show(int Id, string Hungarian, string English, int[] Seasons, params SiteRelease[] Releases)
{
    private const string AirTimeOfDay = "21:00", Country = "usa";

    public string ImdbId => $"tt0000{Id}";

    /// <summary>The dates of the only season of a series that is still going on.</summary>
    public DateOnly[]? Airing { get; init; }

    /// <summary>How many of the same episodes each season has in TVDB's alternate order, if there is one.</summary>
    public int[]? AlternateSeasons { get; init; }

    public static DateTimeOffset AirsAt(DateOnly date) => AirTime.At(date, AirTimeOfDay, Country);

    private IEnumerable<(int Season, int Number, DateOnly Date, bool IsFinale)> Episodes => Airing is null
        ? Seasons.SelectMany((count, s) => Enumerable.Range(1, count).Select(n => (s + 1, n, new DateOnly(2021 + s, 3, n), n == count)))
        : Airing.Select((date, n) => (1, n + 1, date, n == Airing.Length - 1));

    private string FirstAired => $"{Episodes.First().Date:yyyy-MM-dd}";

    private object RemoteIds => new[] { new { id = ImdbId, sourceName = "IMDB" } };

    public object SearchJson => new
    {
        tvdb_id = $"{Id}", name = English, first_air_time = FirstAired, network = "Network", remote_ids = RemoteIds,
        translations = new { hun = Hungarian, eng = English }, overviews = new { hun = "Leírás", eng = "Overview" },
    };

    public object SeriesJson => new
    {
        id = Id, name = English, firstAired = FirstAired, airsTime = AirTimeOfDay, originalCountry = Country, originalLanguage = "eng",
        status = new { name = Airing is null ? "Ended" : "Continuing" }, remoteIds = RemoteIds,
        defaultSeasonType = 1,
        seasonTypes = new[] { new { id = 1, type = "official" }, new { id = 2, type = "alternate" } }.Take(AlternateSeasons is null ? 1 : 2),
        translations = new
        {
            nameTranslations = new[] { new { language = "hun", name = Hungarian }, new { language = "eng", name = English } },
            overviewTranslations = new[] { new { language = "hun", overview = "Leírás" } },
        },
    };

    public object EpisodesJson => Episodes.Select(e => new
    {
        id = e.Season * 100 + e.Number, seasonNumber = e.Season, number = e.Number, name = $"Episode {e.Number}", aired = $"{e.Date:yyyy-MM-dd}", runtime = 40,
        finaleType = e.IsFinale ? "season" : null,
    });

    public object AlternateEpisodesJson => Episodes
        .Zip(AlternateSeasons!.SelectMany((count, s) => Enumerable.Range(1, count).Select(n => (Season: s + 1, Number: n))))
        .Select(e => new { id = e.First.Season * 100 + e.First.Number, seasonNumber = e.Second.Season, number = e.Second.Number });
}

/// <param name="Id">Its torrent is /torrents/{Id}.torrent.</param>
/// <param name="Tags">What the name has after the title.</param>
sealed record SiteRelease(string Id, string Tags)
{
    public DateTimeOffset From { get; init; } = DateTimeOffset.MinValue;
    public DateTimeOffset Until { get; init; } = DateTimeOffset.MaxValue;

    /// <summary>Uploaded long ago, not just now.</summary>
    public bool IsOld { get; init; }
}

/// <summary>The torrent of a movie's first release is /torrents/{id}-0.torrent, made by up.sh like those of the series.</summary>
/// <param name="seedFile">Holds the required seeding time in seconds, once a test has written it.</param>
sealed class FakeSite(Movie[] movies, Show[] shows, TimeProvider clock, string seedFile) : ITorrentSite
{
    public string Id => "fake";

    public Task<IReadOnlyList<SiteTorrent>> SearchMovieAsync(MovieQuery query, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SiteTorrent>>(movies.Where(m => m.ImdbId == query.ImdbId).SelectMany(m => m.Releases.Select(
            (tags, index) => new SiteTorrent(
                $"{m.Id}-{index}", $"{m.English.Replace(' ', '.')}.2020.{tags}-E2E", 5L << 30, Seeders: 1, Leechers: 0,
                DateTimeOffset.UtcNow, m.ImdbId, IsHungarian: true, TorrentFormat.Hd))).ToList());

    public Task<IReadOnlyList<SiteTorrent>> SearchTextAsync(string text, CancellationToken ct) => throw new NotSupportedException();

    public Task<IReadOnlyList<SiteTorrent>> SearchSeriesAsync(SeriesQuery series, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return Task.FromResult<IReadOnlyList<SiteTorrent>>((
            from show in shows
            where show.ImdbId == series.ImdbId
            from release in show.Releases
            where release.From <= now && now < release.Until
            select new SiteTorrent(
                release.Id, $"{show.English.Replace(' ', '.')}.{release.Tags}-E2E", 1L << 30, Seeders: 1, Leechers: 0,
                release.IsOld ? now.AddYears(-1) : now, show.ImdbId, IsHungarian: true, TorrentFormat.Hd)).ToList());
    }

    public Task<IReadOnlyList<SiteTorrent>> SearchSeriesTextAsync(string text, CancellationToken ct) => throw new NotSupportedException();

    public Task<TechInfo?> GetTechInfoAsync(string torrentId, CancellationToken ct) => Task.FromResult<TechInfo?>(null);

    public Uri DetailsUrl(string torrentId) => new($"https://site.example/{torrentId}");

    public Task<byte[]> DownloadTorrentAsync(string torrentId, CancellationToken ct) =>
        File.ReadAllBytesAsync($"/torrents/{torrentId}.torrent", ct);

    public Task LoginAsync(SiteCredentials credentials, string? twoFactorCode, CancellationToken ct) => Task.CompletedTask;

    public TimeSpan RequiredSeedTime(long downloadedBytes, double ratio) =>
        File.Exists(seedFile) ? TimeSpan.FromSeconds(int.Parse(File.ReadAllText(seedFile))) : TimeSpan.FromHours(48);
}

/// <summary>Answers for TMDB and TVDB, writes Discord messages to the log, and lets calls to Jellyfin and qBittorrent through.</summary>
sealed class FakeInternet(Movie[] movies, Show[] shows) : DelegatingHandler(ServerApp.CreateHttpHandler())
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
            case "api4.thetvdb.com":
                return AnswerForTvdb(request.RequestUri);
            case "discord.com":
                Console.WriteLine("DISCORD " + await request.Content!.ReadAsStringAsync(ct));
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            case "hopparr-e2e-jellyfin" or "hopparr-e2e-qbittorrent":
                return await base.SendAsync(request, ct);
            default:
                throw new InvalidOperationException($"the test must not contact {request.RequestUri.Host}");
        }
    }

    private HttpResponseMessage AnswerForTvdb(Uri uri)
    {
        return uri.Segments[2..] switch
        {
            ["login"] => Data(new { token = "token" }),
            ["search"] => Data(shows
                .Where(s => $"{s.English} {s.Hungarian}".Contains(System.Web.HttpUtility.ParseQueryString(uri.Query)["query"]!, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.SearchJson)),
            ["search/", "remoteid/", var id] => Data(shows.Where(s => s.ImdbId == id).Select(s => new { series = new { id = s.Id } })),
            ["series/", var id, "extended"] when Find(id) is { } show => Data(show.SeriesJson),
            ["series/", var id, "episodes/", "default"] when Find(id) is { } show => Data(new { episodes = show.EpisodesJson }),
            ["series/", var id, "episodes/", "alternate"] when Find(id) is { AlternateSeasons: not null } show => Data(new { episodes = show.AlternateEpisodesJson }),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

        Show? Find(string segment) => Array.Find(shows, s => $"{s.Id}/" == segment);

        static HttpResponseMessage Data(object data) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { status = "success", data })) };
    }

    private static string Json(Movie movie) => $$$"""
        {
          "id": {{{movie.Id}}}, "imdb_id": "{{{movie.ImdbId}}}", "title": "{{{movie.Hungarian}}}", "original_title": "{{{movie.English}}}",
          "original_language": "en", "release_date": "2020-01-01", "runtime": {{{movie.Minutes}}}, "poster_path": null, "overview": null,
          "release_dates": {"results": []}, "watch/providers": {"results": {}}, "translations": {"translations": []}, "vote_count": 10, "keywords": {"keywords": []}
        }
        """;
}
