using Hopparr.Server.Api;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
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
    RequestWorkflow workflow,
    IHostApplicationLifetime lifetime,
    TimeProvider clock)
{
    /// <summary>How long an answer waits for the search. The search itself goes on after that.</summary>
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(5);

    /// <summary>Released movies that are not in the library.</summary>
    public async Task<IReadOnlyList<(MovieHit Hit, Movie Movie)>> SearchMoviesAsync(string query, Language language, CancellationToken ct)
    {
        var library = jellyfin.GetLibraryAsync(ct);
        var hits = await tmdb.SearchAsync(query, language, ct);
        var details = await Task.WhenAll(hits.Select(hit => tmdb.GetMovieAsync(hit.TmdbId, ct)));
        var known = await library;
        return hits.Zip(details)
            .Where(pair => pair.Second is { } d && d.IsReleased(Today) && !known.Contains(d.Movie))
            .Select(pair => (pair.First, pair.Second!.Movie))
            .ToList();
    }

    /// <summary>Returns the movie's active request if there is one, whoever made it.</summary>
    public async Task<MovieRequest> CreateAsync(int tmdbId, Caller caller, CancellationToken ct)
    {
        var answerTime = Task.Delay(AnswerWithin, clock, ct);
        var limit = LimitFor(caller);
        var details = await GetMovieAsync(tmdbId, ct);
        if (!details.IsReleased(Today)) throw new RequestRefusedException(RefusalReason.NotReleased);

        var request = requests.Create(await NewRequestAsync(details.Movie, caller, ct), limit);
        return await StartAsync(request.Id, answerTime);
    }

    public async Task<MovieRequest> ApproveAsync(Guid id, CancellationToken ct)
    {
        var request = Get(id);
        if (request.Status != RequestStatus.WaitingForApproval) throw new ApiException(ErrorCode.WrongStatus);
        Save(request with { Status = RequestStatus.Searching, NextStepAt = clock.GetUtcNow() });
        return await StartAsync(id, Task.Delay(AnswerWithin, clock, ct));
    }

    public MovieRequest Deny(Guid id)
    {
        var request = Get(id);
        if (request.Status is not (RequestStatus.WaitingForApproval or RequestStatus.NotFound or RequestStatus.Failed))
            throw new ApiException(ErrorCode.WrongStatus);
        Save(request with
        {
            Status = RequestStatus.Denied, NextStepAt = null, Failure = null, ImportFailure = null, FailureDetail = null,
        });
        return Get(id);
    }

    /// <summary>The admin's own search. It also works for movies that are not released or not requested.</summary>
    public async Task<Ranking> SearchReleasesAsync(int tmdbId, CancellationToken ct) =>
        await search.RunAsync((await GetMovieAsync(tmdbId, ct)).Movie, ct);

    /// <summary>Downloads a release that the admin picked, whether or not the profile accepts it.</summary>
    public async Task<MovieRequest> DownloadAsync(int tmdbId, DownloadRelease release, Caller admin, CancellationToken ct)
    {
        var request = requests.FindActive(tmdbId)
            ?? requests.Create(await NewRequestAsync((await GetMovieAsync(tmdbId, ct)).Movie, admin, ct), limit: null);
        if (request.Status == RequestStatus.Importing) throw new ApiException(ErrorCode.WrongStatus);
        Save(request.Download(release.TorrentId, release.Name, clock.GetUtcNow()));
        return await StartAsync(request.Id, Task.Delay(AnswerWithin, clock, ct));
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private MovieRequest Get(Guid id) => requests.Find(id) ?? throw new ApiException(ErrorCode.RequestNotFound);

    private void Save(MovieRequest request)
    {
        if (!requests.TrySave(request)) throw new ApiException(ErrorCode.WrongStatus);
    }

    private async Task<MovieDetails> GetMovieAsync(int tmdbId, CancellationToken ct) =>
        await tmdb.GetMovieAsync(tmdbId, ct) ?? throw new ApiException(ErrorCode.MovieNotFound);

    private async Task<MovieRequest> NewRequestAsync(Movie movie, Caller caller, CancellationToken ct)
    {
        var library = jellyfin.GetLibraryAsync(ct);
        var userName = await jellyfin.GetUserNameAsync(caller.UserId, ct);
        if ((await library).Contains(movie)) throw new RequestRefusedException(RefusalReason.AlreadyInLibrary);
        var now = clock.GetUtcNow();
        return new MovieRequest(Guid.NewGuid(), movie, caller.UserId, userName, now, RequestStatus.Searching, now);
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
