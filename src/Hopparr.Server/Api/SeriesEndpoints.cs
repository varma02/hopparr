using Hopparr.Server.Movies;
using Hopparr.Server.Shows;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Api;

/// <summary>The part of the API in Series.cs of the contracts.</summary>
public static class SeriesEndpoints
{
    public static void MapSeriesEndpoints(this IEndpointRouteBuilder api)
    {
        var series = api.MapGroup("/series");

        series.MapGet("", async (string q, Language lang, SeasonService service, SeasonViews views, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(q)
                ? throw new ApiException(ErrorCode.InvalidInput)
                : (await service.SearchAsync(q, lang, ct)).Select(found => views.Show(found.Hit, found.IsInLibrary)));

        series.MapGet("/trending", async (Language lang, SeasonService service, SeasonViews views, CancellationToken ct) =>
            (await service.GetTrendingAsync(lang, ct)).Select(found => views.Show(found.Hit, found.IsInLibrary)));

        series.MapGet("/{tvdbId:int}", async (
            int tvdbId, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
        {
            var (details, seasons) = await service.GetSeriesAsync(tvdbId, ct);
            return await views.ShowAsync(details, seasons, lang, caller, ct);
        });

        series.MapPost("/{tvdbId:int}/requests", async (
            int tvdbId, CreateSeasonRequests body, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            await views.ShowAsync(await service.CreateAsync(tvdbId, body.Seasons, caller, ct), lang, caller, ct));

        series.MapGet("/requests", (Language lang, Caller caller, SeasonStore store, SeasonViews views, CancellationToken ct) =>
            views.ShowAsync(store.GetByUser(caller.UserId), lang, caller, ct));

        series.MapGet("/requests/{id:guid}", async (
            Guid id, Language lang, Caller caller, SeasonStore store, SeasonViews views, CancellationToken ct) =>
            await views.ShowAsync(store.Find(id) ?? throw new ApiException(ErrorCode.RequestNotFound), lang, caller, ct));

        series.MapGet("/downloads", (SeasonViews views, CancellationToken ct) => views.ShowWatchableAsync(ct));
    }
}
