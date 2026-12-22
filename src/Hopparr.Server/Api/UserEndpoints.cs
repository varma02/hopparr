using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Api;

public static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/search", async (
            string q, Language lang, Caller caller, RequestService service, RequestStore requests, RequestViews views, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q)) throw new ApiException(ErrorCode.InvalidInput);
            var found = await service.SearchMoviesAsync(q, lang, ct);
            var ids = found.Select(f => f.Movie.TmdbId).ToHashSet();
            var active = await views.ShowAsync(requests.GetActive().Where(r => ids.Contains(r.Movie.TmdbId)).ToList(), lang, caller, ct);
            return found.Select(f => Show(f.Hit, f.Movie, active.SingleOrDefault(r => r.TmdbId == f.Movie.TmdbId)));
        });

        api.MapGet("/movies/{tmdbId:int}", async (
            int tmdbId, Language lang, Caller caller, RequestService service, RequestStore requests, RequestViews views, CancellationToken ct) =>
        {
            var details = await service.GetMovieAsync(tmdbId, ct);
            var active = requests.FindActive(tmdbId) is { } request ? await views.ShowAsync(request, lang, caller, ct) : null;
            return Show(details.ShowIn(lang), details.Movie, active);
        });

        api.MapPost("/requests", async (
            CreateRequest body, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowAsync(await service.CreateAsync(body.TmdbId, caller, ct), lang, caller, ct));

        api.MapGet("/requests", (Language lang, Caller caller, RequestStore requests, RequestViews views, CancellationToken ct) =>
            views.ShowAsync(requests.GetByUser(caller.UserId), lang, caller, ct));

        api.MapGet("/requests/{id:guid}", async (
            Guid id, Language lang, Caller caller, RequestStore requests, RequestViews views, CancellationToken ct) =>
            await views.ShowAsync(requests.Find(id) ?? throw new ApiException(ErrorCode.RequestNotFound), lang, caller, ct));
    }

    private static MovieResult Show(MovieHit hit, Movie movie, RequestView? active) =>
        new(movie.TmdbId, movie.ImdbId, hit.Title, movie.OriginalTitle, movie.Year, hit.Overview, hit.PosterUrl, active);
}
