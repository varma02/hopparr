using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Api;

public static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/search", async (
            string q, Language lang, RequestService service, RequestStore requests, RequestViews views, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q)) throw new ApiException(ErrorCode.InvalidInput);
            var found = await service.SearchMoviesAsync(q, lang, ct);
            var ids = found.Select(f => f.Movie.TmdbId).ToHashSet();
            var active = await views.ShowAsync(requests.GetActive().Where(r => ids.Contains(r.Movie.TmdbId)).ToList(), lang, ct);
            return found.Select(f => new MovieResult(
                f.Movie.TmdbId,
                f.Movie.ImdbId,
                f.Hit.Title,
                f.Movie.OriginalTitle,
                f.Movie.Year,
                f.Hit.Overview,
                f.Hit.PosterUrl,
                active.SingleOrDefault(r => r.TmdbId == f.Movie.TmdbId)));
        });

        api.MapPost("/requests", async (
            CreateRequest body, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowAsync(await service.CreateAsync(body.TmdbId, caller, ct), lang, ct));

        api.MapGet("/requests", (Language lang, Caller caller, RequestStore requests, RequestViews views, CancellationToken ct) =>
            views.ShowAsync(requests.GetByUser(caller.UserId), lang, ct));

        api.MapGet("/requests/{id:guid}", async (
            Guid id, Language lang, Caller caller, RequestStore requests, RequestViews views, CancellationToken ct) =>
        {
            // Someone else's request looks like one that does not exist.
            var request = requests.Find(id);
            if (request is null || request.UserId != caller.UserId) throw new ApiException(ErrorCode.RequestNotFound);
            return await views.ShowAsync(request, lang, ct);
        });
    }
}
