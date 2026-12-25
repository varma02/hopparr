using System.Security.Cryptography;
using System.Text;
using Hopparr.Server.Downloads;
using Hopparr.Server.Library;
using Hopparr.Server.Shows;
using Xunit;
using Xunit.Abstractions;

namespace Hopparr.Tests.Downloads;

/// <summary>
/// Runs against real, throwaway qBittorrents, started by tests/live-qbittorrent.sh. Never point it at one you use.
/// Skipped unless HOPPARR_TEST_QBITTORRENT_URL is set; the other variables are set there, too.
/// </summary>
public sealed class QBittorrentLiveTests(ITestOutputHelper output)
{
    private const string UrlVariable = "HOPPARR_TEST_QBITTORRENT_URL";

    /// <summary>The same folder in this container and in qBittorrent's.</summary>
    private const string SavePath = "/downloads";

    /// <summary>The save path of the seeder, as this container sees it.</summary>
    private const string SeederPath = "/seed";

    [LiveFact(UrlVariable, "tests/live-qbittorrent.sh")]
    public async Task Adds_reads_and_removes_a_torrent()
    {
        using var http = new HttpClient();
        var url = new Uri(Environment.GetEnvironmentVariable(UrlVariable)!);
        var client = Client(http, "QBITTORRENT");
        var data = RandomNumberGenerator.GetBytes(100_000);
        var name = $"árvíztűrő-{Guid.NewGuid():N}.mkv";
        var file = Path.Combine(SavePath, name);
        await File.WriteAllBytesAsync(file, data);
        var torrent = SingleFileTorrent(name, data);

        var hash = await client.AddAsync(torrent, SavePath, inOrder: true, default);
        output.WriteLine($"added: {hash}");
        Assert.Equal(hash, await client.AddAsync(torrent, SavePath, inOrder: true, default));

        var status = await WaitForAsync(client, hash, TorrentState.Complete);
        output.WriteLine($"complete: {status}");
        Assert.Equal(1, status.Progress);
        Assert.Null(status.Eta);
        Assert.Equal(file, status.ContentPath);

        await client.RemoveAsync(hash, deleteFiles: false, default);
        Assert.Empty(await client.GetAsync([hash], default));
        Assert.True(File.Exists(file));

        await client.AddAsync(torrent, SavePath, inOrder: true, default);
        await WaitForAsync(client, hash, TorrentState.Complete);
        await client.RemoveAsync(hash, deleteFiles: true, default);
        for (var i = 0; i < 50 && File.Exists(file); i++)
            await Task.Delay(100);
        Assert.False(File.Exists(file));

        await client.RemoveAsync(hash, deleteFiles: true, default); // Not there any more: no error.

        await client.AddAsync(torrent, SavePath, inOrder: true, default); // Without its data, so it stays a download.
        var download = await WaitForAsync(client, hash, TorrentState.Stalled);
        Assert.True(download.IsInOrder);
        Assert.Equal([new TorrentFile(name, file, data.Length, 0, FilePriority.Normal)], await client.GetFilesAsync(download, default));
        await client.SetPausedAsync(hash, isPaused: true, default);
        Assert.Equal(TorrentState.Stopped, (await client.GetAsync([hash], default)).Single().State);
        await client.SetPausedAsync(hash, isPaused: false, default);
        Assert.NotEqual(TorrentState.Stopped, (await client.GetAsync([hash], default)).Single().State);
        await client.RemoveAsync(hash, deleteFiles: true, default);
        await client.SetPausedAsync(hash, isPaused: true, default); // Not there any more: no error.

        var wrongKey = new QBittorrentClient(http, new QBittorrentSettings(url, "qbt_wrong"));
        var rejected = await Assert.ThrowsAsync<QBittorrentRejectedException>(() => wrongKey.GetAsync([hash], default));
        output.WriteLine($"wrong key: {rejected.Message}");
        var invalid = await Assert.ThrowsAsync<QBittorrentRejectedException>(() => client.AddAsync([1, 2, 3], SavePath, inOrder: true, default));
        output.WriteLine($"invalid file: {invalid.Message}");
        var nobody = new QBittorrentClient(http, new QBittorrentSettings(new Uri("http://127.0.0.1:1"), "key"));
        await Assert.ThrowsAsync<QBittorrentUnreachableException>(() => nobody.GetAsync([hash], default));
    }

    [LiveFact(UrlVariable, "tests/live-qbittorrent.sh")]
    public async Task Downloads_one_season_of_a_pack_and_later_another_one()
    {
        using var http = new HttpClient();
        using var tracker = new LiveTracker(7000);
        var client = Client(http, "QBITTORRENT");
        var seeder = Client(http, "SEEDER");
        var folder = $"Show.S01-S02.720p-{Guid.NewGuid():N}";
        var pack = new (string Name, byte[] Data)[]
        {
            // Files share pieces with the next ones, as in real torrents.
            ("Show.S01.720p/Show.S01E01.720p.mkv", RandomNumberGenerator.GetBytes(3_100_000)),
            ("Show.S01.720p/Show.S01E02.720p.mkv", RandomNumberGenerator.GetBytes(3_100_000)),
            ("Show.S02.720p/Show.S02E01.720p.mkv", RandomNumberGenerator.GetBytes(3_100_000)),
            ("Show.S02.720p/Show.S02E02.720p.mkv", RandomNumberGenerator.GetBytes(3_100_000)),
            ("Show.nfo", RandomNumberGenerator.GetBytes(500)),
        };
        foreach (var (name, data) in pack)
        {
            var path = Path.Combine(SeederPath, folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, data);
        }
        var torrent = FolderTorrent(folder, pack, Environment.GetEnvironmentVariable("HOPPARR_TEST_TRACKER_URL")!);
        await WaitForAsync(seeder, await seeder.AddAsync(torrent, SavePath, inOrder: false, default), TorrentState.Complete);
        var library = Directory.CreateTempSubdirectory("hopparr-test-");
        var importer = new SeriesImporter(new LibraryFolder(library.FullName, foldersPerItem: 2));
        var show = new Series(42, "tt1234567", "A sorozat", "Show", "Show", "en", 2020, null);

        var hash = await client.AddStoppedAsync(torrent, SavePath, inOrder: true, default);
        Assert.False(Directory.Exists(Path.Combine(SavePath, folder)));

        await client.SetWantedFilesAsync(hash, await FilesOfAsync(1), default);
        var firstSeason = await WaitForAsync(client, hash, TorrentState.Complete);
        output.WriteLine($"season 1: {firstSeason}");
        Assert.Equal(1, firstSeason.Progress);
        Assert.InRange(firstSeason.SizeBytes, 6_200_500, 6_900_000); // Whole pieces.
        await ImportAsync("S01E01", "S01E02");
        Assert.False(File.Exists(Path.Combine(SavePath, folder, pack[3].Name)));

        await Task.Delay(TimeSpan.FromSeconds(7));
        var seeded = (await client.GetAsync([hash], default)).Single().SeedingTime;
        Assert.True(seeded >= TimeSpan.FromSeconds(5), $"seeded for {seeded}");

        await client.SetWantedFilesAsync(hash, await FilesOfAsync(1, 2), default);
        var extended = Assert.Single(await client.GetAsync([hash], default));
        output.WriteLine($"both seasons wanted: {extended}");
        Assert.NotEqual(TorrentState.Complete, extended.State);
        Assert.InRange(extended.Progress, 0.4, 0.99);
        var announces = tracker.Announces.Where(a => a.Client != tracker.Announces.First().Client).ToList();
        output.WriteLine($"announces with season 1: {string.Join(", ", announces)}");
        Assert.DoesNotContain(announces, a => a.Event == "completed" || a.Left == 0);

        // It would take minutes: a qBittorrent waits before it connects again to a peer that it had no use for. This one is new.
        await seeder.RemoveAsync(hash, deleteFiles: false, default);
        await WaitForAsync(seeder, await seeder.AddAsync(torrent, SavePath, inOrder: false, default), TorrentState.Complete);
        var bothSeasons = await WaitForAsync(client, hash, TorrentState.Complete);
        output.WriteLine($"both seasons: {bothSeasons}");
        Assert.True(bothSeasons.SeedingTime >= seeded);
        await ImportAsync("S01E01", "S01E02", "S02E01", "S02E02");
        await Task.Delay(TimeSpan.FromSeconds(2));
        output.WriteLine($"last announce: {tracker.Announces.Last()}");
        Assert.Equal(("completed", 0L), (tracker.Announces.Last().Event, tracker.Announces.Last().Left));

        Assert.False(await client.IsUnregisteredAsync(hash, default));
        tracker.Failure = "unregistered torrent";
        await client.SetPausedAsync(hash, isPaused: true, default);
        Assert.False(await client.IsUnregisteredAsync(hash, default));
        await client.SetPausedAsync(hash, isPaused: false, default);
        for (var i = 0; i < 100 && !await client.IsUnregisteredAsync(hash, default); i++) await Task.Delay(100);
        Assert.True(await client.IsUnregisteredAsync(hash, default));

        foreach (var one in new[] { client, seeder }) await one.RemoveAsync(hash, deleteFiles: true, default);
        library.Delete(recursive: true);

        async Task<Dictionary<string, FilePriority>> FilesOfAsync(params int[] seasons) => EpisodeContent
            .WantedFiles(await client.GetFilesAsync((await client.GetAsync([hash], default)).Single(), default), folder, e => seasons.Contains(e.Season))
            .ToDictionary(name => name, _ => FilePriority.Normal);

        async Task ImportAsync(params string[] expected)
        {
            var files = await client.GetFilesAsync((await client.GetAsync([hash], default)).Single(), default);
            var ready = EpisodeContent.Read(files, folder).Where(e => e.Video is { IsWanted: true, Progress: 1 }).ToList();
            Assert.Equal(expected, ready.Select(e => $"S{e.Season:00}E{e.Episodes[0]:00}"));
            foreach (var episode in ready)
            {
                var data = pack.Single(f => episode.Video.Name.EndsWith(f.Name)).Data;
                Assert.Equal(data, await File.ReadAllBytesAsync(importer.Import(episode, show, Path.Combine(library.FullName, SeriesImporter.FolderName(show)), []).VideoPath));
            }
        }
    }

    private static QBittorrentClient Client(HttpClient http, string name) => new(http, new QBittorrentSettings(
        new Uri(Environment.GetEnvironmentVariable($"HOPPARR_TEST_{name}_URL")!), Environment.GetEnvironmentVariable($"HOPPARR_TEST_{name}_KEY")!));

    private static async Task<TorrentStatus> WaitForAsync(QBittorrentClient client, string hash, TorrentState state)
    {
        for (var i = 0; ; i++)
        {
            var status = Assert.Single(await client.GetAsync([hash], default));
            if (status.State == state)
                return status;
            Assert.True(i < 300, $"still {status}");
            await Task.Delay(100);
        }
    }

    /// <summary>A private torrent, in one piece per 256 KiB.</summary>
    private static byte[] FolderTorrent(string name, IReadOnlyList<(string Name, byte[] Data)> files, string trackerUrl)
    {
        var pieces = files.SelectMany(f => f.Data).Chunk(262144).SelectMany(SHA1.HashData).ToArray();
        var list = string.Concat(files.Select(f => $"d6:lengthi{f.Data.Length}e4:pathl{string.Concat(f.Name.Split('/').Select(Text))}ee"));
        return [
            .. Encoding.UTF8.GetBytes($"d8:announce{Text(trackerUrl)}4:infod5:filesl{list}e4:name{Text(name)}12:piece lengthi262144e6:pieces{pieces.Length}:"),
            .. pieces,
            .. "7:privatei1eee"u8,
        ];

        static string Text(string text) => $"{text.Length}:{text}";
    }

    /// <summary>A private torrent without a tracker, in one piece per 16 KiB.</summary>
    private static byte[] SingleFileTorrent(string name, byte[] data)
    {
        var pieces = data.Chunk(16384).SelectMany(SHA1.HashData).ToArray();
        return [
            .. Encoding.UTF8.GetBytes($"d4:infod6:lengthi{data.Length}e4:name{Encoding.UTF8.GetByteCount(name)}:{name}12:piece lengthi16384e6:pieces{pieces.Length}:"),
            .. pieces,
            .. "7:privatei1eee"u8,
        ];
    }
}
