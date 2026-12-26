using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Hopparr.Tests;

/// <summary>TMDB, TVDB, Jellyfin, qBittorrent and Discord behind one HTTP handler.</summary>
public sealed partial class FakeServices : HttpMessageHandler
{
    private readonly Dictionary<int, string> movies = [];

    public FakeTvdb Tvdb { get; } = new();

    /// <summary>What TMDB knows of series in Hungarian: title and overview by IMDb ID.</summary>
    public Dictionary<string, (string Title, string Overview)> HungarianTexts { get; } = [];

    /// <summary>TMDB's lists of the week. The movies have to be added, too.</summary>
    public List<int> TrendingMovies { get; } = [];
    public List<TrendingShow> TrendingSeries { get; } = [];

    /// <summary>The hosts that were called.</summary>
    public ConcurrentQueue<string> Calls { get; } = [];

    /// <summary>Hosts that do not answer.</summary>
    public HashSet<string> Down { get; } = [];

    /// <summary>Those that are down do not refuse a call, but begin an answer that never ends, until it times out.</summary>
    public bool IsStalled { get; set; }

    /// <summary>Hosts that accept a call and never answer it.</summary>
    public HashSet<string> Silent { get; } = [];

    /// <summary>Hosts that answer every call with this error.</summary>
    public Dictionary<string, HttpStatusCode> Errors { get; } = [];

    public ConcurrentQueue<string> DiscordMessages { get; } = [];

    /// <summary>Given instead of accepting a message.</summary>
    public ConcurrentQueue<HttpResponseMessage> DiscordRefusals { get; } = [];

    /// <summary>The TMDB IDs of the movies that Jellyfin found in the library folder.</summary>
    public HashSet<int> Library { get; } = [];

    /// <summary>Movies that Jellyfin lists besides those, whatever is on disk.</summary>
    public List<LibraryItem> Items { get; } = [];
    public string LastItemsQuery { get; private set; } = "";
    public Dictionary<Guid, string> UserNames { get; } = [];
    public string LibraryFolder { get; set; } = "";

    /// <summary>The series that Jellyfin lists. <see cref="ScanSeries"/> takes them from the disk.</summary>
    public List<SeriesItem> Series { get; } = [];
    public string SeriesFolder { get; set; } = "";

    /// <summary>Whether a scan calls <see cref="ScanSeries"/>.</summary>
    public bool FindsSeries { get; set; }

    /// <summary>What Jellyfin was asked to scan: an endpoint per scan.</summary>
    public List<string> Scans { get; } = [];

    /// <summary>Jellyfin answers questions, but not when it is asked to scan.</summary>
    public bool RefusesScans { get; set; }

    public string DownloadsFolder { get; set; } = "";

    /// <summary>What qBittorrent has, last added last. Files are deleted with their torrent.</summary>
    public List<FakeTorrent> Torrents { get; } = [];

    /// <summary>The files, in megabytes, of the releases of the <see cref="FakeSite"/>, by torrent ID. Without them a torrent starts empty.</summary>
    public Dictionary<string, (string Name, int Megabytes)[]> Contents { get; } = [];

    /// <summary>The form of every torrent that Hopparr added.</summary>
    public List<string> AddedTorrents { get; } = [];

    /// <summary>qBittorrent does not take a new torrent before this is done.</summary>
    public Task AddDelay { get; set; } = Task.CompletedTask;

    /// <summary>qBittorrent's answer to a new peer.</summary>
    public HttpStatusCode PeersAnswer { get; set; } = HttpStatusCode.OK;

    /// <summary>The hash of a release of the <see cref="FakeSite"/>.</summary>
    public static string HashOf(string torrentId) => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(torrentId)));

    /// <param name="homeRelease">Date of the digital release; null when there is none.</param>
    /// <param name="english">Empty when TMDB has no English title.</param>
    public void AddMovie(
        int id, string hungarian, string english = "Iron Meadow", string cinema = "2020-01-01", string? homeRelease = "2020-06-01", string genres = "") =>
        AddMovieJson(id, $$$"""
            {
              "id": {{{id}}}, "imdb_id": "{{{ImdbId(id)}}}", "title": "{{{hungarian}}}", "original_title": "Eredeti cím",
              "original_language": "en", "release_date": "{{{cinema}}}", "runtime": 100, "poster_path": "/poster.jpg", "overview": "", "vote_count": 10, "genres": [{{{genres}}}], "keywords": {"keywords": []},
              "release_dates": {"results": [{"iso_3166_1": "US", "release_dates": [
                {"release_date": "{{{cinema}}}T00:00:00.000Z", "type": 3}
                {{{(homeRelease is null ? "" : $$""", {"release_date": "{{homeRelease}}T00:00:00.000Z", "type": 4}""")}}}
              ]}]},
              "watch/providers": {"results": {}},
              "translations": {"translations": [
                {"iso_639_1": "hu", "iso_3166_1": "HU", "data": {"title": "{{{hungarian}}}"}},
                {"iso_639_1": "en", "iso_3166_1": "US", "data": {"title": "{{{english}}}", "overview": "In English."}}
              ]}
            }
            """);

    public void AddMovieJson(int id, string json) => movies[id] = json;

    public static string ImdbId(int tmdbId) => $"tt{tmdbId:D7}";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        Calls.Enqueue(uri.Host);
        if (Down.Contains(uri.Host))
            return IsStalled ? new HttpResponseMessage { Content = new StalledContent() } : throw new HttpRequestException("connection refused");
        if (Silent.Contains(uri.Host)) await Task.Delay(Timeout.Infinite, ct);
        if (Errors.TryGetValue(uri.Host, out var error)) return new HttpResponseMessage(error);

        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        return uri.Host switch
        {
            "api.themoviedb.org" => Tmdb(uri),
            "api4.thetvdb.com" => Tvdb.Answer(request, body),
            "jellyfin" => Jellyfin(request),
            "qbittorrent" => await QBittorrentAsync(uri, body),
            "discord.com" => Discord(body),
            _ => throw new InvalidOperationException($"unexpected call to {uri}"),
        };
    }

    private HttpResponseMessage Tmdb(Uri uri)
    {
        if (uri.AbsolutePath.StartsWith("/3/find/"))
        {
            Assert.Contains("external_source=imdb_id", uri.Query);
            return Json(new
            {
                movie_results = movies.Keys.Where(id => ImdbId(id) == uri.Segments[^1]).Select(id => new { id }),
                tv_results = HungarianTexts.Where(t => t.Key == uri.Segments[^1]).Select(t => new { name = t.Value.Title, overview = t.Value.Overview }),
            });
        }
        if (uri.AbsolutePath == "/3/genre/movie/list")
            return Text(uri.Query.Contains("language=hu-HU") ? "{\"genres\": [{\"id\": 18, \"name\": \"Dráma\"}]}" : "{\"genres\": [{\"id\": 18, \"name\": \"Drama\"}]}");
        if (uri.AbsolutePath == "/3/search/movie")
            return Text($$"""{"results": [{{string.Join(',', movies.Values)}}]}""");
        if (uri.AbsolutePath == "/3/trending/movie/week")
            return Text($$"""{"results": [{{string.Join(',', TrendingMovies.Select(id => movies[id]))}}]}""");
        if (uri.AbsolutePath == "/3/trending/tv/week")
            return Json(new { results = TrendingSeries.Select(s => s.JsonIn(uri.Query.Contains("language=hu-HU"))) });
        if (uri.Segments is [_, _, "tv/", var id, "external_ids"])
            return Json(TrendingSeries.Where(s => $"{s.Id}/" == id).Select(s => new { tvdb_id = s.TvdbId, imdb_id = s.ImdbId }).Single());
        return movies.TryGetValue(int.Parse(uri.Segments[^1]), out var movie)
            ? Text(movie)
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private HttpResponseMessage Jellyfin(HttpRequestMessage request)
    {
        if (request.Headers.Authorization?.ToString() != "MediaBrowser Token=\"jellyfin-key\"")
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        switch (request.RequestUri!.AbsolutePath)
        {
            case "/Items":
                var query = request.RequestUri.Query;
                if (query.Contains("includeItemTypes=Episode"))
                {
                    Assert.Contains("&isMissing=false", query);
                    var episodes = Series.Where(s => query.Contains($"&parentId={s.Id:N}&")).SelectMany(s => s.Episodes).ToList();
                    return Text($$"""{"Items": [{{string.Join(',', episodes.Select(e => e.Json))}}], "TotalRecordCount": 0}""");
                }
                LastItemsQuery = query;
                if (query.Contains("includeItemTypes=Series"))
                    return Text($$"""{"Items": [{{string.Join(',', Series.Select(s => s.Json))}}], "TotalRecordCount": {{Series.Count}}}""");
                var items = Library
                    .Select(id => new LibraryItem(new Guid(id, 1, 0, new byte[8]), "In the library", ImdbId(id), $"{id}", FilesOf(id)))
                    .Concat(Items)
                    .Where(i => !LastItemsQuery.Contains("&ids=") || LastItemsQuery.Contains($"{i.Id:N}"))
                    .ToList();
                return Text($$"""{"Items": [{{string.Join(',', items.Select(i => i.Json))}}], "TotalRecordCount": {{items.Count}}}""");
            case "/Library/VirtualFolders":
                return Json(new object[]
                {
                    new { ItemId = "shows", Locations = new[] { "/media/shows" } },
                    new { ItemId = "movies", Locations = new[] { LibraryFolder } },
                    new { ItemId = "series", Locations = new[] { SeriesFolder } },
                });
            case "/Library/Refresh" or "/Items/movies/Refresh" or "/Items/series/Refresh":
                if (RefusesScans) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                Scans.Add(request.RequestUri.AbsolutePath);
                if (FindsSeries && !Scans[^1].Contains("movies")) ScanSeries();
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            default:
                return Json(new { Name = UserNames.GetValueOrDefault(Guid.Parse(request.RequestUri.Segments[^1]), "Kovács_Béla") });
        }
    }

    private string[] FilesOf(int id) => Directory.Exists(LibraryFolder)
        ? Directory.GetFiles(LibraryFolder, "*.mkv", SearchOption.AllDirectories).Where(f => f.Contains(ImdbId(id))).ToArray()
        : [];

    /// <summary>Has Jellyfin find what is in the series folder. An episode's ID comes from its path, as in Jellyfin.</summary>
    public void ScanSeries()
    {
        Series.Clear();
        foreach (var folder in Directory.GetDirectories(SeriesFolder).Order(StringComparer.Ordinal))
        {
            var ids = SeriesIds().Match(folder);
            var episodes = Directory.GetFiles(folder, "*.mkv", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Select(file => (File: file, Name: SeasonEpisode().Match(file)))
                .Select(f => new EpisodeItem(
                    IdOf(f.File), int.Parse(f.Name.Groups[1].Value), int.Parse(f.Name.Groups[2].Value),
                    f.Name.Groups[3].Success ? int.Parse(f.Name.Groups[3].Value) : null, Path.GetFileNameWithoutExtension(f.File), f.File));
            Series.Add(new SeriesItem(
                IdOf(folder), Path.GetFileName(folder), ids.Groups["imdb"].Value, ids.Groups["tvdb"].Value, folder, [.. episodes]));
        }

        static Guid IdOf(string path) => new(SHA1.HashData(Encoding.UTF8.GetBytes(path)).AsSpan(0, 16));
    }

    [GeneratedRegex(@"\[(imdbid-(?<imdb>tt\d+)|tvdbid-(?<tvdb>\d+))\]")]
    private static partial Regex SeriesIds();

    [GeneratedRegex(@"S(\d+)E(\d+)(?:-E(\d+))?\.mkv$")]
    private static partial Regex SeasonEpisode();

    private async Task<HttpResponseMessage> QBittorrentAsync(Uri uri, string body)
    {
        switch (uri.AbsolutePath["/api/v2/torrents/".Length..])
        {
            case "add":
                await AddDelay;
                AddedTorrents.Add(body);
                var id = AddedId().Match(body).Groups[1].Value;
                var hash = HashOf(id);
                if (Torrents.Any(t => t.Hash == hash)) return new HttpResponseMessage(HttpStatusCode.Conflict);
                var added = new FakeTorrent(hash, DownloadsFolder)
                {
                    IsInOrder = body.Contains("sequentialDownload") && body.Contains("firstLastPiecePrio"),
                    // The real one lists a stopped torrent like this for a second or two, and then as "stoppedDL".
                    State = body.Contains("name=stopped\r\n\r\ntrue") ? "checkingResumeData" : "downloading",
                };
                added.Files.AddRange(Contents.GetValueOrDefault(id, []).Select(f => (f.Name, f.Megabytes * 1_000_000L, 0d)));
                Torrents.Add(added);
                return Json(new { added_torrent_ids = new[] { hash } });
            case "parseMetadata":
                return Json(new[] { new { hash = HashOf(AddedId().Match(body).Groups[1].Value) } });
            case "info":
                return Text($"[{string.Join(',', Torrents.Where(t => uri.Query == "" || uri.Query.Contains(t.Hash)).Select(t => t.Json))}]");
            case "files":
                var holder = Torrents.Single(t => uri.Query == $"?hash={t.Hash}");
                return Json(holder.Files
                    .Select((f, index) => new { index, name = f.Name, size = f.Size, progress = f.Progress, priority = holder.PriorityOf(f.Name) }));
            case "filePrio":
                var form = System.Web.HttpUtility.ParseQueryString(body);
                var changed = Torrents.Single(t => t.Hash == form["hash"]);
                foreach (var index in form["id"]!.Split('|')) changed.Priorities[changed.Files[int.Parse(index)].Name] = int.Parse(form["priority"]!);
                return new HttpResponseMessage(HttpStatusCode.OK);
            case "addPeers":
                var peers = System.Web.HttpUtility.ParseQueryString(body);
                Torrents.Single(t => t.Hash == peers["hashes"]).AddPeer(peers["peers"]!);
                return new HttpResponseMessage(PeersAnswer);
            case "trackers":
                var message = Torrents.Single(t => uri.Query == $"?hash={t.Hash}").TrackerError;
                return Json(new object[] { new { tier = -1, status = 0, msg = "" }, new { tier = 0, status = message is null ? 2 : 5, msg = message ?? "" } });
            case "stop":
                Torrents.Single(t => body == $"hashes={t.Hash}").Pause();
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            case "start":
                Torrents.Single(t => body == $"hashes={t.Hash}").Resume();
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            case "delete":
                if (Torrents.Find(t => body.StartsWith($"hashes={t.Hash}&deleteFiles=")) is { } torrent)
                {
                    Torrents.Remove(torrent);
                    if (body.EndsWith("false")) break;
                    foreach (var path in torrent.Files.Select(f => Path.Combine(torrent.SavePath, f.Name)).Where(File.Exists)) File.Delete(path);
                }
                break;
            default:
                throw new InvalidOperationException($"unexpected call to {uri}");
        }
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    [GeneratedRegex(FakeSite.TorrentFile + ":([^;]*);")]
    private static partial Regex AddedId();

    private HttpResponseMessage Discord(string body)
    {
        if (DiscordRefusals.TryDequeue(out var refusal)) return refusal;
        DiscordMessages.Enqueue(body);
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    private static HttpResponseMessage Json(object value) => Text(JsonSerializer.Serialize(value));

    private static HttpResponseMessage Text(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
}

/// <summary>A series as TMDB lists it.</summary>
/// <param name="TvdbId">Null when TMDB does not know it.</param>
public sealed record TrendingShow(int Id, string Name, int? TvdbId, string? ImdbId)
{
    public string? HungarianName { get; init; }
    public string FirstAired { get; init; } = "2021-08-31";
    public bool IsAdult { get; init; }
    public bool IsSoftcore { get; init; }
    public int Votes { get; init; } = 10;

    public object JsonIn(bool hungarian) => new
    {
        id = Id, name = hungarian ? HungarianName ?? Name : Name, original_name = Name, overview = "About it.", poster_path = "/show.jpg",
        first_air_date = FirstAired, adult = IsAdult, softcore = IsSoftcore, vote_count = Votes,
    };
}

/// <param name="Paths">A version each.</param>
public sealed record LibraryItem(Guid Id, string Title, string? Imdb, string? Tmdb, params string[] Paths)
{
    public Guid VersionId(int index) => index == 0 ? Id : new Guid(index, 0, 0, new byte[8]);

    public string Json => JsonSerializer.Serialize(new
    {
        Id = Id.ToString("N"),
        Name = Title,
        ProductionYear = 2020,
        Path = Paths.FirstOrDefault(),
        ProviderIds = new { Imdb, Tmdb },
        MediaSources = Paths.Select((path, index) => MediaSource(VersionId(index), path)),
    });

    public static object MediaSource(Guid id, string path) => new
    {
        Id = id.ToString("N"),
        Path = path,
        Size = 5_000_000_000,
        MediaStreams = new object[]
        {
            new { Type = "Video", Width = 1280, Height = 690, IsForced = false },
            new { Type = "Audio", Language = "hun", IsForced = false },
            new { Type = "Audio", Language = "hun", IsForced = false },
            new { Type = "Audio", Language = "tlh", IsForced = false },
            new { Type = "Audio", Language = "und", IsForced = false },
            new { Type = "Subtitle", Language = "eng", IsForced = false },
            new { Type = "Subtitle", Language = "hun", IsForced = true },
            new { Type = "Subtitle", IsForced = false },
        },
    };
}

public sealed record SeriesItem(Guid Id, string Title, string? Imdb, string? Tvdb, string Path, params EpisodeItem[] Episodes)
{
    public string Json => JsonSerializer.Serialize(new
    {
        Id = Id.ToString("N"),
        Name = Title,
        ProductionYear = 2020,
        Path,
        ProviderIds = new { Imdb, Tvdb },
    });
}

/// <param name="Path">Of its only version, which has the episode's ID.</param>
public sealed record EpisodeItem(Guid Id, int? Season, int? Number, int? LastNumber, string Title, string Path)
{
    public string Json => JsonSerializer.Serialize(new
    {
        Id = Id.ToString("N"),
        Name = Title,
        ParentIndexNumber = Season,
        IndexNumber = Number,
        IndexNumberEnd = LastNumber,
        MediaSources = new[] { LibraryItem.MediaSource(Id, Path) },
    });
}

/// <summary>A torrent in qBittorrent, downloading unless a test changes that.</summary>
public sealed class FakeTorrent(string hash, string savePath)
{
    public string Hash { get; } = hash;
    public string SavePath { get; } = savePath;
    public string Name { get; set; } = $"Torrent {hash}";
    public string State { get; set; } = "downloading";
    public bool IsInOrder { get; set; }
    public long Eta { get; set; } = 600;
    public long AddedOn { get; set; }
    public double Progress { get; set; } = 0.25;
    public long SeedingSeconds { get; set; } = 3600;

    /// <summary>With names relative to the save path.</summary>
    public List<(string Name, long Size, double Progress)> Files { get; } = [];

    /// <summary>By the names of the files. Those that are not here have the normal one, 1.</summary>
    public Dictionary<string, int> Priorities { get; } = [];

    public int PriorityOf(string file) => Priorities.GetValueOrDefault(file, 1);

    /// <summary>The names of the files that are not downloaded.</summary>
    public IReadOnlyList<string> Unwanted => Files.Select(f => f.Name).Where(f => PriorityOf(f) == 0).ToList();

    /// <summary>What its tracker refuses it with; null when all is well.</summary>
    public string? TrackerError { get; set; }

    /// <summary>Those that were added by hand, with the state that the torrent had then.</summary>
    public List<string> AddedPeers { get; } = [];

    public void AddPeer(string address) => AddedPeers.Add($"{address} {State}");

    /// <summary>How often it was stopped.</summary>
    public int Stops { get; private set; }

    public void Pause()
    {
        Stops++;
        State = HasAll ? "stoppedUP" : "stoppedDL";
    }

    public void Resume() => State = HasAll ? "uploading" : "downloading";

    private bool HasAll => Files.Count > 0 && Files.All(f => f.Progress >= 1 || Unwanted.Contains(f.Name));

    /// <summary>The torrent's own folder or file; the whole save path when it has neither.</summary>
    private string ContentPath => Files.Select(f => f.Name.Split('/')[0]).Distinct().ToList() is [var root] ? Path.Combine(SavePath, root) : SavePath;

    private bool IsComplete => State is "uploading" or "stalledUP" or "stoppedUP";

    public string Json => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["hash"] = Hash, ["name"] = Name, ["save_path"] = SavePath, ["content_path"] = ContentPath, ["state"] = State,
        ["progress"] = IsComplete ? 1 : Progress, ["eta"] = IsComplete ? 8640000 : Eta, ["dlspeed"] = 1, ["downloaded"] = 1000,
        ["seeding_time"] = SeedingSeconds, ["ratio"] = 0.5, ["size"] = Files.Where(f => !Unwanted.Contains(f.Name)).Sum(f => f.Size), ["added_on"] = AddedOn,
        ["seq_dl"] = IsInOrder, ["f_l_piece_prio"] = IsInOrder,
    });
}

/// <summary>The body of an answer whose time runs out while it is read.</summary>
file sealed class StalledContent : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw new TaskCanceledException("timeout");

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}
