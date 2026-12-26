using System.Net;
using Hopparr.Server.Downloads;
using Xunit;

namespace Hopparr.Tests.Downloads;

public sealed class QBittorrentClientTests
{
    private const string Hash = "0123456789abcdef0123456789abcdef01234567";

    private readonly FakeQBittorrent server = new();
    private readonly QBittorrentClient client;

    public QBittorrentClientTests() =>
        client = new QBittorrentClient(new HttpClient(server), new QBittorrentSettings(new Uri("http://qbt:8080/"), "key"));

    [Fact]
    public async Task Add_uploads_the_file_and_returns_its_hash()
    {
        server.Answer("torrents/add", HttpStatusCode.OK,
            $$"""{"success_count":1,"failure_count":0,"pending_count":0,"added_torrent_ids":["{{Hash}}"]}""");
        server.Answer("torrents/info", HttpStatusCode.OK, Info("checkingResumeData"));

        Assert.Equal(Hash, await client.AddAsync("torrent-bytes"u8.ToArray(), "/downloads/movies", inOrder: false, default));

        var request = server.Requests[0];
        Assert.Equal("Bearer key", request.Authorization);
        Assert.Contains("torrent-bytes", request.Body);
        Assert.Contains("/downloads/movies", request.Body);
        Assert.Contains("hopparr", request.Body);
        Assert.DoesNotContain("name=urls", request.Body);
        Assert.DoesNotContain("Limit", request.Body);
        Assert.Contains("name=useDownloadPath", request.Body);
        Assert.DoesNotContain("name=sequentialDownload", request.Body);
        Assert.DoesNotContain("name=firstLastPiecePrio", request.Body);

        await client.AddAsync([1], "/downloads", inOrder: true, default);
        Assert.Contains("name=sequentialDownload\r\n\r\ntrue", server.Requests[2].Body);
        Assert.Contains("name=firstLastPiecePrio\r\n\r\ntrue", server.Requests[2].Body);
    }

    [Fact]
    public async Task Adding_a_torrent_that_is_already_there_returns_its_hash()
    {
        server.Answer("torrents/add", HttpStatusCode.Conflict, "Conflict");
        server.Answer("torrents/parseMetadata", HttpStatusCode.OK, $$"""[{"hash":"{{Hash}}"}]""");
        server.Answer("torrents/info", HttpStatusCode.OK, Info("stalledUP"));

        Assert.Equal(Hash, await client.AddAsync([1], "/downloads", inOrder: false, default));
    }

    [Fact]
    public async Task A_conflict_for_a_torrent_that_is_not_there_is_an_error()
    {
        server.Answer("torrents/add", HttpStatusCode.Conflict, "Conflict");
        server.Answer("torrents/parseMetadata", HttpStatusCode.OK, $$"""[{"hash":"{{Hash}}"}]""");
        server.Answer("torrents/info", HttpStatusCode.OK, "[]");

        var error = await Assert.ThrowsAsync<QBittorrentRejectedException>(() => client.AddAsync([1], "/downloads", inOrder: false, default));
        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
    }

    [Theory]
    [InlineData("downloading", TorrentState.Downloading)]
    [InlineData("queuedDL", TorrentState.Downloading)]
    [InlineData("stalledDL", TorrentState.Stalled)]
    [InlineData("stoppedDL", TorrentState.Stopped)]
    [InlineData("moving", TorrentState.Checking)]
    [InlineData("checkingUP", TorrentState.Checking)]
    [InlineData("uploading", TorrentState.Complete)]
    [InlineData("stoppedUP", TorrentState.Complete)]
    [InlineData("missingFiles", TorrentState.MissingFiles)]
    [InlineData("error", TorrentState.Error)]
    public async Task Maps_states(string text, TorrentState expected)
    {
        server.Answer("torrents/info", HttpStatusCode.OK, Info(text));

        Assert.Equal(expected, Assert.Single(await client.GetAsync([Hash], default)).State);
    }

    [Theory]
    [InlineData("downloading", 90, 90)]
    [InlineData("downloading", 8640000, null)]
    [InlineData("uploading", 90, null)] // The time left until a share limit, not until completion.
    public async Task Eta_is_null_unless_it_is_known(string state, long eta, int? expectedSeconds)
    {
        server.Answer("torrents/info", HttpStatusCode.OK, Info(state, eta));

        Assert.Equal(expectedSeconds, Assert.Single(await client.GetAsync([Hash], default)).Eta?.TotalSeconds);
    }

    [Fact]
    public async Task Asking_for_no_torrents_does_not_ask_for_all()
    {
        Assert.Empty(await client.GetAsync([], default));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Missing_torrent_unreachable_server_and_wrong_key_are_different()
    {
        server.Answer("torrents/info", HttpStatusCode.OK, "[]");
        Assert.Empty(await client.GetAsync([Hash], default));

        server.Answer("torrents/info", HttpStatusCode.Forbidden, "Forbidden");
        var rejected = await Assert.ThrowsAsync<QBittorrentRejectedException>(() => client.GetAsync([Hash], default));
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);

        server.Failure = new HttpRequestException("connection refused");
        await Assert.ThrowsAsync<QBittorrentUnreachableException>(() => client.GetAsync([Hash], default));

        server.Failure = new TaskCanceledException("timeout");
        await Assert.ThrowsAsync<QBittorrentUnreachableException>(() => client.GetAsync([Hash], default));
    }

    [Fact]
    public async Task A_torrents_paths_are_its_files_and_their_folders()
    {
        server.Answer("torrents/info", HttpStatusCode.OK, Info("uploading"));
        server.Answer("torrents/files", HttpStatusCode.OK, """[{"index":0,"name":"Film/film.mkv","size":100,"progress":0.5,"priority":6},{"index":1,"name":"Film/Subs/hu.srt","size":1,"progress":1,"priority":1},{"index":2,"name":"film.nfo","size":1,"progress":1,"priority":1}]""");

        var torrent = Assert.Single(await client.GetAllAsync(default));

        Assert.Equal((7000, DateTimeOffset.FromUnixTimeSeconds(1700000000), true), (torrent.SizeBytes, torrent.AddedAt, torrent.IsInOrder));
        Assert.Equal(new TorrentFile("Film/film.mkv", "/downloads/Film/film.mkv", 100, 0.5, FilePriority.High), (await client.GetFilesAsync(torrent, default))[0]);
        Assert.Equal(
            ["/downloads/Film", "/downloads/Film/Subs", "/downloads/Film/Subs/hu.srt", "/downloads/Film/film.mkv", "/downloads/film.nfo"],
            (await client.GetPathsAsync(torrent, default)).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true, "deleteFiles=true")]
    [InlineData(false, "deleteFiles=false")]
    public async Task Remove_says_whether_to_delete_the_files(bool deleteFiles, string expected)
    {
        server.Answer("torrents/delete", HttpStatusCode.NoContent, "");

        await client.RemoveAsync(Hash, deleteFiles, default);

        Assert.Equal($"hashes={Hash}&{expected}", Assert.Single(server.Requests).Body);
    }

    [Theory]
    [InlineData(true, "torrents/stop", "stoppedDL")]
    [InlineData(false, "torrents/start", "stalledDL")]
    public async Task Pauses_and_resumes(bool isPaused, string endpoint, string stateAfter)
    {
        server.Answer(endpoint, HttpStatusCode.OK, "");
        server.Answer("torrents/info", HttpStatusCode.OK, Info(stateAfter));

        await client.SetPausedAsync(Hash, isPaused, default);

        Assert.Equal($"hashes={Hash}", server.Requests[0].Body);
    }

    [Fact]
    public async Task Add_stopped_waits_for_the_choice_of_files()
    {
        server.Answer("torrents/add", HttpStatusCode.OK, $$"""{"added_torrent_ids":["{{Hash}}"]}""");
        server.Answer("torrents/info", HttpStatusCode.OK, Info("stoppedDL"));

        Assert.Equal(Hash, await client.AddStoppedAsync([1], "/downloads", inOrder: true, default));

        Assert.Contains("name=stopped\r\n\r\ntrue", server.Requests[0].Body);
    }

    [Fact]
    public async Task Choosing_files_changes_only_what_is_different_and_starts_the_torrent()
    {
        foreach (var endpoint in new[] { "stop", "start", "filePrio" }) server.Answer($"torrents/{endpoint}", HttpStatusCode.OK, "");
        server.Answer("torrents/info", HttpStatusCode.OK, Info("downloading"));
        server.Answer("torrents/files", HttpStatusCode.OK, """
            [{"index":0,"name":"a","size":1,"progress":1,"priority":1},{"index":1,"name":"b","size":1,"progress":0,"priority":0},
             {"index":2,"name":"c","size":1,"progress":0,"priority":0},{"index":3,"name":"d","size":1,"progress":0,"priority":7},
             {"index":4,"name":"e","size":1,"progress":0,"priority":6}]
            """);

        await client.SetWantedFilesAsync(Hash, Files(("a", FilePriority.Maximum), ("b", FilePriority.Normal), ("c", FilePriority.Normal), ("e", FilePriority.High)), default);
        Assert.Equal( // The first one is complete, so its priority does not matter.
            ["", $"hashes={Hash}", $"hash={Hash}&id=1%7C2&priority=1", $"hash={Hash}&id=3&priority=0", $"hashes={Hash}", ""],
            server.Requests.Select(r => r.Body));

        server.Requests.Clear();
        await client.SetWantedFilesAsync(Hash, Files(("a", FilePriority.Normal), ("d", FilePriority.Maximum), ("e", FilePriority.High)), default);
        Assert.Equal(["", $"hashes={Hash}", ""], server.Requests.Select(r => r.Body)); // Only started.

        server.Requests.Clear();
        await Assert.ThrowsAsync<ArgumentException>(() => client.SetWantedFilesAsync(Hash, Files(("a", FilePriority.Normal), ("x", FilePriority.Normal)), default));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SetWantedFilesAsync(Hash, Files(), default));
        Assert.Equal(2, server.Requests.Count);

        // Another order of the same files does not stop the torrent, nor start it.
        server.Requests.Clear();
        await client.SetPrioritiesAsync(Hash, Files(("a", FilePriority.Normal), ("d", FilePriority.High), ("e", FilePriority.Normal)), default);
        Assert.Equal(["", $"hash={Hash}&id=3&priority=6", $"hash={Hash}&id=4&priority=1"], server.Requests.Select(r => r.Body));

        // More files come in a single call, and their order after that.
        server.Requests.Clear();
        await client.SetPrioritiesAsync(Hash, Files(("a", FilePriority.Normal), ("b", FilePriority.Maximum), ("c", FilePriority.Normal), ("d", FilePriority.Maximum), ("e", FilePriority.High)), default);
        Assert.Equal(["", $"hash={Hash}&id=1%7C2&priority=1", $"hash={Hash}&id=1&priority=7"], server.Requests.Select(r => r.Body));

        static Dictionary<string, FilePriority> Files(params (string Name, FilePriority Priority)[] files) => files.ToDictionary(f => f.Name, f => f.Priority);
    }

    [Theory]
    [InlineData(5, "Unregistered torrent", true)]
    [InlineData(5, "unregistered", true)]
    [InlineData(5, "Torrent not registered with this tracker.", true)]
    [InlineData(5, "Torrent is not found", true)]
    [InlineData(5, "info_hash not found", true)]
    [InlineData(5, "The torrent doesn't exist", true)]
    [InlineData(5, "Unknown torrent", true)]
    [InlineData(5, "Passkey not registered", false)]
    [InlineData(5, "Your client is not registered", false)]
    [InlineData(5, "Too many requests", false)]
    [InlineData(2, "", false)]
    [InlineData(1, "", false)]
    [InlineData(3, "unregistered torrent", false)] // Being asked again.
    [InlineData(4, "Host not found (authoritative)", false)]
    [InlineData(4, "skipping tracker announce (unreachable)", false)]
    public async Task Only_the_tracker_can_say_that_a_torrent_is_deleted(int status, string message, bool expected)
    {
        server.Answer("torrents/trackers", HttpStatusCode.OK, $$"""
            [{"url":"** [DHT] **","tier":-1,"status":2,"msg":""},{"url":"http://tracker/announce","tier":0,"status":{{status}},"msg":"{{message}}"}]
            """);

        Assert.Equal(expected, await client.IsUnregisteredAsync(Hash, default));
    }

    private static string Info(string state, long eta = 8640000) =>
        $$"""
        [{"hash":"{{Hash}}","name":"x","save_path":"/downloads","state":"{{state}}","progress":0.5,"eta":{{eta}},"dlspeed":1000,
          "content_path":"/downloads/x","downloaded":500,"seeding_time":60,"ratio":-1,"size":7000,"added_on":1700000000,"seq_dl":true,"f_l_piece_prio":true}]
        """;

    private sealed class FakeQBittorrent : HttpMessageHandler
    {
        private readonly Dictionary<string, (HttpStatusCode Status, string Body)> answers = [];

        public List<(string? Authorization, string Body)> Requests { get; } = [];
        public Exception? Failure { get; set; }

        public void Answer(string endpoint, HttpStatusCode status, string body) => answers[$"/api/v2/{endpoint}"] = (status, body);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Failure is not null)
                throw Failure;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.Headers.Authorization?.ToString(), body));
            var answer = answers[request.RequestUri!.AbsolutePath];
            return new HttpResponseMessage(answer.Status) { Content = new StringContent(answer.Body) };
        }
    }
}
