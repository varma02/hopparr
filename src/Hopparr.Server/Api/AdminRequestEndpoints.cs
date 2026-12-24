using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Shows;

namespace Hopparr.Server.Api;

/// <summary>What an admin does with requests, for movies and for seasons.</summary>
public static class AdminRequestEndpoints
{
    /// <param name="admin">Refuses everybody else.</param>
    public static void MapAdminRequestEndpoints(this IEndpointRouteBuilder admin)
    {
        var services = admin.ServiceProvider;

        var movies = admin.MapGroup("/requests");
        movies.MapGet("", async (int finished, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
        {
            var (requests, hasMore) = service.GetNewest(finished);
            return new AdminRequests(await views.ShowToAdminAsync(requests, lang, caller, ct), hasMore);
        });
        movies.MapActions(services.GetRequiredService<RequestService>(), services.GetRequiredService<RequestViews>().ShowToAdminAsync);

        var seasons = admin.MapGroup("/series/requests");
        seasons.MapGet("", async (int finished, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
        {
            var (requests, hasMore) = service.GetNewest(finished);
            return new AdminSeasonRequests(await views.ShowToAdminAsync(requests, lang, caller, ct), hasMore);
        });
        seasons.MapActions(services.GetRequiredService<SeasonService>(), services.GetRequiredService<SeasonViews>().ShowToAdminAsync);
    }

    /// <summary>Each of them answers with the request as it is afterwards.</summary>
    private static void MapActions<TRequest, TView>(
        this IEndpointRouteBuilder requests, RequestLifecycle<TRequest> service, Func<TRequest, Language, Caller, CancellationToken, Task<TView>> show)
        where TRequest : Request
    {
        requests.MapPost("/{id:guid}/approve", async (Guid id, Language lang, Caller caller, CancellationToken ct) =>
            await show(await service.ApproveAsync(id, ct), lang, caller, ct));

        requests.MapPost("/{id:guid}/deny", (Guid id, DenyRequest? body, Language lang, Caller caller, CancellationToken ct) =>
            show(service.Deny(id, body?.Reason), lang, caller, ct));

        requests.MapPost("/{id:guid}/allow", (Guid id, Language lang, Caller caller, CancellationToken ct) =>
            show(service.Allow(id), lang, caller, ct));

        requests.MapPost("/{id:guid}/pause", async (Guid id, Language lang, Caller caller, CancellationToken ct) =>
            await show(await service.SetPausedAsync(id, isPaused: true, ct), lang, caller, ct));

        requests.MapPost("/{id:guid}/resume", async (Guid id, Language lang, Caller caller, CancellationToken ct) =>
            await show(await service.SetPausedAsync(id, isPaused: false, ct), lang, caller, ct));

        requests.MapPost("/{id:guid}/stop", async (Guid id, StopDownload body, Language lang, Caller caller, CancellationToken ct) =>
            await show(await service.StopAsync(id, body.DeleteFiles), lang, caller, ct));
    }
}
