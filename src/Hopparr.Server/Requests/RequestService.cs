using Hopparr.Server.Api;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Requests;

/// <summary>What users and admins can do: search, request, approve, deny and pick a release.</summary>
/// <remarks>What cannot be done is thrown as <see cref="RequestRefusedException"/> or <see cref="ApiException"/>.</remarks>
public sealed class RequestService(
    TmdbClient tmdb,
    JellyfinClient jellyfin,
    RequestStore requests,
    SettingsStore settings,
    ReleaseSearch search,
    LibraryService library,
    RequestWorkflow workflow,
    IHostApplicationLifetime lifetime,
    TimeProvider clock)
{
    /// <summary>How long an answer waits for the search. The search itself goes on after that.</summary>
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(5);

    private const int MaxReasonLength = 500;

    /// <summary>Released movies that are not in the library.</summary>
    /// <param name="query">A title, or an IMDb ID or address.</param>
    public async Task<IReadOnlyList<(MovieHit Hit, Movie Movie)>> SearchMoviesAsync(string query, Language language, CancellationToken ct)
    {
        var library = jellyfin.GetLibraryAsync(ct);
        var hits = await FindMoviesAsync(query, language, ct);
        var known = await library;
        return hits
            .Where(pair => pair.Details is { } d && d.IsReleased(Today) && !known.Contains(d.Movie))
            .Select(pair => (pair.Hit, pair.Details!.Movie))
            .ToList();
    }

    private async Task<IEnumerable<(MovieHit Hit, MovieDetails? Details)>> FindMoviesAsync(string query, Language language, CancellationToken ct)
    {
        if (ImdbId.In(query) is { } imdbId)
        {
            var found = await tmdb.FindAsync(imdbId, ct) is { } tmdbId ? await tmdb.GetMovieAsync(tmdbId, ct) : null;
            return found is null ? [] : [(found.ShowIn(language), found)];
        }
        var hits = await tmdb.SearchAsync(query, language, ct);
        return hits
            .Zip(await Task.WhenAll(hits.Select(hit => tmdb.GetMovieAsync(hit.TmdbId, ct))), (hit, details) => (Hit: hit, Details: details))
            .Where(pair => pair.Details is not { IsErotic: true });
    }

    public async Task<MovieDetails> GetMovieAsync(int tmdbId, CancellationToken ct) =>
        await tmdb.GetMovieAsync(tmdbId, ct) ?? throw new ApiException(ErrorCode.MovieNotFound);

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
        await RefuseIfInLibraryAsync(details.Movie, ct);
        if (GetCurrent(new HashSet<int> { tmdbId }) is [{ IsActive: false }]) throw new RequestRefusedException(RefusalReason.Denied);

        var request = requests.CreateOrJoin(await NewRequestAsync(details.Movie, caller, ct), limit);
        return await StartAsync(request.Id, answerTime);
    }

    public async Task<MovieRequest> ApproveAsync(Guid id, CancellationToken ct)
    {
        var request = Get(id);
        if (request.Status != RequestStatus.WaitingForApproval) throw new ApiException(ErrorCode.WrongStatus);
        Save(request.Start(clock.GetUtcNow()));
        return await StartAsync(id, Task.Delay(AnswerWithin, clock, ct));
    }

    /// <param name="reason">For the requesters; may be empty.</param>
    public MovieRequest Deny(Guid id, string? reason)
    {
        if (reason?.Length > MaxReasonLength) throw new ApiException(ErrorCode.InvalidInput);
        var request = Get(id);
        if (request.Status is not (RequestStatus.WaitingForApproval or RequestStatus.NotFound or RequestStatus.Failed))
            throw new ApiException(ErrorCode.WrongStatus);
        Save(request with
        {
            Status = RequestStatus.Denied, NextStepAt = null, Failure = null, ImportFailure = null, FailureDetail = null,
            DenialReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            DeniedAt = clock.GetUtcNow(),
        });
        return Get(id);
    }

    /// <summary>The admin's own search. It also works for movies that are not released or not requested.</summary>
    public async Task<Ranking> SearchReleasesAsync(int tmdbId, CancellationToken ct) =>
        await search.RunAsync((await GetMovieAsync(tmdbId, ct)).Movie, ct);

    /// <summary>The same search for a movie that Jellyfin has, and which of the releases it was downloaded from.</summary>
    public async Task<(Ranking Ranking, Func<SiteTorrent, bool> IsInLibrary)> SearchReplacementsAsync(Guid itemId, CancellationToken ct)
    {
        var movie = await library.GetAsync(itemId, ct);
        var ranking = await SearchReleasesAsync(await IdentifyAsync(movie, ct), ct);

        // A broken link does not count: downloading the same release again repairs it.
        var files = movie.Versions
            .Where(v => v.Kind is LibraryFileKind.Link or LibraryFileKind.RealFile)
            .Select(v => LibraryFolder.TargetOf(v.Path) ?? v.Path)
            .ToList();
        var torrentIds = requests.GetAll()
            .Where(r => r is { ContentPath: not null, TorrentId: not null } && files.Any(f => f == r.ContentPath || f.StartsWith(r.ContentPath + "/")))
            .Select(r => r.TorrentId)
            .ToHashSet();
        // For what Hopparr did not download itself: a torrent's folder or file is named after the release.
        var names = files.SelectMany(f => f.Split('/').Append(Path.GetFileNameWithoutExtension(f))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (ranking, torrent => torrentIds.Contains(torrent.Id) || names.Contains(torrent.Name));
    }

    /// <summary>Downloads a release that the admin picked, whether or not the profile accepts it.</summary>
    public Task<MovieRequest> DownloadAsync(int tmdbId, DownloadRelease release, Caller admin, CancellationToken ct) =>
        DownloadAsync(tmdbId, release, replaces: null, admin, ct);

    /// <summary>
    /// Downloads a release that takes the place of a library file once it is there. That file can be played until then.
    /// </summary>
    public async Task<MovieRequest> ReplaceAsync(Guid itemId, Guid versionId, DownloadRelease release, Caller admin, CancellationToken ct)
    {
        var old = await library.GetAsync(itemId, ct);
        var path = LibraryService.GetChangeable(old, versionId).Path;
        return await DownloadAsync(await IdentifyAsync(old, ct), release, path, admin, ct);
    }

    /// <param name="replaces">Null leaves it as it is for an active request.</param>
    private async Task<MovieRequest> DownloadAsync(
        int tmdbId, DownloadRelease release, string? replaces, Caller admin, CancellationToken ct)
    {
        var request = requests.FindActive(tmdbId);
        if (request is null)
        {
            var movie = (await GetMovieAsync(tmdbId, ct)).Movie;
            if (replaces is null) await RefuseIfInLibraryAsync(movie, ct);
            // Saved together with its release, so that no search can start for it.
            var created = Pick(await NewRequestAsync(movie, admin, ct));
            request = requests.CreateOrJoin(created, limit: null);
            if (request.Id == created.Id) return await StartAsync(created.Id, Task.Delay(AnswerWithin, clock, ct));
        }
        if (request.Status == RequestStatus.Importing) throw new ApiException(ErrorCode.WrongStatus);
        Save(Pick(request));
        return await StartAsync(request.Id, Task.Delay(AnswerWithin, clock, ct));

        MovieRequest Pick(MovieRequest r) =>
            r.Download(release.TorrentId, release.Name, clock.GetUtcNow()) with { Replaces = replaces ?? r.Replaces };
    }

    private async Task<int> IdentifyAsync(LibraryMovieView movie, CancellationToken ct)
    {
        if (movie.TmdbId is { } tmdbId) return tmdbId;
        if (movie.ImdbId is null) throw new ApiException(ErrorCode.MovieNotIdentified);
        return await tmdb.FindAsync(movie.ImdbId, ct) ?? throw new ApiException(ErrorCode.MovieNotFound);
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private MovieRequest Get(Guid id) => requests.Find(id) ?? throw new ApiException(ErrorCode.RequestNotFound);

    private void Save(MovieRequest request)
    {
        if (!requests.TrySave(request)) throw new ApiException(ErrorCode.WrongStatus);
    }

    private async Task RefuseIfInLibraryAsync(Movie movie, CancellationToken ct)
    {
        if ((await jellyfin.GetLibraryAsync(ct)).Contains(movie)) throw new RequestRefusedException(RefusalReason.AlreadyInLibrary);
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
