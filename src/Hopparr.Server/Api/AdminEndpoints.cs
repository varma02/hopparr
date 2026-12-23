using Hopparr.Server.Alerts;
using Hopparr.Server.Downloads;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Requests;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Api;

public static class AdminEndpoints
{
    /// <summary>A century, which keeps the dates calculated from it valid.</summary>
    private const int MaxDenialDays = 36_500;

    private const int MaxMissingEpisodeDays = 365;

    public static void MapAdminEndpoints(this IEndpointRouteBuilder api)
    {
        var admin = api.MapGroup("/admin").AddEndpointFilter(async (context, next) =>
            context.HttpContext.Features.Get<Caller>() is { IsAdmin: true }
                ? await next(context)
                : Results.StatusCode(StatusCodes.Status403Forbidden));

        admin.MapGet("/requests", async (int finished, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
        {
            if (finished < 0) throw new ApiException(ErrorCode.InvalidInput);
            var (requests, hasMore) = service.GetNewest(finished);
            return new AdminRequests(await views.ShowToAdminAsync(requests, lang, caller, ct), hasMore);
        });

        admin.MapPost("/requests/{id:guid}/approve", async (
            Guid id, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.ApproveAsync(id, ct), lang, caller, ct));

        admin.MapPost("/requests/{id:guid}/deny", (
            Guid id, DenyRequest? body, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            views.ShowToAdminAsync(service.Deny(id, body?.Reason), lang, caller, ct));

        admin.MapPost("/requests/{id:guid}/allow", (
            Guid id, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            views.ShowToAdminAsync(service.Allow(id), lang, caller, ct));

        admin.MapPost("/requests/{id:guid}/pause", async (
            Guid id, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.SetPausedAsync(id, isPaused: true, ct), lang, caller, ct));

        admin.MapPost("/requests/{id:guid}/resume", async (
            Guid id, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.SetPausedAsync(id, isPaused: false, ct), lang, caller, ct));

        admin.MapPost("/requests/{id:guid}/stop", async (
            Guid id, StopDownload body, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.StopAsync(id, body.DeleteFiles), lang, caller, ct));

        admin.MapGet("/reports", (int closed, ReportStore reports) =>
            closed < 0 ? throw new ApiException(ErrorCode.InvalidInput) : reports.GetNewest(closed));

        admin.MapPost("/reports/{id:guid}/resolve", (Guid id, ReportStore reports) => Close(id, ReportStatus.Resolved, reports));

        admin.MapPost("/reports/{id:guid}/ignore", (Guid id, ReportStore reports) => Close(id, ReportStatus.Ignored, reports));

        admin.MapGet("/movies", async (string q, Language lang, RequestService service, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(q)
                ? throw new ApiException(ErrorCode.InvalidInput)
                : (await service.FindMoviesAsync(q, lang, ct)).Select(m => new AdminMovie(
                    m.Hit.TmdbId, m.Details.Movie.ImdbId, m.Hit.Title, m.Details.Movie.OriginalTitle, m.Details.Movie.Year, m.Hit.PosterUrl, m.IsInLibrary)));

        admin.MapGet("/movies/{tmdbId:int}/releases", async (
            int tmdbId, string? q, RequestService service, ITorrentSite site, CancellationToken ct) =>
            (await service.SearchReleasesAsync(tmdbId, string.IsNullOrWhiteSpace(q) ? null : q, ct))
                .Select(found => Show(found.Candidate, found.Copy, found.IsDownloading, site)));

        admin.MapPost("/movies/{tmdbId:int}/download", async (
            int tmdbId, DownloadRelease body, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.DownloadAsync(tmdbId, body, caller, ct), lang, caller, ct));

        admin.MapPost("/movies/{tmdbId:int}/import", async (
            int tmdbId, ImportVideo body, Language lang, Caller caller, RequestService service, RequestViews views, CancellationToken ct) =>
            await views.ShowToAdminAsync(await service.ImportAsync(tmdbId, body, caller, ct), lang, caller, ct));

        admin.MapGet("/downloads", async (QBittorrentClient qBittorrent, CancellationToken ct) =>
            (await qBittorrent.GetAllAsync(ct))
                .OrderByDescending(t => t.AddedAt)
                .Select(t => new DownloadView(t.Hash, t.Name, t.SizeBytes, t.Progress)));

        admin.MapGet("/downloads/{hash}/videos", async (string hash, RequestService service, CancellationToken ct) =>
            (await service.GetVideosAsync(hash, ct)).Select(f => new DownloadedVideo(f.Name, f.SizeBytes)));

        admin.MapGet("/settings", (SettingsStore settings) => settings.Get());

        admin.MapPut("/settings", (ServerSettings body, SettingsStore settings) =>
        {
            if (body.RetryHours < 1 || !IsValid(body.GlobalLimit) || !IsValid(body.Profile)
                || !AlertText.Languages.Contains(body.AlertLanguage) || body.DenialDays is < 0 or > MaxDenialDays
                || body.WatchablePercent is < 1 or > 99
                || !IsValid(body.SeriesProfile) || !AdminSeriesEndpoints.IsValid(body.GlobalSeriesLimit)
                || body.MissingEpisodeDays is < 1 or > MaxMissingEpisodeDays)
                throw new ApiException(ErrorCode.InvalidInput);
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

        admin.MapPut("/site/credentials", (SiteCredentials body, SiteMonitor site) =>
        {
            if (string.IsNullOrWhiteSpace(body.UserName) || body.Password == "") throw new ApiException(ErrorCode.InvalidInput);
            site.SaveCredentials(body);
            return site.View;
        });

        admin.MapPost("/site/login", async (SiteLogin body, SiteMonitor site, CancellationToken ct) =>
        {
            await site.LoginAsync(body.TwoFactorCode, ct);
            return site.View;
        });

        admin.MapGet("/discord", (AccountStore accounts) => new DiscordView(accounts.GetDiscordWebhook() is not null));

        admin.MapPut("/discord", (DiscordSettings body, AccountStore accounts) =>
        {
            accounts.SaveDiscordWebhook(string.IsNullOrWhiteSpace(body.WebhookUrl) ? null : ParseWebhook(body.WebhookUrl));
            return new DiscordView(accounts.GetDiscordWebhook() is not null);
        });

        admin.MapPost("/discord/test", (DiscordClient discord, AlertText alertText, CancellationToken ct) => discord.SendAsync(alertText.Test, ct));

        admin.MapGet("/library", (LibraryMonitor library, AppConfig config) =>
        {
            var (movies, series) = (library.CheckMovies(), library.CheckSeries());
            return movies.Status != LibraryCheckStatus.Ok ? new LibraryView(movies.Status, movies.Detail, config.LibraryPath)
                : series.Status != LibraryCheckStatus.Ok ? new LibraryView(series.Status, series.Detail, config.SeriesPath)
                : new LibraryView(LibraryCheckStatus.Ok, null);
        });

        var movies = admin.MapGroup("/library/movies");

        movies.MapGet("", (string? q, LibrarySort? sort, int? start, LibraryService library, CancellationToken ct) =>
            start is < 0 ? throw new ApiException(ErrorCode.InvalidInput) : library.GetPageAsync(q, sort ?? LibrarySort.Title, start ?? 0, ct));

        movies.MapGet("/{itemId:guid}/versions/{versionId:guid}/deletion", (
            Guid itemId, Guid versionId, LibraryService library, CancellationToken ct) =>
            library.PreviewDeletionAsync(itemId, versionId, ct));

        movies.MapPost("/{itemId:guid}/versions/{versionId:guid}/deletion", (
            Guid itemId, Guid versionId, DeleteLibraryFile body, LibraryService library, CancellationToken ct) =>
            library.DeleteAsync(itemId, versionId, body, ct));

        admin.MapAdminSeriesEndpoints();
    }

    private static AdminReportView Close(Guid id, ReportStatus status, ReportStore reports)
    {
        var isClosed = reports.TryClose(id, status);
        var report = reports.Find(id) ?? throw new ApiException(ErrorCode.ReportNotFound);
        return isClosed ? report : throw new ApiException(ErrorCode.WrongStatus);
    }

    public static ReleaseView Show(Candidate candidate, LibraryCopy? copy, bool isDownloading, ITorrentSite site) => new(
        candidate.Torrent.Id,
        candidate.Torrent.Name,
        candidate.Quality,
        candidate.AudioLanguages,
        candidate.SubtitleLanguages,
        candidate.Torrent.SizeBytes,
        candidate.Torrent.Seeders,
        candidate.Rejections,
        site.DetailsUrl(candidate.Torrent.Id),
        candidate.Torrent.UploadedAt,
        candidate.IsAudioGuessed,
        copy,
        isDownloading);

    /// <summary>Only Discord itself, so that a typo is noticed and nobody can point Hopparr at another host.</summary>
    private static Uri ParseWebhook(string text) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var url)
            && url is { Scheme: "https", Host: "discord.com" or "discordapp.com", IsDefaultPort: true, UserInfo: "", Segments.Length: 5 }
            && url.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal)
            ? url
            : throw new ApiException(ErrorCode.InvalidInput);

    /// <summary>False for a profile that contradicts itself, so that some of its qualities could never match.</summary>
    private static bool IsValid(QualityProfile profile) =>
        profile.MinSeeders >= 0
        && profile.Qualities.DistinctBy(q => q.Quality).Count() == profile.Qualities.Count
        && profile.Qualities.All(q =>
            q.MinGiB is null or >= 0
            && q.MaxGiB is null or > 0
            && !(q.MinGiB > q.MaxGiB)
            && (q.LastResortGiB is null || q.LastResortGiB >= q.MaxGiB));

    private static bool IsValid(RequestLimit? limit) => limit is null or { Movies: >= 0, Days: >= 1 };
}
