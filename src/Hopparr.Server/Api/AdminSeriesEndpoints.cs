using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Api;

/// <summary>The part of the API in AdminSeries.cs of the contracts.</summary>
public static class AdminSeriesEndpoints
{
    /// <param name="admin">Refuses everybody else.</param>
    public static void MapAdminSeriesEndpoints(this IEndpointRouteBuilder admin)
    {
        var requests = admin.MapGroup("/series/requests");

        requests.MapGet("", async (int finished, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
        {
            if (finished < 0) throw new ApiException(ErrorCode.InvalidInput);
            var (newest, hasMore) = service.GetNewest(finished);
            return new AdminSeasonRequests(await views.ShowToAdminAsync(newest, lang, caller, ct), hasMore);
        });

        requests.MapPost("/{id:guid}/approve", async (
            Guid id, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.ApproveAsync(id, ct), lang, caller, ct));

        requests.MapPost("/{id:guid}/deny", (
            Guid id, DenyRequest? body, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            views.ShowToAdminAsync(service.Deny(id, body?.Reason), lang, caller, ct));

        requests.MapPost("/{id:guid}/allow", (
            Guid id, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            views.ShowToAdminAsync(service.Allow(id), lang, caller, ct));

        requests.MapPost("/{id:guid}/pause", async (
            Guid id, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.SetPausedAsync(id, isPaused: true, ct), lang, caller, ct));

        requests.MapPost("/{id:guid}/resume", async (
            Guid id, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.SetPausedAsync(id, isPaused: false, ct), lang, caller, ct));

        requests.MapPost("/{id:guid}/stop", async (
            Guid id, StopDownload body, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.StopAsync(id, body.DeleteFiles), lang, caller, ct));

        admin.MapGet("/series", async (string q, Language lang, SeasonService service, SeasonViews views, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(q)
                ? throw new ApiException(ErrorCode.InvalidInput)
                : (await service.FindSeriesAsync(q, lang, ct)).Select(found => views.Show(found.Hit, found.IsInLibrary)));

        admin.MapGet("/series/{tvdbId:int}/releases", async (
            int tvdbId, int season, string? q, SeasonService service, ITorrentSite site, CancellationToken ct) =>
            (await service.SearchReleasesAsync(tvdbId, season, string.IsNullOrWhiteSpace(q) ? null : q, ct)).Select(found => Show(found, site)));

        admin.MapPost("/series/{tvdbId:int}/download", async (
            int tvdbId, DownloadSeriesRelease body, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.DownloadAsync(tvdbId, body, caller, ct), lang, caller, ct));

        admin.MapGet("/downloads/{hash}/episodes", (string hash, SeasonService service, CancellationToken ct) => service.GetVideosAsync(hash, ct));

        admin.MapPost("/series/{tvdbId:int}/import", async (
            int tvdbId, ImportEpisodes body, Language lang, Caller caller, SeasonService service, SeasonViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.ImportAsync(tvdbId, body, caller, ct), lang, caller, ct));

        admin.MapGet("/users/series-limits", (SettingsStore settings) => settings.GetUserSeriesLimits());

        admin.MapPut("/users/series-limits", (UserSeriesLimit body, SettingsStore settings) =>
        {
            if ((body.Mode == UserLimitMode.Custom) != (body.Limit is not null) || !IsValid(body.Limit))
                throw new ApiException(ErrorCode.InvalidInput);
            settings.SaveUserSeriesLimit(body);
            return settings.GetUserSeriesLimits();
        });

        var library = admin.MapGroup("/library/series");

        library.MapGet("", (string? q, LibrarySort? sort, int? start, SeriesLibrary series, CancellationToken ct) =>
            start is < 0 ? throw new ApiException(ErrorCode.InvalidInput) : series.GetPageAsync(q, sort ?? LibrarySort.Title, start ?? 0, ct));

        library.MapGet("/{itemId:guid}", (Guid itemId, SeriesLibrary series, CancellationToken ct) => series.GetSeasonsAsync(itemId, ct));

        library.MapPost("/{itemId:guid}/deletion-preview", (Guid itemId, EpisodeFiles body, SeriesLibrary series, CancellationToken ct) =>
            series.PreviewDeletionAsync(itemId, body, ct));

        library.MapPost("/{itemId:guid}/deletion", (Guid itemId, DeleteEpisodeFiles body, SeriesLibrary series, CancellationToken ct) =>
            series.DeleteAsync(itemId, body, ct));
    }

    public static bool IsValid(SeasonLimit? limit) => limit is null or { Seasons: >= 0, Days: >= 1 };

    private static SeriesReleaseView Show(FoundSeriesRelease found, ITorrentSite site)
    {
        var (candidate, inLibrary, isDownloading) = found;
        return new SeriesReleaseView(
            AdminEndpoints.Show(candidate.Release, copy: null, isDownloading, site),
            candidate.Coverage?.FirstSeason,
            candidate.Coverage?.LastSeason,
            candidate.Coverage?.Episodes ?? [],
            candidate.BytesPerEpisode,
            inLibrary);
    }
}
