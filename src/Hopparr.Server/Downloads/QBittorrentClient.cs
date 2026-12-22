using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hopparr.Server.Downloads;

public sealed record QBittorrentSettings(Uri Url, string ApiKey);

/// <summary>Talks to qBittorrent 5.2 (WebAPI 2.15). It sets no share limits, so the user's own limits apply.</summary>
public sealed class QBittorrentClient(HttpClient http, QBittorrentSettings settings)
{
    private const string Category = "hopparr";

    /// <summary>qBittorrent's value for "unknown ETA".</summary>
    private const long UnknownEta = 8640000;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>Adds a .torrent file and returns its hash once qBittorrent lists it. Adding one that is already there also succeeds.</summary>
    /// <param name="savePath">Absolute folder, as qBittorrent sees it.</param>
    /// <param name="inOrder">See <see cref="TorrentStatus.IsInOrder"/>.</param>
    public async Task<string> AddAsync(byte[] torrentFile, string savePath, bool inOrder, CancellationToken ct)
    {
        using var form = TorrentForm(torrentFile);
        form.Add(new StringContent(Category), "category");
        form.Add(new StringContent(savePath), "savepath");
        // These override the user's defaults for new torrents, which could leave it stopped or without its own folder.
        form.Add(new StringContent("false"), "stopped");
        form.Add(new StringContent("None"), "stopCondition");
        form.Add(new StringContent("Original"), "contentLayout");
        // The files must be in their final place from the start, for a movie that is watched while it downloads.
        form.Add(new StringContent("false"), "useDownloadPath");
        if (inOrder)
        {
            form.Add(new StringContent("true"), "sequentialDownload");
            form.Add(new StringContent("true"), "firstLastPiecePrio");
        }

        string hash;
        try
        {
            using var response = await SendAsync(HttpMethod.Post, "torrents/add", form, ct);
            hash = (await ReadAsync<AddResponse>(response, ct)).AddedTorrentIds.Single();
        }
        catch (QBittorrentRejectedException e) when (e.StatusCode == HttpStatusCode.Conflict)
        {
            // Usually it is already there, but the answer says neither that nor the hash.
            hash = await ParseHashAsync(torrentFile, ct);
        }

        // qBittorrent answers before the torrent is listed, and can still fail to add it after that.
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if ((await GetAsync([hash], ct)).Count > 0)
                return hash;
            await Task.Delay(100, ct);
        }
        throw new QBittorrentRejectedException(HttpStatusCode.Conflict, $"torrent {hash} could not be added; see qBittorrent's log");
    }

    /// <summary>Returns the torrents that exist. A hash missing from the result is not in qBittorrent.</summary>
    public async Task<IReadOnlyList<TorrentStatus>> GetAsync(IReadOnlyCollection<string> hashes, CancellationToken ct)
    {
        // qBittorrent takes an empty filter as "all torrents".
        if (hashes.Count == 0)
            return [];

        using var response = await SendAsync(HttpMethod.Get, $"torrents/info?hashes={string.Join("%7C", hashes)}", null, ct);
        return (await ReadAsync<TorrentInfo[]>(response, ct)).Select(ToStatus).ToList();
    }

    /// <summary>All torrents, whoever added them.</summary>
    public async Task<IReadOnlyList<TorrentStatus>> GetAllAsync(CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "torrents/info", null, ct);
        return (await ReadAsync<TorrentInfo[]>(response, ct)).Select(ToStatus).ToList();
    }

    public async Task<IReadOnlyList<TorrentFile>> GetFilesAsync(TorrentStatus torrent, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, $"torrents/files?hash={torrent.Hash}", null, ct);
        return (await ReadAsync<FileEntry[]>(response, ct))
            .Select(f => new TorrentFile(f.Name, Path.GetFullPath(f.Name, torrent.SavePath), f.Size, f.Progress))
            .ToList();
    }

    /// <summary>The absolute paths of a complete torrent's files, and of the folders that it has them in.</summary>
    public async Task<IReadOnlySet<string>> GetPathsAsync(TorrentStatus torrent, CancellationToken ct)
    {
        var paths = new HashSet<string>();
        foreach (var file in await GetFilesAsync(torrent, ct))
        {
            for (var name = file.Name; name != ""; name = Path.GetDirectoryName(name)!)
                paths.Add(Path.Combine(torrent.SavePath, name));
        }
        return paths;
    }

    /// <summary>Pauses or resumes a torrent. Does nothing when it is not there.</summary>
    public async Task SetPausedAsync(string hash, bool isPaused, CancellationToken ct)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["hashes"] = hash });
        (await SendAsync(HttpMethod.Post, isPaused ? "torrents/stop" : "torrents/start", form, ct)).Dispose();

        // qBittorrent answers about 1.5 seconds before it lists the new state, which would look as if nothing had happened.
        for (var attempt = 0; attempt < 30; attempt++)
        {
            if ((await GetAsync([hash], ct)).All(t => t.State == TorrentState.Complete || (t.State == TorrentState.Stopped) == isPaused))
                return;
            await Task.Delay(100, ct);
        }
    }

    /// <summary>Does nothing when the torrent is not there.</summary>
    public async Task RemoveAsync(string hash, bool deleteFiles, CancellationToken ct)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["hashes"] = hash,
            ["deleteFiles"] = deleteFiles ? "true" : "false",
        });
        using var response = await SendAsync(HttpMethod.Post, "torrents/delete", form, ct);
    }

    private async Task<string> ParseHashAsync(byte[] torrentFile, CancellationToken ct)
    {
        using var form = TorrentForm(torrentFile);
        using var response = await SendAsync(HttpMethod.Post, "torrents/parseMetadata", form, ct);
        return (await ReadAsync<ParsedTorrent[]>(response, ct)).Single().Hash;
    }

    private static MultipartFormDataContent TorrentForm(byte[] torrentFile) =>
        new() { { new ByteArrayContent(torrentFile), "torrents", "hopparr.torrent" } };

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string endpoint, HttpContent? content, CancellationToken ct)
    {
        var url = $"{settings.Url.AbsoluteUri.TrimEnd('/')}/api/v2/{endpoint}";
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new QBittorrentUnreachableException(settings.Url, e);
        }

        if (response.IsSuccessStatusCode)
            return response;

        using (response)
            throw new QBittorrentRejectedException(response.StatusCode, await response.Content.ReadAsStringAsync(ct));
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new JsonException("qBittorrent answered with null");

    private static TorrentStatus ToStatus(TorrentInfo info)
    {
        var state = ParseState(info.State);
        // On a complete torrent, qBittorrent's ETA is the time left until a share limit.
        var hasEta = state != TorrentState.Complete && info.Eta < UnknownEta;
        return new TorrentStatus(
            info.Hash,
            info.Name,
            info.SavePath,
            state,
            info.Progress,
            hasEta ? TimeSpan.FromSeconds(info.Eta) : null,
            info.Dlspeed,
            info.ContentPath,
            info.Downloaded,
            TimeSpan.FromSeconds(info.SeedingTime),
            info.Ratio < 0 ? double.PositiveInfinity : info.Ratio,
            info.Size,
            DateTimeOffset.FromUnixTimeSeconds(info.AddedOn),
            info is { SeqDl: true, FirstLastPiecePrio: true });
    }

    private static TorrentState ParseState(string state) => state switch
    {
        "downloading" or "forcedDL" or "queuedDL" or "metaDL" or "forcedMetaDL" => TorrentState.Downloading,
        "stalledDL" => TorrentState.Stalled,
        "stoppedDL" => TorrentState.Stopped,
        "checkingDL" or "checkingUP" or "checkingResumeData" or "moving" or "unknown" => TorrentState.Checking,
        "uploading" or "forcedUP" or "queuedUP" or "stalledUP" or "stoppedUP" => TorrentState.Complete,
        "missingFiles" => TorrentState.MissingFiles,
        "error" => TorrentState.Error,
        _ => throw new JsonException($"unknown qBittorrent state '{state}'"),
    };

    // The property names below follow qBittorrent's JSON keys.
    private sealed record AddResponse(string[] AddedTorrentIds);

    private sealed record ParsedTorrent(string Hash);

    /// <param name="Name">The path in the torrent, with its folder.</param>
    private sealed record FileEntry(string Name, long Size, double Progress);

    private sealed record TorrentInfo(
        string Hash,
        string Name,
        string SavePath,
        string State,
        double Progress,
        long Eta,
        long Dlspeed,
        string ContentPath,
        long Downloaded,
        long SeedingTime,
        double Ratio,
        long Size,
        long AddedOn,
        bool SeqDl,
        [property: JsonPropertyName("f_l_piece_prio")] bool FirstLastPiecePrio);
}

/// <summary>qBittorrent did not answer. This says nothing about whether a torrent exists.</summary>
public sealed class QBittorrentUnreachableException(Uri url, Exception inner)
    : Exception($"qBittorrent at {url} is unreachable: {inner.Message}", inner);

/// <summary>qBittorrent answered with an error, for example 403 when the API key is wrong or 409 when a torrent cannot be added.</summary>
public sealed class QBittorrentRejectedException(HttpStatusCode statusCode, string answer)
    : Exception($"qBittorrent refused the request ({(int)statusCode}): {answer}")
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
