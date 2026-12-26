using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Api;

/// <summary>The part of the API in AdminSeries.cs of the contracts.</summary>
public static class AdminSeriesEndpoints
{
    /// <param name="admin">Refuses everybody else.</param>
    public static void MapAdminSeriesEndpoints(this IEndpointRouteBuilder admin)
    {
        admin.MapGet("/series", async (string q, Language lang, SeasonService service, SeasonViews views, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(q)
                ? throw new ApiException(ErrorCode.InvalidInput)
                : (await service.FindSeriesAsync(q, lang, ct)).Select(found => views.Show(found.Hit, found.IsInLibrary)));

        admin.MapGet("/series/{tvdbId:int}/releases", async (
            int tvdbId, int season, string? q, SeasonService service, ITorrentSite site, CancellationToken ct) =>
            (await service.SearchReleasesAsync(tvdbId, season, string.IsNullOrWhiteSpace(q) ? null : q, ct)).Select(found => ReleaseViews.Show(found, site)));

        admin.MapPost("/series/{tvdbId:int}/download", async (
            int tvdbId, DownloadSeriesRelease body, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.DownloadAsync(tvdbId, body, caller, ct), lang, caller, ct));

        admin.MapGet("/series/{tvdbId:int}/episode-order", (int tvdbId, SeasonService service, CancellationToken ct) => service.GetEpisodeOrderAsync(tvdbId, ct));

        admin.MapPut("/series/{tvdbId:int}/episode-order", (int tvdbId, ChooseEpisodeOrder body, SeasonService service, CancellationToken ct) =>
            service.ChooseEpisodeOrderAsync(tvdbId, body.Type, ct));

        admin.MapGet("/downloads/{hash}/episodes", (string hash, int? tvdbId, SeasonService service, CancellationToken ct) => service.GetVideosAsync(hash, tvdbId, ct));

        admin.MapPost("/series/{tvdbId:int}/import", async (
            int tvdbId, ImportEpisodes body, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.ImportAsync(tvdbId, body, caller, ct), lang, caller, ct));

        var library = admin.MapGroup("/library/series");

        library.MapGet("", (string? q, LibrarySort? sort, int? start, SeriesLibrary series, CancellationToken ct) =>
            start is < 0 ? throw new ApiException(ErrorCode.InvalidInput) : series.GetPageAsync(q, sort ?? LibrarySort.Title, start ?? 0, ct));

        library.MapGet("/{itemId:guid}", (Guid itemId, SeriesLibrary series, CancellationToken ct) => series.GetSeasonsAsync(itemId, ct));

        library.MapPost("/{itemId:guid}/deletion-preview", (Guid itemId, EpisodeFiles body, SeriesLibrary series, CancellationToken ct) =>
            series.PreviewDeletionAsync(itemId, body, ct));

        library.MapPost("/{itemId:guid}/deletion", (Guid itemId, DeleteEpisodeFiles body, SeriesLibrary series, CancellationToken ct) =>
            series.DeleteAsync(itemId, body, ct));
    }
}
