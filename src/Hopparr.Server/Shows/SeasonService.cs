using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Requests;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Shows;

/// <param name="Request">See <see cref="SeasonView"/>, like <paramref name="State"/>.</param>
public sealed record SeasonOverview(SeasonFacts Facts, SeasonState State, SeasonRequest? Request);

/// <param name="InLibrary">See <see cref="SeriesReleaseView"/>.</param>
public sealed record FoundSeriesRelease(SeriesCandidate Candidate, int InLibrary, bool IsDownloading);

/// <summary>What users and admins can do with series: search, request seasons, pick a release, and what <see cref="RequestLifecycle{TRequest}"/> has.</summary>
/// <remarks>What cannot be done is thrown as <see cref="RequestRefusedException"/> or <see cref="ApiException"/>.</remarks>
public sealed class SeasonService(
    TvdbClient tvdb,
    TmdbClient tmdb,
    JellyfinClient jellyfin,
    SeasonStore store,
    SettingsStore settings,
    SeriesReleaseSearch search,
    EpisodeOrders orders,
    SeriesLibrary library,
    QBittorrentClient qBittorrent,
    SeasonWorkflow workflow,
    IHostApplicationLifetime lifetime,
    TimeProvider clock) : RequestLifecycle<SeasonRequest>(store, settings, jellyfin, qBittorrent, lifetime, clock)
{
    private readonly SeasonStore store = store;

    protected override KindLimits LimitsIn(RequestLimits limits) => limits.Series;

    protected override Task RunAsync(SeasonRequest request, CancellationToken ct) => workflow.RunAsync(request, ct);

    protected override Task StopAsync(SeasonRequest request, bool deleteFiles, CancellationToken ct) => workflow.StopAsync(request, deleteFiles, ct);

    /// <summary>Series that have started, without those that nothing is left to request of.</summary>
    /// <param name="query">A title, or an IMDb ID or address.</param>
    /// <returns>Also whether some of its episodes are in the library.</returns>
    public async Task<IReadOnlyList<(SeriesHit Hit, bool IsInLibrary)>> SearchAsync(string query, Language language, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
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
    public Task<IReadOnlyList<(SeriesHit Hit, bool IsInLibrary)>> FindSeriesAsync(string query, Language language, CancellationToken ct) =>
        CompareWithLibraryAsync(FindAsync(query, language, ct), ct);

    /// <summary>Of the series trending this week, those that have started or are in the library, also complete ones.</summary>
    /// <returns>Also whether some of its episodes are in the library.</returns>
    public async Task<IReadOnlyList<(SeriesHit Hit, bool IsInLibrary)>> GetTrendingAsync(Language language, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        return (await CompareWithLibraryAsync(tmdb.GetTrendingSeriesAsync(language, ct), ct))
            .Where(s => s.IsInLibrary || s.Hit.FirstAired <= today)
            .ToList();
    }

    private async Task<IReadOnlyList<(SeriesHit Hit, bool IsInLibrary)>> CompareWithLibraryAsync(Task<IReadOnlyList<SeriesHit>> asking, CancellationToken ct)
    {
        var known = Jellyfin.GetSeriesAsync(ct);
        var hits = await asking;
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
        var (now, denialDays) = (Now, DenialDays);
        return (details, details.Seasons.Select(season =>
        {
            var request = latest.GetValueOrDefault(season.Key);
            var facts = new SeasonFacts(details, season.Key, episodes, request?.Unfinished ?? [], now);
            var state = request is { IsActive: true } ? SeasonState.Requested
                : facts.Aired.Count == 0 ? SeasonState.NotAired
                : facts.IsComplete ? SeasonState.InLibrary
                : request?.BlockAt(now, denialDays) is not null ? SeasonState.Denied
                : SeasonState.Requestable;
            return new SeasonOverview(facts, state, request);
        }).ToList());
    }

    private async Task<SeriesDetails> GetDetailsAsync(int tvdbId, CancellationToken ct) =>
        await tvdb.GetSeriesAsync(tvdbId, ct) ?? throw new ApiException(ErrorCode.SeriesNotFound);

    /// <summary>Requests all of these seasons or none. Joins the active requests that some of them have.</summary>
    public async Task<IReadOnlyList<SeasonRequest>> CreateAsync(int tvdbId, IReadOnlyList<int> seasons, Caller caller, CancellationToken ct)
    {
        var answerTime = AnswerTime(ct);
        if (seasons.Count == 0) throw new ApiException(ErrorCode.InvalidInput);
        var limit = LimitFor(caller);
        var (details, overviews) = await GetSeriesAsync(tvdbId, ct);
        var wanted = seasons.Distinct().Order()
            .Select(number => overviews.SingleOrDefault(o => o.Facts.Season == number) ?? throw new ApiException(ErrorCode.InvalidInput))
            .ToList();
        foreach (var season in wanted)
        {
            if (RefusalOf(season.State) is { } reason) throw new RequestRefusedException(reason);
        }

        var requester = await RequesterAsync(caller, ct);
        var requests = store.CreateOrJoin(wanted.ConvertAll(s => NewRequest(details, s.Facts.Season, requester)), limit);
        return await StartAsync(requests, answerTime);
    }

    private static RefusalReason? RefusalOf(SeasonState state) => state switch
    {
        SeasonState.NotAired => RefusalReason.NotReleased,
        SeasonState.InLibrary => RefusalReason.AlreadyInLibrary,
        SeasonState.Denied => RefusalReason.Denied,
        _ => null,
    };

    /// <summary>The admin's own search, whether or not the season is requested or in the library.</summary>
    /// <param name="text">Searched for instead of the series; null for the series.</param>
    public async Task<IReadOnlyList<FoundSeriesRelease>> SearchReleasesAsync(int tvdbId, int season, string? text, CancellationToken ct)
    {
        var details = await GetDetailsAsync(tvdbId, ct);
        RequireSeason(details, season);
        var episodes = library.GetEpisodesAsync(details.Series, ct);
        var now = Now;
        var need = new SeasonNeed(season, new HashSet<int>(), details.IsOver(season, now), details.EpisodeCounts(now));
        var candidates = await search.FindAllAsync(details, need, text, ct);

        var files = (await episodes)
            .Where(e => e.Season == season)
            .Select(e => (e.Numbers, File: LibraryFolder.TargetOf(e.File.Path) ?? e.File.Path))
            .ToList();
        var used = store.GetBySeries(tvdbId).SelectMany(r => r.Downloads.OfType<SeasonRelease>(), (r, d) => (Request: r, Download: d)).ToLookup(u => u.Download.TorrentId);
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
    public async Task<SeasonRequest> DownloadAsync(int tvdbId, DownloadSeriesRelease release, Caller admin, CancellationToken ct)
    {
        // A name that tells nothing can stand for many episodes.
        var isPack = SeriesReleaseName.Parse(release.Name).Coverage is not { IsPack: false };
        var order = await OrderOfAsync(await GetDetailsAsync(tvdbId, ct), ct);
        return await AssignAsync(tvdbId, release.Season, new SeasonRelease(release.TorrentId, release.Name, isPack, []) { IsChosen = true, Order = order }, admin, ct);
    }

    /// <summary>The order in which the site numbers the episodes, as far as that is known: nothing here has to wait until the site answers.</summary>
    private async Task<EpisodeOrder?> OrderOfAsync(SeriesDetails details, CancellationToken ct)
    {
        await TryLookOnceAsync(details, ct);
        return await orders.GetAsync(details, ct);
    }

    private async Task TryLookOnceAsync(SeriesDetails details, CancellationToken ct)
    {
        try
        {
            await search.LookOnceAsync(details, ct);
        }
        catch (Exception e) when (e is SiteLoginRequiredException or SiteLayoutException || ServiceFailure.Is(e, ct))
        {
            // The next search looks again.
        }
    }

    /// <summary>See <see cref="EpisodeOrderSetting"/>.</summary>
    public async Task<EpisodeOrderSetting> GetEpisodeOrderAsync(int tvdbId, CancellationToken ct)
    {
        var details = await GetDetailsAsync(tvdbId, ct);
        if ((await tvdb.GetOrdersAsync(details, ct)).Count > 0) await TryLookOnceAsync(details, ct);
        return await orders.ShowAsync(details, ct);
    }

    /// <summary>For everything that is searched or picked from now on. What has been downloaded or is on its way stays as it is.</summary>
    public async Task<EpisodeOrderSetting> ChooseEpisodeOrderAsync(int tvdbId, string? type, CancellationToken ct)
    {
        await orders.ChooseAsync(await GetDetailsAsync(tvdbId, ct), type, ct);
        await workflow.SearchAgainAsync(tvdbId, ct);
        return await GetEpisodeOrderAsync(tvdbId, ct);
    }

    /// <inheritdoc cref="SeasonWorkflow.DownloadMissingAsync"/>
    /// <param name="admin">Who the request is for.</param>
    public async Task<(SeasonRequest? Request, bool IsAll)> DownloadMissingAsync(int tvdbId, int season, IReadOnlySet<int>? only, Requester admin, CancellationToken ct) =>
        await workflow.DownloadMissingAsync(NewRequest(await GetDetailsAsync(tvdbId, ct), season, admin), only, ct);

    /// <summary>The videos of any torrent in qBittorrent with what their names tell.</summary>
    /// <param name="tvdbId">The series that they are meant for; null when that is not known.</param>
    public async Task<IReadOnlyList<DownloadedEpisode>> GetVideosAsync(string hash, int? tvdbId, CancellationToken ct)
    {
        var torrent = await GetTorrentAsync(hash, ct);
        var order = tvdbId is null ? null : await OrderOfAsync(await GetDetailsAsync(tvdbId.Value, ct), ct);
        return EpisodeContent.ListVideos(await QBittorrent.GetFilesAsync(torrent, ct), torrent.Name, order);
    }

    /// <summary>Brings files of a torrent into the library as these episodes, each once it is complete.</summary>
    public async Task<SeasonRequest> ImportAsync(int tvdbId, ImportEpisodes import, Caller admin, CancellationToken ct)
    {
        var torrent = await GetTorrentAsync(import.Hash, ct);
        var videos = TorrentContent.VideosIn(await QBittorrent.GetFilesAsync(torrent, ct)).Select(f => f.Name).ToHashSet();
        var episodes = import.Files.Select(f => f.Episode).ToList();
        if (episodes.Count == 0 || episodes.Exists(e => e < 1) || episodes.Distinct().Count() < episodes.Count || !import.Files.All(f => videos.Contains(f.Path)))
            throw new ApiException(ErrorCode.InvalidInput);

        return await AssignAsync(tvdbId, import.Season, new SeasonFiles(torrent.Hash, torrent.Name, episodes, import.Files), admin, ct);
    }

    /// <summary>A new request is saved together with its download, so that no search can start for it before.</summary>
    private async Task<SeasonRequest> AssignAsync(int tvdbId, int season, SeasonTorrent download, Caller admin, CancellationToken ct)
    {
        var details = await GetDetailsAsync(tvdbId, ct);
        RequireSeason(details, season);
        var request = store.Assign(NewRequest(details, season, await RequesterAsync(admin, ct)), download);
        return await StartAsync(request, ct);
    }

    private static void RequireSeason(SeriesDetails details, int season)
    {
        if (details.Episodes.All(e => e.Season != season)) throw new ApiException(ErrorCode.InvalidInput);
    }

    private SeasonRequest NewRequest(SeriesDetails details, int season, Requester requester)
    {
        var now = Now;
        return new SeasonRequest(Guid.NewGuid(), details.Series, season, [requester], now, RequestStatus.Searching, now);
    }
}
