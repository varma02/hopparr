using Hopparr.Server.Alerts;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Api;

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this IEndpointRouteBuilder api)
    {
        var admin = api.MapGroup("/admin").AddEndpointFilter(async (context, next) =>
            context.HttpContext.Features.Get<Caller>() is { IsAdmin: true }
                ? await next(context)
                : Results.StatusCode(StatusCodes.Status403Forbidden));

        admin.MapGet("/requests", (Language lang, RequestStore requests, RequestViews views, CancellationToken ct) =>
            views.ShowToAdminAsync(requests.GetAll(), lang, ct));

        admin.MapPost("/requests/{id:guid}/approve", async (
            Guid id, Language lang, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.ApproveAsync(id, ct), lang, ct));

        admin.MapPost("/requests/{id:guid}/deny", (
            Guid id, Language lang, RequestService service, RequestViews views, CancellationToken ct) =>
            views.ShowToAdminAsync(service.Deny(id), lang, ct));

        admin.MapGet("/movies/{tmdbId:int}/releases", async (
            int tmdbId, RequestService service, ITorrentSite site, CancellationToken ct) =>
        {
            var ranking = await service.SearchReleasesAsync(tmdbId, ct);
            return ranking.Accepted.Concat(ranking.Rejected).Select(c => new ReleaseView(
                c.Torrent.Id,
                c.Torrent.Name,
                c.Quality,
                c.AudioLanguages,
                c.SubtitleLanguages,
                c.Torrent.SizeBytes,
                c.Torrent.Seeders,
                c.Rejections,
                site.DetailsUrl(c.Torrent.Id)));
        });

        admin.MapPost("/movies/{tmdbId:int}/download", async (
            int tmdbId, DownloadRelease body, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.DownloadAsync(tmdbId, body, caller, ct), lang, ct));

        admin.MapGet("/settings", (SettingsStore settings) => settings.Get());

        admin.MapPut("/settings", (ServerSettings body, SettingsStore settings) =>
        {
            if (body.RetryHours < 1 || !IsValid(body.GlobalLimit)) throw new ApiException(ErrorCode.InvalidInput);
            settings.Save(body);
            return settings.Get();
        });

        admin.MapGet("/users/limits", (SettingsStore settings) => settings.GetUserLimits());

        admin.MapPut("/users/limits", (UserLimit body, SettingsStore settings) =>
        {
            if ((body.Mode == UserLimitMode.Custom) != (body.Limit is not null) || !IsValid(body.Limit))
                throw new ApiException(ErrorCode.InvalidInput);
            settings.SaveUserLimit(body);
            return settings.GetUserLimits();
        });

        admin.MapGet("/site", (SiteMonitor site) => site.View);

        admin.MapPost("/site/login", async (SiteLogin body, SiteMonitor site, CancellationToken ct) =>
        {
            await site.LoginAsync(body.TwoFactorCode, ct);
            return site.View;
        });

        admin.MapPost("/discord/test", (DiscordClient discord, CancellationToken ct) => discord.SendAsync(AlertText.Test, ct));

        admin.MapGet("/library", (AppConfig config) =>
        {
            var check = LibraryCheck.Run(config.DownloadsPath, config.LibraryPath);
            return new LibraryView(check.Status, check.Detail);
        });
    }

    private static bool IsValid(RequestLimit? limit) => limit is null or { Movies: >= 0, Days: >= 1 };
}
