using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Hopparr.Tests;

/// <summary>TMDB, Jellyfin, qBittorrent and Discord behind one HTTP handler.</summary>
public sealed class FakeServices : HttpMessageHandler
{
    public const string Hash = "0123456789abcdef0123456789abcdef01234567";

    private readonly Dictionary<int, string> movies = [];

    /// <summary>The hosts that were called.</summary>
    public ConcurrentQueue<string> Calls { get; } = [];

    /// <summary>Hosts that do not answer.</summary>
    public HashSet<string> Down { get; } = [];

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

    /// <summary>What Jellyfin was asked to scan: an endpoint per scan.</summary>
    public List<string> Scans { get; } = [];

    /// <summary>qBittorrent's word for the torrent's state; null when it does not have the torrent.</summary>
    public string? TorrentState { get; set; }
    public string ContentPath { get; set; } = "";
    public List<string> AddedTorrents { get; } = [];

    /// <summary>Torrents that Hopparr did not add. Their files are deleted with them, as qBittorrent does.</summary>
    public List<OtherTorrent> OtherTorrents { get; } = [];

    /// <param name="homeRelease">Date of the digital release; null when there is none.</param>
    /// <param name="english">Empty when TMDB has no English title.</param>
    public void AddMovie(
        int id, string hungarian, string english = "Iron Meadow", string cinema = "2020-01-01", string? homeRelease = "2020-06-01") =>
        AddMovieJson(id, $$$"""
            {
              "id": {{{id}}}, "imdb_id": "{{{ImdbId(id)}}}", "title": "{{{hungarian}}}", "original_title": "Eredeti cím",
              "original_language": "en", "release_date": "{{{cinema}}}", "runtime": 100, "poster_path": "/poster.jpg", "overview": "", "vote_count": 10, "keywords": {"keywords": []},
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
        if (Down.Contains(uri.Host)) throw new HttpRequestException("connection refused");
        if (Silent.Contains(uri.Host)) await Task.Delay(Timeout.Infinite, ct);
        if (Errors.TryGetValue(uri.Host, out var error)) return new HttpResponseMessage(error);

        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        return uri.Host switch
        {
            "api.themoviedb.org" => Tmdb(uri),
            "jellyfin" => Jellyfin(request),
            "qbittorrent" => QBittorrent(uri, body),
            "discord.com" => Discord(body),
            _ => throw new InvalidOperationException($"unexpected call to {uri}"),
        };
    }

    private HttpResponseMessage Tmdb(Uri uri)
    {
        if (uri.AbsolutePath.StartsWith("/3/find/"))
        {
            Assert.Contains("external_source=imdb_id", uri.Query);
            return Json(new { movie_results = movies.Keys.Where(id => ImdbId(id) == uri.Segments[^1]).Select(id => new { id }) });
        }
        if (uri.AbsolutePath == "/3/search/movie")
            return Text($$"""{"results": [{{string.Join(',', movies.Values)}}]}""");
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
                LastItemsQuery = request.RequestUri.Query;
                var items = Library
                    .Select(id => new LibraryItem(Guid.NewGuid(), "In the library", ImdbId(id), $"{id}", FilesOf(id)))
                    .Concat(Items)
                    .Where(i => !LastItemsQuery.Contains("&ids=") || LastItemsQuery.Contains($"&ids={i.Id:N}"))
                    .ToList();
                return Text($$"""{"Items": [{{string.Join(',', items.Select(i => i.Json))}}], "TotalRecordCount": {{items.Count}}}""");
            case "/Library/VirtualFolders":
                return Json(new object[]
                {
                    new { ItemId = "shows", Locations = new[] { "/media/shows" } },
                    new { ItemId = "movies", Locations = new[] { LibraryFolder } },
                });
            case "/Library/Refresh" or "/Items/movies/Refresh":
                Scans.Add(request.RequestUri.AbsolutePath);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            default:
                return Json(new { Name = UserNames.GetValueOrDefault(Guid.Parse(request.RequestUri.Segments[^1]), "Kovács_Béla") });
        }
    }

    private string[] FilesOf(int id) => Directory.Exists(LibraryFolder)
        ? Directory.GetFiles(LibraryFolder, "*.mkv", SearchOption.AllDirectories).Where(f => f.Contains(ImdbId(id))).ToArray()
        : [];

    private HttpResponseMessage QBittorrent(Uri uri, string body)
    {
        switch (uri.AbsolutePath)
        {
            case "/api/v2/torrents/info" when uri.Query == "":
                return Text($"[{string.Join(',', OtherTorrents.Select(t => t.Json))}]");
            case "/api/v2/torrents/files":
                return Json(OtherTorrents.Single(t => uri.Query == $"?hash={t.Hash}").Files.Select(name => new { name }));
            case "/api/v2/torrents/delete":
                var torrent = OtherTorrents.Single(t => body == $"hashes={t.Hash}&deleteFiles=true");
                OtherTorrents.Remove(torrent);
                foreach (var file in torrent.Files) File.Delete(Path.Combine(torrent.SavePath, file));
                return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        if (uri.AbsolutePath == "/api/v2/torrents/add")
        {
            AddedTorrents.Add(body);
            TorrentState = "downloading";
            return Json(new { added_torrent_ids = new[] { Hash } });
        }
        if (TorrentState is null) return Text("[]");
        return Text($$"""
            [{"hash": "{{Hash}}", "name": "x", "save_path": "/", "state": "{{TorrentState}}", "progress": 0.25, "eta": 600, "dlspeed": 1,
              "content_path": "{{ContentPath}}", "downloaded": 1, "seeding_time": 0, "ratio": 0}]
            """);
    }

    private HttpResponseMessage Discord(string body)
    {
        if (DiscordRefusals.TryDequeue(out var refusal)) return refusal;
        DiscordMessages.Enqueue(body);
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    private static HttpResponseMessage Json(object value) => Text(JsonSerializer.Serialize(value));

    private static HttpResponseMessage Text(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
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
        MediaSources = Paths.Select((path, index) => new
        {
            Id = VersionId(index).ToString("N"),
            Path = path,
            Size = 5_000_000_000,
            MediaStreams = new object[]
            {
                new { Type = "Video", Height = 720, IsForced = false },
                new { Type = "Audio", Language = "hun", IsForced = false },
                new { Type = "Audio", Language = "hun", IsForced = false },
                new { Type = "Audio", Language = "tlh", IsForced = false },
                new { Type = "Audio", Language = "und", IsForced = false },
                new { Type = "Subtitle", Language = "eng", IsForced = false },
                new { Type = "Subtitle", Language = "hun", IsForced = true },
                new { Type = "Subtitle", IsForced = false },
            },
        }),
    });
}

/// <param name="Files">Relative to the save path.</param>
public sealed record OtherTorrent(string Hash, string SavePath, string ContentPath, params string[] Files)
{
    public string Json => $$"""
        {"hash": "{{Hash}}", "name": "Torrent {{Hash}}", "save_path": "{{SavePath}}", "content_path": "{{ContentPath}}",
         "state": "stalledUP", "progress": 1, "eta": 8640000, "dlspeed": 0, "downloaded": 1000, "seeding_time": 3600, "ratio": 0.5}
        """;
}
