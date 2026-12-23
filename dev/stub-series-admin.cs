// The admin's side of the series in the stand-in, which stub.cs includes: requests, releases, files in qBittorrent and the library.
// POST /stub/series/finished/{count} adds that many finished requests, half as dense as those of the movies. GET /stub/series/calls
// tells which downloads were stopped, and which files were assigned.
using System.Collections.Concurrent;
using System.Globalization;
using Hopparr.Contracts;
using static Hopparr.Contracts.SeasonStatus;

/// <param name="Torrent">What the file belongs to in qBittorrent; null when it is not there.</param>
sealed record StubEpisode(int Season, int[] Numbers, string? Title, LibraryVersion File, string? Torrent);

sealed record StubLibrarySeries(Guid ItemId, string Title, int? Year, string? ImdbId, int? TvdbId, IReadOnlyList<StubEpisode> Episodes);

static class StubSeriesAdmin
{
    private const long GiB = 1L << 30;

    public static DownloadView Torrent { get; } = new("3f00000000000000000000000000000000000005", "Glass.Orchard.S01.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE", 9 * GiB, 1);

    private static readonly DownloadedEpisode[] torrentFiles =
    [
        .. Enumerable.Range(1, 5).Select(n => new DownloadedEpisode($"Glass.Orchard.S01/Glass.Orchard.S01E{n:00}.1080p.WEB-DL.mkv", (long)(1.4 * GiB), 1, n)),
        new("Glass.Orchard.S01/Glass.Orchard.Part.6.mkv", (long)(1.5 * GiB), null, 6),
        new("Glass.Orchard.S01/Glass.Orchard.S02E01.Preview.mkv", GiB / 5, 2, 1),
        new("Glass.Orchard.S01/Bonus/<b>Interview</b>.mkv", GiB / 2, null, null),
    ];

    private static List<StubLibrarySeries> library = CreateLibrary();
    private static readonly ConcurrentQueue<object> calls = new();
    private static int changes;

    public static IEnumerable<StubSeasonRequest> Seed()
    {
        yield return StubSeries.Seed(201, 3, "kata", 0).With(request => request.Downloads =
        [
            new("Copper.Valley.S03E05.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE", $"{5:x40}", [5], (long)(1.3 * GiB), 0.81),
            new("Copper.Valley.S03E06.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE", $"{6:x40}", [6], (long)(1.4 * GiB), 0.12),
        ]);
        yield return StubSeries.Seed(202, 1, "bence", 2).With(request =>
        {
            (request.Failure, request.ImportFailure, request.FailureDetail) = (FailureReason.ImportFailed, ImportFailure.RarArchive, "/downloads/Glass.Orchard.S01/glass.orchard.r00");
            request.Downloads = [new(Torrent.Name, Torrent.Hash, [1, 2, 3, 4, 5, 6], Torrent.SizeBytes, 1)];
        });
        yield return StubSeries.Seed(204, 3, "kata", 3);
        yield return StubSeries.Seed(205, 12, "bence", 4);
        yield return StubSeries.Seed(206, 1, "kata", 5);
        yield return StubSeries.Seed(207, 1, "bence", 6);
        yield return StubSeries.Seed(208, 1, "kata", 7);
    }

    public static void Map(WebApplication app, RouteGroupBuilder admin, Func<SiteStatus> site)
    {
        MapRequests(app, admin);
        MapManualSearch(admin, site);
        MapLibrary(admin.MapGroup("/library/series"));
        app.MapGet("/stub/series/calls", () => calls);
    }

    private static void MapRequests(WebApplication app, RouteGroupBuilder admin)
    {
        var requests = admin.MapGroup("/series/requests");
        requests.MapGet("", (string lang, int finished) =>
        {
            var newest = StubSeries.Requests.Values.OrderByDescending(request => request.CreatedAt).Select(request => View(request, lang)).ToList();
            var closed = newest.Where(view => view.Request is { Status: Ready or Denied, Block: null }).ToList();
            return new AdminSeasonRequests([.. newest.Except(closed.Skip(finished))], closed.Count > finished);
        });
        requests.MapPost("/{id:guid}/stop", (Guid id, StopDownload body, string lang) => Change(id, lang, [Downloading, Airing], request =>
        {
            calls.Enqueue(body);
            request.Restart(Stopped);
        }));
        requests.MapPost("/{id:guid}/approve", (Guid id, string lang) => Change(id, lang, [WaitingForApproval, Stopped, Failed], request => request.Restart(StubSeries.Complete)));
        requests.MapPost("/{id:guid}/deny", (Guid id, DenyRequest? body, string lang) => Change(id, lang, [WaitingForApproval, NotFound, Stopped, Failed], request =>
        {
            request.Restart(Denied);
            request.DenialReason = string.IsNullOrEmpty(body?.Reason) ? null : body.Reason;
        }));
        requests.MapPost("/{id:guid}/allow", (Guid id, string lang) => Change(id, lang, [Denied], request => request.IsAllowed = true));
        requests.MapPost("/{id:guid}/pause", (Guid id, string lang) => Change(id, lang, [Downloading], request => request.IsPaused = true));
        requests.MapPost("/{id:guid}/resume", (Guid id, string lang) => Change(id, lang, [Downloading], request => request.IsPaused = false));

        app.MapPost("/stub/series/finished/{count:int}", (int count) =>
        {
            foreach (var n in Enumerable.Range(1, count))
            {
                var season = new StubSeason(1, 8, 8, Ready) { InLibrary = 8 };
                var show = new StubShow(6000 + n, $"Régi sorozat {n:000}", $"Past Series {n:000}", 1900 + n % 120, null, "#4a5759", [season]);
                var request = new StubSeasonRequest(Guid.NewGuid(), [], "kata", show, season, DateTimeOffset.UtcNow.AddDays(-10.5 - 2 * n));
                StubSeries.Requests[request.Id] = request;
            }
        });
    }

    private static IResult Change(Guid id, string lang, SeasonStatus[] allowed, Action<StubSeasonRequest> change)
    {
        if (!StubSeries.Requests.TryGetValue(id, out var request)) return Error(404, ErrorCode.RequestNotFound);
        if (!allowed.Contains(StubSeries.Status(request))) return Error(409, ErrorCode.WrongStatus);
        change(request);
        return Results.Ok(View(request, lang));
    }

    private static AdminSeasonRequestView View(StubSeasonRequest request, string lang)
    {
        var view = StubSeries.View(request, lang, "");
        var aired = Enumerable.Range(1, view.Aired).ToList();
        SeasonDownload[] downloads = request.Downloads.Length > 0 || view.Status != Downloading ? request.Downloads
            : [new($"{Dotted(request.Show.OriginalTitle)}.S{view.Season:00}.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE", null, aired, (long)(1.3 * view.Aired * GiB), view.Progress)];
        var present = Enumerable.Range(1, view.InLibrary).Concat(downloads.SelectMany(download => download.Episodes));
        return new(view, [new(request.Id, request.UserName), .. request.UserIds.Keys.Skip(1).Select(id => new Requester(Guid.Parse(id), "admin"))],
            [.. aired.Except(present)], downloads,
            view.Status == Failed ? request.Failure ?? FailureReason.TorrentMissing : null, request.ImportFailure, request.FailureDetail);
    }

    private static void MapManualSearch(RouteGroupBuilder admin, Func<SiteStatus> site)
    {
        admin.MapGet("/series", (string q, string lang) => StubSeries.SearchAsync(q, lang, _ => true));
        admin.MapGet("/series/{tvdbId:int}/releases", async (int tvdbId, int season, string? q) =>
        {
            if (site() == SiteStatus.LoginRequired) return Error(503, ErrorCode.SiteLoginRequired);
            if (StubSeries.Find(tvdbId) is not { } show || show.Seasons.FirstOrDefault(s => s.Number == season) is not { } wanted) return Error(404, ErrorCode.SeriesNotFound);
            await Task.Delay(1500);
            if (q == "nothing" || tvdbId == 108) return Results.Ok(Array.Empty<SeriesReleaseView>());
            if (q is not null) return Results.Ok(Releases(show, wanted, q).Take(2).Select(release => release with { Release = release.Release with { Rejections = [RejectionReason.WrongMovie] } }));
            return Results.Ok(Releases(show, wanted, show.OriginalTitle));
        });
        admin.MapPost("/series/{tvdbId:int}/download", (int tvdbId, DownloadSeriesRelease body, string lang) =>
        {
            if (StubSeries.Find(tvdbId) is not { } show) return Error(404, ErrorCode.SeriesNotFound);
            var season = show.Seasons.Single(s => s.Number == body.Season);
            var release = Releases(show, season, show.OriginalTitle).FirstOrDefault(release => release.Release.TorrentId == body.TorrentId);
            var episodes = release is { Episodes.Count: > 0 } ? release.Episodes : [.. Enumerable.Range(1, season.Aired)];
            return Use(show, season, new(body.Name, $"{body.TorrentId.GetHashCode():x40}", episodes, release?.Release.SizeBytes, 0.03), lang);
        });
        admin.MapGet("/downloads/{hash}/episodes", (string hash) => hash == Torrent.Hash ? torrentFiles : []);
        admin.MapPost("/series/{tvdbId:int}/import", (int tvdbId, ImportEpisodes body, string lang) =>
        {
            if (StubSeries.Find(tvdbId) is not { } show) return Error(404, ErrorCode.SeriesNotFound);
            var episodes = body.Files.Select(file => file.Episode).ToList();
            if (body.Hash != Torrent.Hash || episodes.Count == 0 || episodes.Distinct().Count() < episodes.Count || body.Files.Any(file => torrentFiles.All(known => known.Path != file.Path)))
                return Error(400, ErrorCode.InvalidInput);
            calls.Enqueue(body);
            return Use(show, show.Seasons.Single(s => s.Number == body.Season), new(Torrent.Name, Torrent.Hash, episodes, Torrent.SizeBytes, 1), lang);
        });
    }

    /// <summary>For the season's active request, or for a new one.</summary>
    private static IResult Use(StubShow show, StubSeason season, SeasonDownload download, string lang)
    {
        var latest = StubSeries.Latest(show.TvdbId, season.Number);
        var request = latest is not null && StubSeries.Status(latest) is not (Ready or Denied) ? latest : StubSeries.Create(show, season.Number);
        request.Restart(Downloading, Downloading, Downloading, Downloading, Ready);
        request.Downloads = [download];
        return Results.Ok(View(request, lang));
    }

    /// <summary>Packs of one and of all seasons, single episodes, and what does not fit.</summary>
    private static IEnumerable<SeriesReleaseView> Releases(StubShow show, StubSeason season, string title)
    {
        var (n, last, s) = (season.Number, show.Seasons.Max(x => x.Number), $"S{season.Number:00}");
        string[] both = ["hu", "en"];
        (string Tags, int? First, int? Last, int[] Episodes, double GiBPerEpisode, Quality Quality, string[] Audio, RejectionReason[] Rejections)[] releases =
        [
            ($"{s}.1080p.WEB-DL.H264.HUN.ENG", n, n, [], 1.3, Quality.WebDl1080, both, []),
            .. last > 1 ? [($"S01-S{last:00}.COMPLETE.720p.BluRay.x264.HUN.ENG", (int?)1, (int?)last, (int[])[], 0.9, Quality.BluRay720, both, (RejectionReason[])[])] : ((string, int?, int?, int[], double, Quality, string[], RejectionReason[])[])[],
            .. Enumerable.Range(1, season.Aired).Select(e => ($"{s}E{e:00}.1080p.WEB-DL.H264.HUN.ENG", (int?)n, (int?)n, (int[])[e], 1.4, Quality.WebDl1080, both, (RejectionReason[])[])),
            ($"{s}.2160p.WEB-DL.DV.HDR.H265.HUN.ENG", n, n, [], 6.2, Quality.WebDl2160, both, [RejectionReason.QualityNotAllowed, RejectionReason.TooLarge]),
            ($"{s}E01-E03.720p.WEB-DL.H264.ENG", n, n, [1, 2, 3], 0.8, Quality.WebDl720, ["en"], [RejectionReason.LanguageNotAccepted]),
            ($"S{n + 1:00}.1080p.WEB-DL.H264.HUN.ENG", n + 1, n + 1, [], 1.3, Quality.WebDl1080, both, [RejectionReason.WrongSeason]),
            ($"S{n + 1:00}E01.1080p.WEB-DL.H264.HUN.ENG", n + 1, n + 1, [1], 1.3, Quality.WebDl1080, both, [RejectionReason.WrongSeason]),
            ("DVDRip.XviD.HUN", null, null, [], 0.3, Quality.Sd, ["hu"], [RejectionReason.WrongSeason, RejectionReason.QualityNotAllowed]),
            ($"{s}.EXTRAS.1080p.WEB-DL.H264.ENG", n, n, [], 0.2, Quality.WebDl1080, ["en"], [RejectionReason.ExtrasOnly, RejectionReason.TooSmall, RejectionReason.LanguageNotAccepted]),
        ];
        var downloading = StubSeries.Latest(show.TvdbId, n) is { } request && StubSeries.Status(request) == Downloading ? request.Downloads.Select(download => download.Name).ToList() : [];
        return releases.Select((release, i) =>
        {
            var name = $"{Dotted(title)}.{release.Tags}-EXAMPLE";
            var episodes = release.Episodes.Length > 0 ? release.Episodes.Length : season.Episodes * ((release.Last ?? 1) - (release.First ?? 1) + 1);
            var inLibrary = library.Where(series => series.TvdbId == show.TvdbId).SelectMany(series => series.Episodes)
                .Where(episode => episode.Season == n && episode.Torrent == name).SelectMany(episode => episode.Numbers).Distinct().Count();
            return new SeriesReleaseView(
                new($"{show.TvdbId}{n:00}{i:00}", name, release.Quality, release.Audio, ["hu"], (long)(release.GiBPerEpisode * episodes * GiB), 300 / (i + 2), release.Rejections,
                    new Uri($"https://site.example/torrent/{show.TvdbId}{n:00}{i:00}"), new DateTimeOffset(2025, 2, 7, 12, 0, 0, TimeSpan.Zero).AddDays(i), i % 4 == 1, null, downloading.Contains(name)),
                release.First, release.Last, release.Episodes, release.First is null ? null : (long)(release.GiBPerEpisode * GiB), inLibrary);
        });
    }

    private static void MapLibrary(RouteGroupBuilder series)
    {
        series.MapGet("", (string? q, LibrarySort? sort, int? start) =>
        {
            var found = library.Where(s => s.Episodes.Count > 0 && (s.Title.Contains(q ?? "", StringComparison.OrdinalIgnoreCase) || s.ImdbId == q)).ToList();
            if (sort == LibrarySort.TitleDescending) found.Reverse();
            if (sort == LibrarySort.Newest) found = found.OrderByDescending(s => s.Year).ToList();
            return new LibrarySeriesPage([.. found.Skip(start ?? 0).Take(50).Select(s => new LibrarySeriesView(s.ItemId, s.Title, s.Year, s.ImdbId, s.TvdbId,
                s.Episodes.Select(e => e.Season).Where(n => n > 0).Distinct().Count(), s.Episodes.Count, s.Episodes.Sum(e => e.File.SizeBytes ?? 0)))], found.Count);
        });
        // Empty for the series that only the test server's Jellyfin has.
        series.MapGet("/{itemId:guid}", (Guid itemId) => library.Where(s => s.ItemId == itemId).SelectMany(s => s.Episodes)
            .GroupBy(episode => episode.Season, episode => new LibraryEpisodeView(episode.Numbers, episode.Title, episode.File)).OrderBy(season => season.Key)
            .Select(season => new LibrarySeasonView(season.Key, [.. season])));
        series.MapPost("/{itemId:guid}/deletion-preview", (Guid itemId, EpisodeFiles body) =>
            library.Find(s => s.ItemId == itemId) is { } found ? Results.Ok(Preview(found, body.VersionIds)) : Error(404, ErrorCode.SeriesNotFound));
        series.MapPost("/{itemId:guid}/deletion", (Guid itemId, DeleteEpisodeFiles body) =>
        {
            var found = library.Single(s => s.ItemId == itemId);
            if (found.Title == "Changing Winds" && changes++ == 0) return Error(409, ErrorCode.LibraryChanged);
            if (found.Title == "Locked Shelf") return Error(503, ErrorCode.LibraryNotWritable);
            var preview = Preview(found, body.VersionIds);
            var withTorrents = body.Torrents.Count > 0;
            if (!body.Files.SequenceEqual(preview.Files) || withTorrents && (!body.Torrents.SequenceEqual(preview.Torrents.Select(t => t.Hash)) || !body.OtherLinks.SequenceEqual(preview.OtherLinks)))
                return Error(409, ErrorCode.LibraryChanged);
            var deleted = withTorrents ? [.. preview.Files, .. preview.OtherLinks] : preview.Files;
            library = library.ConvertAll(s => s with { Episodes = [.. s.Episodes.Where(episode => !deleted.Contains(episode.File.Path))] });
            foreach (var season in StubSeries.Find(found.TvdbId ?? 0)?.Seasons ?? [])
                season.InLibrary = library.Single(s => s.ItemId == itemId).Episodes.Count(episode => episode.Season == season.Number);
            return Results.Ok(new DeletionResult(deleted, []));
        });
    }

    private static DeletionPreview Preview(StubLibrarySeries series, IReadOnlyList<Guid> versionIds)
    {
        var chosen = series.Episodes.Where(episode => versionIds.Contains(episode.File.VersionId)).ToList();
        var torrents = chosen.Select(episode => episode.Torrent).OfType<string>().Distinct().ToList();
        return new DeletionPreview(chosen[0].File.Path, null,
            [.. chosen.SelectMany(episode => (string[])[episode.File.Path, episode.File.Path.Replace(".mkv", ".hu.srt")]), .. series.Title == "Changing Winds" && changes > 0 ? ["/media/series/new-since-then.srt"] : (string[])[]],
            [.. torrents.Select(name => new LibraryTorrent($"hash-of-{name}", name, name.Contains("COMPLETE") ? 187_000 : 0))],
            [.. series.Episodes.Except(chosen).Where(episode => episode.Torrent is { } torrent && torrents.Contains(torrent)).Select(episode => episode.File.Path)]);
    }

    /// <summary>One of every kind, hostile names, and many ordinary ones. The IDs are made of those of TVDB, so that tests know them.</summary>
    private static List<StubLibrarySeries> CreateLibrary() =>
    [
        Series(209, "Changing Winds", 2016, Season("Changing Winds", 1, 2, LibraryFileKind.Link)),
        Series(204, "Common Ground", 2014,
            [new(0, [1], "Behind the Scenes", Version("Common Ground", "Season 00", "S00E01", LibraryFileKind.Link), "Common.Ground.S00E01.720p-EXAMPLE"),
             .. Season("Common Ground", 1, 8, LibraryFileKind.Link, "Common.Ground.S01-S03.COMPLETE.720p.BluRay.x264.HUN.ENG-EXAMPLE", 720),
             .. Season("Common Ground", 2, 8, LibraryFileKind.Link, "Common.Ground.S01-S03.COMPLETE.720p.BluRay.x264.HUN.ENG-EXAMPLE", 720)]),
        Series(201, "Copper Valley", 2017,
            [.. Season("Copper Valley", 1, 8, LibraryFileKind.Link), .. Season("Copper Valley", 2, 8, LibraryFileKind.Link),
             .. Singles("Copper Valley", 3, 1, 2, 3)]),
        Series(210, "Locked Shelf", 2017, Season("Locked Shelf", 1, 2, LibraryFileKind.Link)),
        Series(211, "No Such Number", 2006, Season("No Such Number", 1, 2, LibraryFileKind.Link)) with { TvdbId = null, ImdbId = "tt0000204" },
        Series(212, "Odd Shapes", 1999,
            [new(1, [1, 2], "Double Bill", Version("Odd Shapes", "Season 01", "S01E01-E02", LibraryFileKind.Link) with { AudioLanguages = ["hu"] }, "Odd.Shapes.S01E01E02.1080p-EXAMPLE"),
             new(1, [3], null, Version("Odd Shapes", "Season 01", "S01E03", LibraryFileKind.BrokenLink) with { SizeBytes = null, Resolution = null, AudioLanguages = [], SubtitleLanguages = [] }, null),
             new(1, [4], "Gone", Version("Odd Shapes", "Season 01", "S01E04", LibraryFileKind.Missing), null),
             new(1, [5], "Elsewhere", Version("Odd Shapes", "Season 01", "S01E05", LibraryFileKind.OutsideLibrary) with { Resolution = 480 }, null),
             new(1, [], null, Version("Odd Shapes", "Season 01", "unnumbered", LibraryFileKind.InLinkedFolder), null)]),
        Series(214, "Only Extras", 2012, [new(0, [1], "Behind the Scenes", Version("Only Extras", "Season 00", "S00E01", LibraryFileKind.Link), null)]),
        Series(208, "Quiet Engine", 2013, Season("Quiet Engine", 1, 6, LibraryFileKind.Link)),
        Series(203, "The Old Mill", 2008,
            [.. Season("The Old Mill", 1, 6, LibraryFileKind.RealFile),
             .. Singles("The Old Mill", 2, 2, 3, 5, 6),
             .. Season("The Old Mill", 2, 4, LibraryFileKind.RealFile).Where(episode => episode.Numbers[0] is 1 or 4)]),
        Series(207, "Weekly Courier", 2025, Season("Weekly Courier", 1, 4, LibraryFileKind.Link)),
        Series(213, "<img src=x onerror=\"document.title='hacked'\">", 2020,
            [new(1, [1], "<b>bold</b> \"quoted\"", Version("x", "Season 01", "<i>it</i> \u202Egnp.exe ../../etc", LibraryFileKind.Link) with { AudioLanguages = ["<i>x</i>", "hu"], SubtitleLanguages = [] }, null)]),
        .. Enumerable.Range(1, 120).Select(n => Series(7000 + n, $"Series Filler {n:000}", 1900 + n, Season($"Series Filler {n:000}", 1, 3, LibraryFileKind.Link))),
    ];

    private static StubLibrarySeries Series(int tvdbId, string title, int? year, IEnumerable<StubEpisode> episodes) =>
        new(new Guid(tvdbId, 0, 0, new byte[8]), title, year, title == "Quiet Engine" ? "tt0000208" : null, tvdbId, [.. episodes.OrderBy(episode => episode.Season).ThenBy(episode => episode.Numbers.FirstOrDefault(99))]);

    private static IEnumerable<StubEpisode> Season(string title, int season, int episodes, LibraryFileKind kind, string? torrent = null, int resolution = 1080) =>
        Enumerable.Range(1, episodes).Select(n => new StubEpisode(season, [n], $"Chapter {n}", Version(title, $"Season {season:00}", $"S{season:00}E{n:00}", kind) with { Resolution = resolution, AudioLanguages = n == episodes ? ["en"] : ["hu", "en"] },
            kind == LibraryFileKind.Link ? torrent ?? $"{Dotted(title)}.S{season:00}.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE" : null));

    private static IEnumerable<StubEpisode> Singles(string title, int season, params int[] episodes) =>
        episodes.Select(n => new StubEpisode(season, [n], $"Chapter {n}", Version(title, $"Season {season:00}", $"S{season:00}E{n:00}", LibraryFileKind.Link), $"{Dotted(title)}.S{season:00}E{n:00}.1080p.WEB-DL.H264.HUN.ENG-EXAMPLE"));

    private static LibraryVersion Version(string series, string season, string name, LibraryFileKind kind) =>
        new(Guid.NewGuid(), $"/media/series/{series}/{season}/{series} {name}.mkv", kind, (long)(1.3 * GiB), 1080, ["hu", "en"], ["hu"]);

    private static string Dotted(string title) => title.Replace(' ', '.');

    private static IResult Error(int status, ErrorCode code) => Results.Json(new ApiError(code), statusCode: status);

    private static StubSeasonRequest With(this StubSeasonRequest request, Action<StubSeasonRequest> set)
    {
        set(request);
        return request;
    }
}
