using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Hopparr.Server.Downloads;

public sealed record QBittorrentSettings(Uri Url, string ApiKey);

/// <summary>Talks to qBittorrent 5.2 (WebAPI 2.15). It sets no share limits, so the user's own limits apply.</summary>
public sealed partial class QBittorrentClient(HttpClient http, QBittorrentSettings settings)
{
    private const string Category = "hopparr";

    /// <summary>qBittorrent's value for "unknown ETA".</summary>
    private const long UnknownEta = 8640000;

    /// <summary>The states of a tracker that has answered: it takes the announces, or it answers them with an error.</summary>
    private const int TrackerWorking = 2, TrackerRefused = 5;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>Adds a .torrent file and returns its hash once qBittorrent lists it. Adding one that is already there also succeeds.</summary>
    /// <param name="savePath">Absolute folder, as qBittorrent sees it.</param>
    /// <param name="inOrder">See <see cref="TorrentStatus.IsInOrder"/>.</param>
    public Task<string> AddAsync(byte[] torrentFile, string savePath, bool inOrder, CancellationToken ct) =>
        AddAsync(torrentFile, savePath, inOrder, isStopped: false, ct);

    /// <summary>
    /// Like <see cref="AddAsync(byte[], string, bool, CancellationToken)"/>, but nothing is downloaded before
    /// <see cref="SetWantedFilesAsync"/>. A torrent that is already there goes on as it is.
    /// </summary>
    public Task<string> AddStoppedAsync(byte[] torrentFile, string savePath, bool inOrder, CancellationToken ct) =>
        AddAsync(torrentFile, savePath, inOrder, isStopped: true, ct);

    private async Task<string> AddAsync(byte[] torrentFile, string savePath, bool inOrder, bool isStopped, CancellationToken ct)
    {
        using var form = TorrentForm(torrentFile);
        form.Add(new StringContent(Category), "category");
        form.Add(new StringContent(savePath), "savepath");
        // These override the user's defaults for new torrents, which could leave it stopped or without its own folder.
        form.Add(new StringContent(isStopped ? "true" : "false"), "stopped");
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
        return (await GetFileEntriesAsync(torrent.Hash, ct))
            .Select(f => new TorrentFile(f.Name, Path.GetFullPath(f.Name, torrent.SavePath), f.Size, f.Progress, f.Priority))
            .ToList();
    }

    /// <summary>
    /// Has a torrent download exactly these files, and starts it. More files can be added at any time: a complete torrent then
    /// goes back to downloading, and is not reported as complete any more once this returns. It can take minutes until it finds
    /// peers again. Files that are no longer wanted stay on disk as far as they are there.
    /// </summary>
    /// <param name="wanted">Names in the torrent, with their priorities.</param>
    /// <exception cref="ArgumentException">The torrent does not have one of them, or none is wanted. Nothing was changed.</exception>
    public async Task SetWantedFilesAsync(string hash, IReadOnlyDictionary<string, FilePriority> wanted, CancellationToken ct)
    {
        var files = await GetFileEntriesAsync(hash, ct);
        if (wanted.Count == 0 || wanted.Keys.Except(files.Select(f => f.Name)).Any())
            throw new ArgumentException($"torrent {hash} does not have these files: {string.Join(", ", wanted.Keys)}", nameof(wanted));

        // Without a stop in between, qBittorrent forgets how long the torrent has seeded, and does not ask the tracker for
        // peers until the next regular announce.
        if (files.Any(f => f.IsWanted != wanted.ContainsKey(f.Name)))
            await PostAsync("torrents/stop", ct, ("hashes", hash));
        await SetPrioritiesAsync(hash, files, wanted, ct);
        await PostAsync("torrents/start", ct, ("hashes", hash));

        var isMissing = files.Any(f => wanted.ContainsKey(f.Name) && f.Progress < 1);
        await WaitForAsync(hash, t => t.State != TorrentState.Stopped && !(isMissing && t.State == TorrentState.Complete), ct);
    }

    /// <summary>Changes the priorities of the files that a torrent downloads already, whether or not it is paused.</summary>
    /// <param name="wanted">All of them.</param>
    public async Task SetPrioritiesAsync(string hash, IReadOnlyDictionary<string, FilePriority> wanted, CancellationToken ct) =>
        await SetPrioritiesAsync(hash, await GetFileEntriesAsync(hash, ct), wanted, ct);

    private async Task SetPrioritiesAsync(string hash, FileEntry[] files, IReadOnlyDictionary<string, FilePriority> wanted, CancellationToken ct)
    {
        // Rarely, qBittorrent 5.2 does not do quick calls in their order, and one that was earlier wins, although it lists the files as
        // asked for. So all files that are added come in the first call: then only their order can be lost, and none of them.
        var added = files.Where(f => !f.IsWanted && wanted.ContainsKey(f.Name)).ToList();
        if (added.Count > 0) await SetAsync(FilePriority.Normal, added);
        var changed = files
            // The order does not matter any more for a file that is complete.
            .Where(f => f.IsWanted != wanted.ContainsKey(f.Name) || (f.Progress < 1 && f.Priority != wanted.GetValueOrDefault(f.Name)))
            .Where(f => !added.Contains(f) || wanted[f.Name] != FilePriority.Normal)
            .ToLookup(f => wanted.GetValueOrDefault(f.Name));
        foreach (var same in changed) await SetAsync(same.Key, same);

        Task SetAsync(FilePriority priority, IEnumerable<FileEntry> of) =>
            PostAsync("torrents/filePrio", ct, ("hash", hash), ("id", string.Join('|', of.Select(f => f.Index))), ("priority", $"{(int)priority}"));
    }

    /// <summary>See <see cref="Contracts.ServerSettings.AddsUnreachablePeer"/>. The address is the discard port of qBittorrent's own machine.</summary>
    public Task AddUnreachablePeerAsync(string hash, CancellationToken ct) =>
        PostAsync("torrents/addPeers", ct, ("hashes", hash), ("peers", "127.0.0.1:9"));

    /// <summary>
    /// Whether the site has deleted the torrent, as its tracker says. False while the tracker has not answered or does not
    /// answer, and when it refuses for another reason.
    /// </summary>
    public async Task<bool> IsUnregisteredAsync(string hash, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, $"torrents/trackers?hash={hash}", null, ct);
        // DHT and the like are listed as trackers with a negative tier.
        var answers = (await ReadAsync<Tracker[]>(response, ct))
            .Where(t => t.Tier >= 0 && t.Status is TrackerWorking or TrackerRefused)
            .Select(t => t.Msg)
            .ToList();
        return answers.Count > 0 && answers.All(Unregistered().IsMatch);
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
        await PostAsync(isPaused ? "torrents/stop" : "torrents/start", ct, ("hashes", hash));
        await WaitForAsync(hash, t => t.State == TorrentState.Complete || (t.State == TorrentState.Stopped) == isPaused, ct);
    }

    /// <summary>Does nothing when the torrent is not there.</summary>
    public Task RemoveAsync(string hash, bool deleteFiles, CancellationToken ct) =>
        PostAsync("torrents/delete", ct, ("hashes", hash), ("deleteFiles", deleteFiles ? "true" : "false"));

    /// <summary>qBittorrent answers about 1.5 seconds before it lists the new state, which would look as if nothing had happened.</summary>
    private async Task WaitForAsync(string hash, Func<TorrentStatus, bool> isListed, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            if ((await GetAsync([hash], ct)).All(isListed))
                return;
            await Task.Delay(100, ct);
        }
    }

    private async Task<FileEntry[]> GetFileEntriesAsync(string hash, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, $"torrents/files?hash={hash}", null, ct);
        return await ReadAsync<FileEntry[]>(response, ct);
    }

    private async Task PostAsync(string endpoint, CancellationToken ct, params (string Name, string Value)[] values)
    {
        using var form = new FormUrlEncodedContent(values.Select(v => KeyValuePair.Create(v.Name, v.Value)));
        (await SendAsync(HttpMethod.Post, endpoint, form, ct)).Dispose();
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

    /// <summary>"Unregistered torrent", "Torrent not found" and the like, but not "Passkey not registered".</summary>
    [GeneratedRegex(
        @"^(?!.*\b(pass ?key|user|account|client|ip)\b).*(unregistered|not registered|\b(torrent|(info ?_?)?hash)\b.*(\bnot found|(\bnot|n't) exist|\bdeleted)|\b(unknown|deleted) torrent)",
        RegexOptions.IgnoreCase)]
    private static partial Regex Unregistered();

    // The property names below follow qBittorrent's JSON keys.
    private sealed record AddResponse(string[] AddedTorrentIds);

    private sealed record ParsedTorrent(string Hash);

    /// <param name="Name">The path in the torrent, with its folder.</param>
    private sealed record FileEntry(int Index, string Name, long Size, double Progress, FilePriority Priority)
    {
        public bool IsWanted => Priority != FilePriority.None;
    }

    /// <param name="Msg">From the tracker when it answered, else qBittorrent's own words.</param>
    private sealed record Tracker(int Tier, int Status, string Msg);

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
