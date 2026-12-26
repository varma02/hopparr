using Hopparr.Server.Jellyfin;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Shows;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Api;

public static class UserEndpoints
{
    private const int MaxMessageLength = 1000;

    public static void MapUserEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/search", async (
            string q, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q)) throw new ApiException(ErrorCode.InvalidInput);
            var found = await service.SearchMoviesAsync(q, lang, ct);
            var ids = found.Select(f => f.Movie.TmdbId).ToHashSet();
            var current = await views.ShowAsync(service.GetCurrent(ids), lang, caller, ct);
            return found.Select(f => Show(f.Hit, f.Movie, current.SingleOrDefault(r => r.TmdbId == f.Movie.TmdbId)));
        });

        api.MapGet("/movies/trending", async (
            Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
        {
            var found = await service.GetTrendingAsync(lang, ct);
            var current = await views.ShowAsync(service.GetCurrent(found.Select(f => f.Movie.TmdbId).ToHashSet()), lang, caller, ct);
            return found.Select(f => new TrendingMovie(
                Show(f.Hit, f.Movie, current.SingleOrDefault(r => r.TmdbId == f.Movie.TmdbId)), f.IsInLibrary));
        });

        api.MapGet("/movies/{tmdbId:int}", async (
            int tmdbId, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
        {
            var details = await service.GetMovieAsync(tmdbId, ct);
            var current = await views.ShowAsync(service.GetCurrent(new HashSet<int> { tmdbId }), lang, caller, ct);
            return Show(details.ShowIn(lang), details.Movie, current.SingleOrDefault());
        });

        api.MapPost("/requests", async (
            CreateRequest body, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowAsync(await service.CreateAsync(body.TmdbId, caller, ct), lang, caller, ct));

        api.MapGet("/requests", (Language lang, Caller caller, MovieStore requests, RequestViews views, CancellationToken ct) =>
            views.ShowAsync(requests.GetByUser(caller.UserId), lang, caller, ct));

        api.MapGet("/quota", (Caller caller, RequestService movies, SeasonService series) =>
            new RequestQuotas(movies.GetQuota(caller), series.GetQuota(caller)));

        api.MapGet("/downloads", (Language lang, Caller caller, MovieStore requests, RequestViews views, CancellationToken ct) =>
            // Not the extras, because the movie has a complete version then.
            views.ShowAsync(requests.GetActive().Where(r => r is { IsWatchable: true, IsExtra: false }).ToList(), lang, caller, ct));

        api.MapGet("/requests/{id:guid}", async (
            Guid id, Language lang, Caller caller, MovieStore requests, RequestViews views, CancellationToken ct) =>
            await views.ShowAsync(requests.Find(id) ?? throw new ApiException(ErrorCode.RequestNotFound), lang, caller, ct));

        api.MapPost("/reports", async (
            CreateReport body, Caller caller, ReportStore reports, JellyfinClient jellyfin, TimeProvider clock, CancellationToken ct) =>
        {
            var message = string.IsNullOrWhiteSpace(body.Message) ? null : body.Message.Trim();
            // The others are for the scan.
            if (body.Problem is not (ReportProblem.Video or ReportProblem.Audio or ReportProblem.Subtitles or ReportProblem.Other)) throw new ApiException(ErrorCode.InvalidInput);
            if (message is null ? body.Problem == ReportProblem.Other : message.Length > MaxMessageLength) throw new ApiException(ErrorCode.InvalidInput);
            var report = new ReportView(Guid.NewGuid(), body.Item, body.Problem, message, ReportStatus.Open, clock.GetUtcNow());
            reports.Add(report, new Requester(caller.UserId, await jellyfin.GetUserNameAsync(caller.UserId, ct)));
            return report;
        });

        api.MapGet("/reports", (Caller caller, ReportStore reports) => reports.GetByUser(caller.UserId));
    }

    private static MovieResult Show(MovieHit hit, Movie movie, RequestView? request) =>
        new(movie.TmdbId, movie.ImdbId, hit.Title, movie.OriginalTitle, movie.Year, hit.Overview, hit.PosterUrl, request);
}
