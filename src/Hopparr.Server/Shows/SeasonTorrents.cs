using Hopparr.Server.Downloads;
using Hopparr.Server.Library;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Shows;

/// <summary>
/// The torrents of seasons in qBittorrent. Requests for several seasons of a series can share one: it downloads what all of them
/// need, and is deleted only when nothing needs it.
/// </summary>
/// <remarks>Whoever calls this holds the series' gate in <see cref="SeasonWorkflow"/>, so the other requests do not change meanwhile.</remarks>
public sealed class SeasonTorrents(
    SeasonStore store,
    SettingsStore settings,
    SiteMonitor site,
    ITorrentSite rules,
    QBittorrentClient qBittorrent,
    LibraryFolders folders,
    AppConfig config,
    ILogger<SeasonTorrents> logger)
{
    /// <summary>A request's use of a torrent.</summary>
    private sealed record Holder(SeasonRequest Request, SeasonTorrent Download);

    /// <summary>The torrent of a download. A release is added, stopped, if qBittorrent does not have it.</summary>
    /// <returns>Null when it is not there and cannot be added.</returns>
    public async Task<TorrentStatus?> FindOrAddAsync(SeasonTorrent download, CancellationToken ct)
    {
        var torrent = download.Hash is null ? null : await GetAsync(download.Hash, ct);
        // Someone may have removed it since the download was made for other episodes.
        return torrent is null && download is SeasonRelease release ? await GetAsync(await AddAsync(release, ct), ct) : torrent;
    }

    /// <summary>Has the torrent download the files that are needed. It can be repeated when it was interrupted.</summary>
    /// <returns>Without the download when the torrent has none of its episodes.</returns>
    /// <exception cref="ImportException">An admin chose a torrent that has nothing of the season.</exception>
    public async Task<SeasonRequest> StartAsync(SeasonRequest request, SeasonTorrent download, TorrentStatus torrent, CancellationToken ct)
    {
        var files = await qBittorrent.GetFilesAsync(torrent, ct);
        var available = EpisodesOf(download, request.Season, files);
        var episodes = download.IsChosen ? available : download.Episodes.Intersect(available).ToList();
        if (download is SeasonRelease { IsChosen: false, TorrentId: var id } && episodes.Count < download.Episodes.Count)
        {
            logger.LogWarning("'{Name}' lacks episodes of season {Season} that were expected", download.Name, request.Season);
            // Even when it has some of them, it would only be picked again for the others.
            request = request with { RejectedTorrents = request.RejectedTorrents.Append(id).Distinct().ToList(), SearchedAt = null };
        }
        if (episodes.Count == 0)
        {
            request = request.Change(download.Key, _ => null);
            if (files.All(f => f.Progress == 0) && HoldersOf(request, torrent.Hash).Count == 0)
                await qBittorrent.RemoveAsync(torrent.Hash, deleteFiles: true, ct);
            return !download.IsChosen ? request
                : throw new ImportException(ImportFailure.NoVideo, $"'{download.Name}' has no video that is known to be an episode of season {request.Season}");
        }

        request = request.Change(download.Key, d => d with
        {
            Hash = torrent.Hash,
            Episodes = episodes,
            Stage = DownloadStage.Started,
            // An admin who chooses a release again wants it back.
            Links = d.IsChosen ? d.Links.Where(l => LibraryFolder.TargetOf(l.VideoPath) == l.Target).ToList() : d.Links,
        });
        await DownloadNeededAsync(request, download, torrent, files, ct);
        return request;
    }

    /// <summary>Has a torrent download what all requests need of it, the first episodes of the season first.</summary>
    private async Task DownloadNeededAsync(
        SeasonRequest request, SeasonTorrent download, TorrentStatus torrent, IReadOnlyList<TorrentFile> files, CancellationToken ct)
    {
        // What it has or downloads already stays: someone else may have added the torrent.
        var holders = HoldersOf(request, torrent.Hash);
        var wanted = NeededFiles(holders, files);
        wanted.UnionWith(files.Where(f => f.IsWanted && f.Progress > 0).Select(f => f.Name));
        var priorities = PrioritiesOf(wanted, files);
        PutInOrder(priorities, holders.Where(h => h.Request.Season == request.Season).SelectMany(h => VideosOf(h.Download, request.Season, files)));
        // One that was added stopped is listed as being checked for the first second or two.
        var isRunning = torrent.State is not (TorrentState.Stopped or TorrentState.Checking);
        if (!wanted.SetEquals(WantedNow(files)) || (!isRunning && download is SeasonRelease))
            await qBittorrent.SetWantedFilesAsync(torrent.Hash, priorities, ct);
        else
            await qBittorrent.SetPrioritiesAsync(torrent.Hash, priorities, ct);
        if (torrent.State == TorrentState.Complete && files.Any(f => f.Progress < 1 && wanted.Contains(f.Name)) && settings.Get().AddsUnreachablePeer)
            await WakeSeedsAsync(torrent.Hash, ct);
    }

    private async Task WakeSeedsAsync(string hash, CancellationToken ct)
    {
        try
        {
            await qBittorrent.AddUnreachablePeerAsync(hash, ct);
        }
        catch (Exception e) when (ServiceFailure.Is(e, ct))
        {
            logger.LogWarning("Torrent {Hash} got no unreachable peer, so it may wait for its seeds: {Reason}", hash, e.Message);
        }
    }

    private async Task<string> AddAsync(SeasonRelease download, CancellationToken ct)
    {
        var file = await site.UseAsync(s => s.DownloadTorrentAsync(download.TorrentId, ct));
        // In order, the episodes of a pack come one by one.
        var inOrder = download.IsPack || settings.Get().WatchablePercent is not null;
        return await qBittorrent.AddStoppedAsync(file, config.DownloadsPath, inOrder, ct);
    }

    /// <summary>The episodes of a season that a download can bring.</summary>
    private IReadOnlyList<int> EpisodesOf(SeasonTorrent download, int season, IReadOnlyList<TorrentFile> files)
    {
        try
        {
            return VideosOf(download, season, files).SelectMany(v => v.Episodes).Distinct().ToList();
        }
        catch (ImportException e) when (!download.IsChosen)
        {
            logger.LogWarning("'{Name}' cannot be used: {Reason}", download.Name, e.Message);
            return [];
        }
    }

    /// <exception cref="ImportException"/>
    public static IReadOnlyList<EpisodeVideo> VideosOf(SeasonTorrent download, int season, IReadOnlyList<TorrentFile> files) => download is SeasonFiles chosen
        ? EpisodeContent.ReadChosen(files, season, chosen.Files)
        : EpisodeContent.Read(files, download.Name).Where(v => v.Season == season).ToList();

    /// <summary>A torrent that Hopparr has downloaded for some season of the series and that has all of these episodes, too.</summary>
    /// <param name="worstTier">For a pack that is to replace single episodes; null for any torrent.</param>
    public async Task<SeasonRelease?> FindOwnAsync(SeasonRequest request, IReadOnlyCollection<int> episodes, int? worstTier, CancellationToken ct)
    {
        var known = RequestsOfSeries(request)
            .SelectMany(r => r.Downloads.OfType<SeasonRelease>())
            .Where(d => d.Stage == DownloadStage.Started && !request.RejectedTorrents.Contains(d.TorrentId))
            .Where(d => worstTier is null || (d.IsPack && d.LanguageTier <= worstTier))
            .DistinctBy(d => d.Hash)
            .ToList();
        foreach (var torrent in await qBittorrent.GetAsync(known.Select(d => d.Hash).OfType<string>().ToList(), ct))
        {
            if (torrent.State is TorrentState.Error or TorrentState.MissingFiles) continue;
            var download = known.Single(d => d.Hash == torrent.Hash);
            if (episodes.Except(EpisodesOf(download, request.Season, await qBittorrent.GetFilesAsync(torrent, ct))).Any()) continue;
            return new SeasonRelease(download.TorrentId, download.Name, download.IsPack, episodes.ToList())
            {
                Hash = download.Hash, LanguageTier = download.LanguageTier,
            };
        }
        return null;
    }

    /// <summary>
    /// For a torrent that a request does not need any more, or not all of it: removes it, or has it download only what is still
    /// needed.
    /// </summary>
    /// <param name="request">As it is afterwards.</param>
    /// <param name="download">As it was.</param>
    /// <param name="deleteFiles">See <see cref="StopDownload"/>.</param>
    public async Task ReduceAsync(SeasonRequest request, SeasonTorrent download, bool deleteFiles, CancellationToken ct)
    {
        if (download.Hash is not { } hash || await GetAsync(hash, ct) is not { } torrent) return;
        var holders = HoldersOf(request, hash);
        var linked = (await GetLinkedFilesAsync(torrent, ct)).Except(download.Links.Where(l => !l.IsComplete).Select(l => l.Target)).ToHashSet();
        if (holders.Count == 0 && linked.Count == 0)
        {
            await qBittorrent.RemoveAsync(hash, deleteFiles, ct);
            return;
        }

        if (download is SeasonFiles) return; // Its other files are not Hopparr's business.
        var files = await qBittorrent.GetFilesAsync(torrent, ct);
        var wanted = NeededFiles(holders, files);
        wanted.UnionWith(files.Where(f => linked.Contains(f.Path)).Select(f => f.Name));
        if (wanted.Count > 0 && !wanted.SetEquals(WantedNow(files))) await qBittorrent.SetWantedFilesAsync(hash, PrioritiesOf(wanted, files), ct);
    }

    /// <summary>Whether a replaced download is settled: its torrent is deleted, or something else needs it.</summary>
    /// <param name="torrent">Null when qBittorrent does not have it.</param>
    public async Task<bool> TryCleanUpAsync(SeasonRequest request, SeasonTorrent download, TorrentStatus? torrent, CancellationToken ct)
    {
        if (torrent is null || HoldersOf(request, torrent.Hash).Count > 0) return true;
        if (torrent.SeedingTime < rules.RequiredSeedTime(torrent.DownloadedBytes, torrent.Ratio) && !await qBittorrent.IsUnregisteredAsync(torrent.Hash, ct))
            return false;
        if (!folders.Series.HasContent) return false;
        if ((await GetLinkedFilesAsync(torrent, ct)).Count > 0) return true;

        logger.LogInformation("'{Name}' has been replaced and is deleted", download.Name);
        await qBittorrent.RemoveAsync(torrent.Hash, deleteFiles: true, ct);
        return true;
    }

    private async Task<TorrentStatus?> GetAsync(string hash, CancellationToken ct) => (await qBittorrent.GetAsync([hash], ct)).SingleOrDefault();

    /// <summary>All requests of the series, with this one as it is now and not as it is saved.</summary>
    private IEnumerable<SeasonRequest> RequestsOfSeries(SeasonRequest request) =>
        store.GetBySeries(request.Series.TvdbId).Where(r => r.Id != request.Id).Append(request);

    /// <summary>Who needs a torrent. Finished requests do, too, because the library links to it.</summary>
    private List<Holder> HoldersOf(SeasonRequest request, string hash) => RequestsOfSeries(request)
        .SelectMany(r => r.Downloads, (r, download) => new Holder(r, download))
        .Where(h => h.Download.Hash == hash && h.Download.Stage != DownloadStage.Replaced)
        .ToList();

    /// <summary>The videos of a torrent that either library links to.</summary>
    private async Task<IReadOnlySet<string>> GetLinkedFilesAsync(TorrentStatus torrent, CancellationToken ct)
    {
        var paths = await qBittorrent.GetPathsAsync(torrent, ct);
        return folders.All.SelectMany(f => f.LinksTo(paths)).Select(link => LibraryFolder.TargetOf(link)!).Where(t => !Subtitle.IsSubtitle(t)).ToHashSet();
    }

    private static IEnumerable<string> WantedNow(IEnumerable<TorrentFile> files) => files.Where(f => f.IsWanted).Select(f => f.Name);

    /// <summary>The files to download with the priorities that they have, because an admin may have changed those.</summary>
    private static Dictionary<string, FilePriority> PrioritiesOf(HashSet<string> wanted, IReadOnlyList<TorrentFile> files) =>
        files.Where(f => wanted.Contains(f.Name)).ToDictionary(f => f.Name, f => f.IsWanted ? f.Priority : FilePriority.Normal);

    /// <summary>Has the first video of a season come first, and then the second one.</summary>
    /// <param name="wanted">All files that the torrent downloads.</param>
    private static void PutInOrder(Dictionary<string, FilePriority> wanted, IEnumerable<EpisodeVideo> season)
    {
        // The pieces of a file with the maximum priority come in any order, but a single video can be watched while it downloads.
        if (wanted.Keys.Count(f => TorrentContent.IsVideo(f) && !TorrentContent.IsExtra(f)) == 1) return;
        var videos = season.Select(v => (v.Video.Name, First: v.Episodes[0])).Where(v => wanted.ContainsKey(v.Name)).OrderBy(v => v.First).Select(v => v.Name);
        foreach (var (index, name) in videos.Distinct().Index())
            wanted[name] = index switch { 0 => FilePriority.Maximum, 1 => FilePriority.High, _ => FilePriority.Normal };
    }

    /// <summary>
    /// The names of the files that all these requests need together. That is everything as soon as every season in the torrent is
    /// requested, because trackers only take a complete torrent for finished. Of a request that was stopped or has failed, only what
    /// it has brought counts.
    /// </summary>
    private static HashSet<string> NeededFiles(List<Holder> holders, IReadOnlyList<TorrentFile> files)
    {
        var chosen = holders.Select(h => h.Download).OfType<SeasonFiles>().SelectMany(d => d.Files).Select(f => f.Path).ToHashSet();
        var named = holders.Where(h => h.Download is SeasonRelease).ToList();
        if (named.Count == 0) return chosen;

        var running = named.Where(h => !h.Request.IsHalted).ToList();
        var seasons = running.Select(h => h.Request.Season).ToHashSet();
        var name = named[0].Download.Name;
        if (running.Exists(h => !h.Download.IsPack) || EpisodeContent.Read(files, name).All(v => seasons.Contains(v.Season)))
            return files.Select(f => f.Name).ToHashSet();

        chosen.UnionWith(EpisodeContent.WantedFiles(files, name, video =>
            seasons.Contains(video.Season)
            || named.Exists(h => h.Request.Season == video.Season && h.Download.Episodes.Intersect(video.Episodes).Any())));
        return chosen;
    }
}
