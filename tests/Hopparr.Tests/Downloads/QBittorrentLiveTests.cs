using System.Security.Cryptography;
using System.Text;
using Hopparr.Server.Downloads;
using Xunit;
using Xunit.Abstractions;

namespace Hopparr.Tests.Downloads;

/// <summary>
/// Runs against a real, throwaway qBittorrent, started by tests/live-qbittorrent.sh. Never point it at one you use.
/// Skipped unless HOPPARR_TEST_QBITTORRENT_URL is set; HOPPARR_TEST_QBITTORRENT_KEY holds the API key.
/// </summary>
public sealed class QBittorrentLiveTests(ITestOutputHelper output)
{
    private const string UrlVariable = "HOPPARR_TEST_QBITTORRENT_URL";

    /// <summary>The same folder in this container and in qBittorrent's.</summary>
    private const string SavePath = "/downloads";

    [LiveFact]
    public async Task Adds_reads_and_removes_a_torrent()
    {
        using var http = new HttpClient();
        var url = new Uri(Environment.GetEnvironmentVariable(UrlVariable)!);
        var client = new QBittorrentClient(http, new QBittorrentSettings(url, Environment.GetEnvironmentVariable("HOPPARR_TEST_QBITTORRENT_KEY")!));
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
        Assert.Equal([new TorrentFile(name, file, data.Length, 0, true)], await client.GetFilesAsync(download, default));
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

    private static async Task<TorrentStatus> WaitForAsync(QBittorrentClient client, string hash, TorrentState state)
    {
        for (var i = 0; ; i++)
        {
            var status = Assert.Single(await client.GetAsync([hash], default));
            if (status.State == state)
                return status;
            Assert.True(i < 100, $"still {status}");
            await Task.Delay(100);
        }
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

    private sealed class LiveFactAttribute : FactAttribute
    {
        public LiveFactAttribute()
        {
            if (Environment.GetEnvironmentVariable(UrlVariable) is null)
                Skip = $"{UrlVariable} is not set; run tests/live-qbittorrent.sh";
        }
    }
}
