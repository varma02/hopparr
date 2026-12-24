using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Requests;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Shows;

/// <param name="Request">See <see cref="SeasonView"/>, like <paramref name="State"/>.</param>
public sealed record SeasonOverview(SeasonProgress Progress, SeasonState State, SeasonRequest? Request);

/// <param name="InLibrary">See <see cref="SeriesReleaseView"/>.</param>
public sealed record FoundSeriesRelease(SeriesCandidate Candidate, int InLibrary, bool IsDownloading);

/// <summary>What users and admins can do with series: search, request seasons, approve, deny, pick a release and control downloads.</summary>
/// <remarks>What cannot be done is thrown as <see cref="RequestRefusedException"/> or <see cref="ApiException"/>.</remarks>
public sealed class SeasonService(
    TvdbClient tvdb,
    JellyfinClient jellyfin,
    SeasonStore store,
    SettingsStore settings,
    SeriesReleaseSearch search,
    SeriesLibrary library,
    QBittorrentClient qBittorrent,
    SeasonDownloads downloads,
    SeasonWorkflow workflow,
    IHostApplicationLifetime lifetime,
    TimeProvider clock)
{
    /// <summary>How long an answer waits for the search. The search itself goes on after that.</summary>
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(5);

    private const int MaxReasonLength = 500;

    /// <summary>Series that have started, without those that nothing is left to request of.</summary>
    /// <param name="query">A title, or an IMDb ID or address.</param>
    /// <returns>Also whether some of its episodes are in the library.</returns>
    public async Task<IReadOnlyList<(SeriesHit Hit, bool IsInLibrary)>> SearchAsync(string query, Language language, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        // Only of the few that Jellyfin has, all episodes have to be looked at.
        var found = await Task.WhenAll((await FindSeriesAsync(query, language, ct)).Where(f => f.Hit.FirstAired <= today).Select(async f =>
        {
            var isComplete = f.IsInLibrary && (await GetSeriesAsync(f.Hit.TvdbId, ct)).Seasons
                .All(s => s.State is SeasonState.InLibrary or SeasonState.NotAired);
            return (Found: f, isComplete);
        }));
        return found.Where(f => !f.isComplete).Select(f => f.Found).ToList();
    }

    /// <summary>For admins: every series that TVDB finds, whatever there is to request of it.</summary>
    /// <inheritdoc cref="SearchAsync"/>
    public async Task<IReadOnlyList<(SeriesHit Hit, bool IsInLibrary)>> FindSeriesAsync(string query, Language language, CancellationToken ct)
    {
        var known = jellyfin.GetSeriesAsync(ct);
        var hits = await FindAsync(query, language, ct);
        var inLibrary = await known;
        return hits.Select(hit => (hit, inLibrary.ItemsOf(hit.TvdbId, hit.ImdbId).Count > 0)).ToList();
    }

    private async Task<IReadOnlyList<SeriesHit>> FindAsync(string query, Language language, CancellationToken ct)
    {
        if (ImdbId.In(query) is not { } imdbId) return await tvdb.SearchAsync(query, language, ct);
        var found = await tvdb.FindAsync(imdbId, ct) is { } tvdbId ? await tvdb.GetSeriesAsync(tvdbId, ct) : null;
        return found is null ? [] : [found.ShowIn(language)];
    }

    /// <summary>One series and its seasons, as things are now. It does not contact the site.</summary>
    public async Task<(SeriesDetails Details, IReadOnlyList<SeasonOverview> Seasons)> GetSeriesAsync(int tvdbId, CancellationToken ct)
    {
        var details = await GetDetailsAsync(tvdbId, ct);
        var episodes = await library.GetEpisodesAsync(details.Series, ct);
        var latest = store.GetBySeries(tvdbId).GroupBy(r => r.Season).ToDictionary(r => r.Key, r => r.Last());
        var (now, denialDays) = (clock.GetUtcNow(), settings.Get().DenialDays);
        return (details, details.Seasons.Select(season =>
        {
            var request = latest.GetValueOrDefault(season.Key);
            var progress = new SeasonProgress(details, season.Key, request, episodes, now);
            var state = request is { IsActive: true } ? SeasonState.Requested
                : progress.Aired.Count == 0 ? SeasonState.NotAired
                : progress.IsComplete ? SeasonState.InLibrary
                : request?.BlockAt(now, denialDays) is not null ? SeasonState.Denied
                : SeasonState.Requestable;
            return new SeasonOverview(progress, state, request);
        }).ToList());
    }

    private async Task<SeriesDetails> GetDetailsAsync(int tvdbId, CancellationToken ct) =>
        await tvdb.GetSeriesAsync(tvdbId, ct) ?? throw new ApiException(ErrorCode.SeriesNotFound);

    /// <summary>What admins see: see <see cref="AdminSeasonRequests"/>.</summary>
    public (IReadOnlyList<SeasonRequest> Requests, bool HasMore) GetNewest(int finished) => store.GetNewest(
        settings.Get().DenialDays is { } days ? clock.GetUtcNow().AddDays(-days) : DateTimeOffset.UnixEpoch, finished);

    /// <summary>Requests all of these seasons or none. Joins the active requests that some of them have.</summary>
    public async Task<IReadOnlyList<SeasonRequest>> CreateAsync(int tvdbId, IReadOnlyList<int> seasons, Caller caller, CancellationToken ct)
    {
        var answerTime = Task.Delay(AnswerWithin, clock, ct);
        if (seasons.Count == 0) throw new ApiException(ErrorCode.InvalidInput);
        var limit = LimitFor(caller);
        var (details, overviews) = await GetSeriesAsync(tvdbId, ct);
        var wanted = seasons.Distinct().Order()
            .Select(number => overviews.SingleOrDefault(o => o.Progress.Season == number) ?? throw new ApiException(ErrorCode.InvalidInput))
            .ToList();
        foreach (var season in wanted)
        {
            if (RefusalOf(season.State) is { } reason) throw new RequestRefusedException(reason);
        }

        var requester = await RequesterAsync(caller, ct);
        var requests = store.CreateOrJoin(wanted.ConvertAll(s => NewRequest(details, s.Progress.Season, requester)), limit);
        return await StartAsync(requests, answerTime);
    }

    private static RefusalReason? RefusalOf(SeasonState state) => state switch
    {
        SeasonState.NotAired => RefusalReason.NotReleased,
        SeasonState.InLibrary => RefusalReason.AlreadyInLibrary,
        SeasonState.Denied => RefusalReason.Denied,
        _ => null,
    };

    public async Task<SeasonRequest> ApproveAsync(Guid id, CancellationToken ct)
    {
        var request = Get(id);
        if (request.Status is not (RequestStatus.WaitingForApproval or RequestStatus.Stopped or RequestStatus.Failed))
            throw new ApiException(ErrorCode.WrongStatus);
        Save(request.Start(clock.GetUtcNow()));
        return (await StartAsync([request], Task.Delay(AnswerWithin, clock, ct)))[0];
    }

    /// <param name="reason">For the requesters; may be empty.</param>
    public SeasonRequest Deny(Guid id, string? reason)
    {
        if (reason?.Length > MaxReasonLength) throw new ApiException(ErrorCode.InvalidInput);
        var request = Get(id);
        if (request.Status is not (RequestStatus.WaitingForApproval or RequestStatus.NotFound or RequestStatus.Stopped or RequestStatus.Failed))
            throw new ApiException(ErrorCode.WrongStatus);
        Save(request with
        {
            Status = RequestStatus.Denied, NextStepAt = null, NextSearchAt = null, Failure = null, ImportFailure = null, FailureDetail = null,
            DenialReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            DeniedAt = clock.GetUtcNow(),
        });
        return Get(id);
    }

    /// <summary>Lets the season be requested again, although this request was denied.</summary>
    public SeasonRequest Allow(Guid id)
    {
        var request = Get(id);
        if (request.Status != RequestStatus.Denied) throw new ApiException(ErrorCode.WrongStatus);
        Save(request with { DeniedAt = null });
        return Get(id);
    }

    public async Task<SeasonRequest> SetPausedAsync(Guid id, bool isPaused, CancellationToken ct)
    {
        var request = Get(id);
        if (request.IsHalted || !request.Downloads.Any(d => d.IsDownloading && d.Hash is not null)) throw new ApiException(ErrorCode.WrongStatus);
        await downloads.SetPausedAsync(request, isPaused, ct);
        return request;
    }

    /// <summary>Ends the downloads, even if the admin does not wait for the answer.</summary>
    /// <param name="deleteFiles">See <see cref="StopDownload"/>.</param>
    public async Task<SeasonRequest> StopAsync(Guid id, bool deleteFiles)
    {
        await workflow.StopAsync(Get(id), deleteFiles, lifetime.ApplicationStopping);
        return Get(id);
    }

    /// <summary>The admin's own search, whether or not the season is requested or in the library.</summary>
    /// <param name="text">Searched for instead of the series; null for the series.</param>
    public async Task<IReadOnlyList<FoundSeriesRelease>> SearchReleasesAsync(int tvdbId, int season, string? text, CancellationToken ct)
    {
        var details = await GetDetailsAsync(tvdbId, ct);
        RequireSeason(details, season);
        var episodes = library.GetEpisodesAsync(details.Series, ct);
        var now = clock.GetUtcNow();
        var need = new SeasonNeed(season, new HashSet<int>(), details.IsOver(season, now), details.EpisodeCounts(now));
        var candidates = await search.FindAllAsync(details.Series, need, text, ct);

        var files = (await episodes)
            .Where(e => e.Season == season)
            .Select(e => (e.Numbers, File: LibraryFolder.TargetOf(e.File.Path) ?? e.File.Path))
            .ToList();
        var used = store.GetBySeries(tvdbId).SelectMany(r => r.Downloads, (r, d) => (Request: r, Download: d)).ToLookup(u => u.Download.TorrentId);
        return candidates.Select(candidate =>
        {
            var torrent = candidate.Release.Torrent;
            var targets = used[torrent.Id].SelectMany(u => u.Download.Links).Select(l => l.Target).ToHashSet();
            return new FoundSeriesRelease(
                candidate,
                files.Where(f => targets.Contains(f.File) || LibraryFolder.IsNamedAfter(f.File, torrent.Name)).SelectMany(f => f.Numbers).Distinct().Count(),
                used[torrent.Id].Any(u => u.Request.Season == season && !u.Request.IsHalted && u.Download.IsDownloading));
        }).ToList();
    }

    /// <summary>Downloads what a release that the admin picked has of the season, whether or not the profile accepts it.</summary>
    public Task<SeasonRequest> DownloadAsync(int tvdbId, DownloadSeriesRelease release, Caller admin, CancellationToken ct)
    {
        // A name that tells nothing can stand for many episodes.
        var isPack = SeriesReleaseName.Parse(release.Name).Coverage is not { IsPack: false };
        return AssignAsync(tvdbId, release.Season, new SeasonTorrent(release.TorrentId, release.Name, isPack, []) { IsChosen = true }, admin, ct);
    }

    /// <summary>The videos of any torrent in qBittorrent with what their names tell.</summary>
    public async Task<IReadOnlyList<DownloadedEpisode>> GetVideosAsync(string hash, CancellationToken ct)
    {
        var torrent = await GetTorrentAsync(hash, ct);
        return EpisodeContent.ListVideos(await qBittorrent.GetFilesAsync(torrent, ct), torrent.Name);
    }

    /// <summary>Brings files of a torrent into the library as these episodes, each once it is complete.</summary>
    public async Task<SeasonRequest> ImportAsync(int tvdbId, ImportEpisodes import, Caller admin, CancellationToken ct)
    {
        var torrent = await GetTorrentAsync(import.Hash, ct);
        var videos = TorrentContent.VideosIn(await qBittorrent.GetFilesAsync(torrent, ct)).Select(f => f.Name).ToHashSet();
        var episodes = import.Files.Select(f => f.Episode).ToList();
        if (episodes.Count == 0 || episodes.Exists(e => e < 1) || episodes.Distinct().Count() < episodes.Count || !import.Files.All(f => videos.Contains(f.Path)))
            throw new ApiException(ErrorCode.InvalidInput);

        return await AssignAsync(tvdbId, import.Season, new SeasonTorrent(null, torrent.Name, IsPack: false, episodes)
        {
            Hash = torrent.Hash, Files = import.Files, IsChosen = true,
        }, admin, ct);
    }

    private async Task<TorrentStatus> GetTorrentAsync(string hash, CancellationToken ct) =>
        (await qBittorrent.GetAllAsync(ct)).SingleOrDefault(t => t.Hash == hash) ?? throw new ApiException(ErrorCode.InvalidInput);

    /// <summary>A new request is saved together with its download, so that no search can start for it before.</summary>
    private async Task<SeasonRequest> AssignAsync(int tvdbId, int season, SeasonTorrent download, Caller admin, CancellationToken ct)
    {
        var details = await GetDetailsAsync(tvdbId, ct);
        RequireSeason(details, season);
        var request = store.Assign(NewRequest(details, season, await RequesterAsync(admin, ct)), download);
        return (await StartAsync([request], Task.Delay(AnswerWithin, clock, ct)))[0];
    }

    private static void RequireSeason(SeriesDetails details, int season)
    {
        if (details.Episodes.All(e => e.Season != season)) throw new ApiException(ErrorCode.InvalidInput);
    }

    private SeasonRequest Get(Guid id) => store.Find(id) ?? throw new ApiException(ErrorCode.RequestNotFound);

    private void Save(SeasonRequest request)
    {
        if (!store.TrySave(request)) throw new ApiException(ErrorCode.WrongStatus);
    }

    private async Task<Requester> RequesterAsync(Caller caller, CancellationToken ct) =>
        new(caller.UserId, await jellyfin.GetUserNameAsync(caller.UserId, ct));

    private SeasonRequest NewRequest(SeriesDetails details, int season, Requester requester)
    {
        var now = clock.GetUtcNow();
        return new SeasonRequest(Guid.NewGuid(), details.Series, season, [requester], now, RequestStatus.Searching) { NextStepAt = now };
    }

    /// <returns>Null when the user may request any number of seasons.</returns>
    private RequestLimit? LimitFor(Caller caller)
    {
        if (caller.IsAdmin) return null;
        var limits = settings.GetLimits().Series;
        var own = limits.Users.SingleOrDefault(l => l.UserId == caller.UserId);
        return own?.Mode switch
        {
            UserLimitMode.Blocked => throw new RequestRefusedException(RefusalReason.UserBlocked),
            UserLimitMode.Unlimited => null,
            UserLimitMode.Custom => own.Limit,
            _ => limits.Global,
        };
    }

    /// <summary>Starts the work on requests of one series in the background and returns what it reached by the time of the answer.</summary>
    private async Task<IReadOnlyList<SeasonRequest>> StartAsync(IReadOnlyList<SeasonRequest> requests, Task answerTime)
    {
        await Task.WhenAny(workflow.RunAsync(requests, lifetime.ApplicationStopping), answerTime);
        return requests.Select(r => Get(r.Id)).ToList();
    }
}
