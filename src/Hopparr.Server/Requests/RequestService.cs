using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Requests;

/// <param name="Copy">See <see cref="ReleaseView"/>, like <paramref name="IsDownloading"/>.</param>
public sealed record FoundRelease(Candidate Candidate, LibraryCopy? Copy, bool IsDownloading);

/// <summary>What users and admins can do: search, request, approve, deny, pick a release and control its download.</summary>
/// <remarks>What cannot be done is thrown as <see cref="RequestRefusedException"/> or <see cref="ApiException"/>.</remarks>
public sealed class RequestService(
    TmdbClient tmdb,
    JellyfinClient jellyfin,
    RequestStore requests,
    SettingsStore settings,
    ReleaseSearch search,
    LibraryService library,
    QBittorrentClient qBittorrent,
    RequestWorkflow workflow,
    IHostApplicationLifetime lifetime,
    TimeProvider clock)
{
    /// <summary>How long an answer waits for the search. The search itself goes on after that.</summary>
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(5);

    private const int MaxReasonLength = 500;

    /// <summary>Released movies that are not in the library.</summary>
    /// <param name="query">A title, or an IMDb ID or address, which finds a movie even if it is erotic.</param>
    public async Task<IReadOnlyList<(MovieHit Hit, Movie Movie)>> SearchMoviesAsync(string query, Language language, CancellationToken ct) =>
        (await FindMoviesAsync(query, language, ct))
            .Where(m => m.Details.IsReleased(Today) && !m.IsInLibrary && (!m.Details.IsErotic || ImdbId.In(query) is not null))
            .Select(m => (m.Hit, m.Details.Movie))
            .ToList();

    /// <summary>All movies that TMDB finds by a title, or by an IMDb ID or address, for an admin.</summary>
    public async Task<IReadOnlyList<(MovieHit Hit, MovieDetails Details, bool IsInLibrary)>> FindMoviesAsync(
        string query, Language language, CancellationToken ct)
    {
        var library = jellyfin.GetLibraryAsync(ct);
        var found = await AskTmdbAsync(query, language, ct);
        var known = await library;
        return found
            .Where(pair => pair.Details is not null)
            .Select(pair => (pair.Hit, pair.Details!, known.Contains(pair.Details!.Movie)))
            .ToList();
    }

    private async Task<IEnumerable<(MovieHit Hit, MovieDetails? Details)>> AskTmdbAsync(string query, Language language, CancellationToken ct)
    {
        if (ImdbId.In(query) is { } imdbId)
        {
            var found = await tmdb.FindAsync(imdbId, ct) is { } tmdbId ? await tmdb.GetMovieAsync(tmdbId, ct) : null;
            return found is null ? [] : [(found.ShowIn(language), found)];
        }
        var hits = await tmdb.SearchAsync(query, language, ct);
        return hits.Zip(await Task.WhenAll(hits.Select(hit => tmdb.GetMovieAsync(hit.TmdbId, ct))));
    }

    public async Task<MovieDetails> GetMovieAsync(int tmdbId, CancellationToken ct) =>
        await tmdb.GetMovieAsync(tmdbId, ct) ?? throw new ApiException(ErrorCode.MovieNotFound);

    /// <summary>What admins see: see <see cref="AdminRequests"/>.</summary>
    public (IReadOnlyList<MovieRequest> Requests, bool HasMore) GetNewest(int finished) => requests.GetNewest(
        settings.Get().DenialDays is { } days ? clock.GetUtcNow().AddDays(-days) : DateTimeOffset.UnixEpoch, finished);

    /// <summary>For each of these movies the request that a new one would join, or the denied one that forbids a new one.</summary>
    public IReadOnlyList<MovieRequest> GetCurrent(IReadOnlySet<int> tmdbIds)
    {
        var now = clock.GetUtcNow();
        var denialDays = settings.Get().DenialDays;
        return requests.GetLatest()
            .Where(r => tmdbIds.Contains(r.Movie.TmdbId) && (r.IsActive || r.BlockAt(now, denialDays) is not null))
            .ToList();
    }

    /// <summary>Joins the movie's active request if there is one.</summary>
    public async Task<MovieRequest> CreateAsync(int tmdbId, Caller caller, CancellationToken ct)
    {
        var answerTime = Task.Delay(AnswerWithin, clock, ct);
        var limit = LimitFor(caller);
        var details = await GetMovieAsync(tmdbId, ct);
        if (!details.IsReleased(Today)) throw new RequestRefusedException(RefusalReason.NotReleased);
        if ((await jellyfin.GetLibraryAsync(ct)).Contains(details.Movie)) throw new RequestRefusedException(RefusalReason.AlreadyInLibrary);
        if (GetCurrent(new HashSet<int> { tmdbId }) is [{ IsActive: false }]) throw new RequestRefusedException(RefusalReason.Denied);

        var request = requests.CreateOrJoin(await NewRequestAsync(details.Movie, caller, ct), limit);
        return await StartAsync(request.Id, answerTime);
    }

    public async Task<MovieRequest> ApproveAsync(Guid id, CancellationToken ct)
    {
        var request = Get(id);
        if (request.Status is not (RequestStatus.WaitingForApproval or RequestStatus.Stopped or RequestStatus.Failed))
            throw new ApiException(ErrorCode.WrongStatus);
        Save(request.Start(clock.GetUtcNow()));
        return await StartAsync(id, Task.Delay(AnswerWithin, clock, ct));
    }

    /// <param name="reason">For the requesters; may be empty.</param>
    public MovieRequest Deny(Guid id, string? reason)
    {
        if (reason?.Length > MaxReasonLength) throw new ApiException(ErrorCode.InvalidInput);
        var request = Get(id);
        if (request.Status is not (RequestStatus.WaitingForApproval or RequestStatus.NotFound or RequestStatus.Stopped or RequestStatus.Failed))
            throw new ApiException(ErrorCode.WrongStatus);
        Save(request with
        {
            Status = RequestStatus.Denied, NextStepAt = null, Failure = null, ImportFailure = null, FailureDetail = null,
            DenialReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            DeniedAt = request.IsExtra ? null : clock.GetUtcNow(), // The movie itself was not denied.
        });
        return Get(id);
    }

    /// <summary>Lets the movie be requested again, although this request was denied.</summary>
    public MovieRequest Allow(Guid id)
    {
        var request = Get(id);
        if (request.Status != RequestStatus.Denied) throw new ApiException(ErrorCode.WrongStatus);
        Save(request with { DeniedAt = null });
        return Get(id);
    }

    public async Task<MovieRequest> SetPausedAsync(Guid id, bool isPaused, CancellationToken ct)
    {
        var request = Get(id);
        if (request is not { Status: RequestStatus.Downloading, TorrentHash: { } hash }) throw new ApiException(ErrorCode.WrongStatus);
        await qBittorrent.SetPausedAsync(hash, isPaused, ct);
        return request;
    }

    /// <summary>Ends a download, even if the admin does not wait for the answer.</summary>
    /// <param name="deleteFiles">See <see cref="StopDownload"/>.</param>
    public async Task<MovieRequest> StopAsync(Guid id, bool deleteFiles)
    {
        await workflow.StopAsync(Get(id).Id, deleteFiles, lifetime.ApplicationStopping);
        return Get(id);
    }

    /// <summary>The admin's own search. It also works for movies that are not released, not requested or in the library.</summary>
    /// <param name="text">Searched for instead of the movie; null for the movie.</param>
    public async Task<IReadOnlyList<FoundRelease>> SearchReleasesAsync(int tmdbId, string? text, CancellationToken ct)
    {
        var movie = (await GetMovieAsync(tmdbId, ct)).Movie;
        var versions = library.GetVersionsAsync(movie, ct);
        var ranking = await search.FindAllAsync(movie, text, ct);

        // A broken link does not count: downloading the same release again repairs it.
        var copies = (await versions)
            .Where(v => v.Version.Kind is LibraryFileKind.Link or LibraryFileKind.RealFile)
            .Select(v => (File: LibraryFolder.TargetOf(v.Version.Path) ?? v.Version.Path, Copy: new LibraryCopy(v.ItemId, v.Version.VersionId)))
            .ToList();
        var all = requests.GetAll();
        var downloading = all.Where(r => r.Movie.TmdbId == tmdbId && r.IsRunning).Select(r => r.TorrentId).ToHashSet();
        var downloaded = all.Where(r => r is { VideoPath: not null, ContentPath: not null }).ToLookup(r => r.TorrentId, r => r.ContentPath!);
        return ranking.Accepted.Concat(ranking.Rejected).Select(candidate =>
        {
            var torrent = candidate.Torrent;
            var isDownloading = downloading.Contains(torrent.Id);
            var copy = copies.Find(c => downloaded[torrent.Id].Any(path => c.File == path || c.File.StartsWith(path + "/")) || IsNamedAfter(c.File, torrent.Name));
            return new FoundRelease(candidate, isDownloading ? null : copy.Copy, isDownloading);
        }).ToList();
    }

    /// <summary>For what Hopparr did not download itself: a torrent's folder or file is named after the release.</summary>
    internal static bool IsNamedAfter(string file, string release) =>
        file.Split('/').Append(Path.GetFileNameWithoutExtension(file)).Contains(release, StringComparer.OrdinalIgnoreCase);

    /// <summary>Downloads a release that the admin picked, whether or not the profile accepts it.</summary>
    public Task<MovieRequest> DownloadAsync(int tmdbId, DownloadRelease release, Caller admin, CancellationToken ct) =>
        AssignAsync(tmdbId, request => request.Download(release.TorrentId, release.Name, clock.GetUtcNow()), admin, ct);

    /// <summary>The videos of any torrent in qBittorrent, largest first.</summary>
    public async Task<IEnumerable<TorrentFile>> GetVideosAsync(string hash, CancellationToken ct) =>
        TorrentContent.VideosIn(await qBittorrent.GetFilesAsync(await GetTorrentAsync(hash, ct), ct));

    /// <summary>Brings a file into the library as this movie, once its torrent is complete.</summary>
    public async Task<MovieRequest> ImportAsync(int tmdbId, ImportVideo video, Caller admin, CancellationToken ct)
    {
        var torrent = await GetTorrentAsync(video.Hash, ct);
        if (TorrentContent.VideosIn(await qBittorrent.GetFilesAsync(torrent, ct)).All(f => f.Name != video.Path))
            throw new ApiException(ErrorCode.InvalidInput);

        var download = requests.GetActive().FirstOrDefault(r =>
            r.Movie.TmdbId == tmdbId && r.Status == RequestStatus.Downloading && r.TorrentHash == torrent.Hash);
        if (download is null)
            return await AssignAsync(tmdbId, request => request.Import(torrent, video.Path, clock.GetUtcNow()), admin, ct);

        await workflow.ChooseFileAsync(download.Id, torrent, video.Path, lifetime.ApplicationStopping);
        return await StartAsync(download.Id, Task.Delay(AnswerWithin, clock, ct));
    }

    private async Task<TorrentStatus> GetTorrentAsync(string hash, CancellationToken ct) =>
        (await qBittorrent.GetAllAsync(ct)).SingleOrDefault(t => t.Hash == hash) ?? throw new ApiException(ErrorCode.InvalidInput);

    /// <param name="pick">Gives a new request its download. They are saved together, so that no search can start for it.</param>
    private async Task<MovieRequest> AssignAsync(int tmdbId, Func<MovieRequest, MovieRequest> pick, Caller admin, CancellationToken ct)
    {
        var movie = (await GetMovieAsync(tmdbId, ct)).Movie;
        var isInLibrary = (await jellyfin.GetLibraryAsync(ct)).Contains(movie);
        var request = requests.Assign(pick(await NewRequestAsync(movie, admin, ct)), isInLibrary);
        return await StartAsync(request.Id, Task.Delay(AnswerWithin, clock, ct));
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private MovieRequest Get(Guid id) => requests.Find(id) ?? throw new ApiException(ErrorCode.RequestNotFound);

    private void Save(MovieRequest request)
    {
        if (!requests.TrySave(request)) throw new ApiException(ErrorCode.WrongStatus);
    }

    private async Task<MovieRequest> NewRequestAsync(Movie movie, Caller caller, CancellationToken ct)
    {
        var userName = await jellyfin.GetUserNameAsync(caller.UserId, ct);
        var now = clock.GetUtcNow();
        return new MovieRequest(Guid.NewGuid(), movie, [new Requester(caller.UserId, userName)], now, RequestStatus.Searching, now);
    }

    /// <returns>Null when the user may request any number of movies.</returns>
    private RequestLimit? LimitFor(Caller caller)
    {
        if (caller.IsAdmin) return null;
        var own = settings.GetUserLimits().SingleOrDefault(l => l.UserId == caller.UserId);
        return own?.Mode switch
        {
            UserLimitMode.Blocked => throw new RequestRefusedException(RefusalReason.UserBlocked),
            UserLimitMode.Unlimited => null,
            UserLimitMode.Custom => own.Limit,
            _ => settings.Get().GlobalLimit,
        };
    }

    /// <summary>Starts the request's work in the background and returns what it reached by the time of the answer.</summary>
    private async Task<MovieRequest> StartAsync(Guid id, Task answerTime)
    {
        await Task.WhenAny(workflow.RunAsync(id, lifetime.ApplicationStopping), answerTime);
        return Get(id);
    }
}
