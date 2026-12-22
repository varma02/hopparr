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
        server.Answer("torrents/files", HttpStatusCode.OK, """[{"name":"Film/film.mkv","size":100,"progress":0.5},{"name":"Film/Subs/hu.srt","size":1,"progress":1},{"name":"film.nfo","size":1,"progress":1}]""");

        var torrent = Assert.Single(await client.GetAllAsync(default));

        Assert.Equal((7000, DateTimeOffset.FromUnixTimeSeconds(1700000000), true), (torrent.SizeBytes, torrent.AddedAt, torrent.IsInOrder));
        Assert.Equal(new TorrentFile("Film/film.mkv", "/downloads/Film/film.mkv", 100, 0.5), (await client.GetFilesAsync(torrent, default))[0]);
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
