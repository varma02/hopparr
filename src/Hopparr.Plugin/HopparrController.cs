using System.Net;
using System.Net.Http.Json;
using Hopparr.Contracts;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using static MediaBrowser.Model.Entities.ProviderIdsExtensions;
using Provider = MediaBrowser.Model.Entities.MetadataProvider;

namespace Hopparr.Plugin;

public enum ConnectionTest
{
    Connected,
    WrongSecret,
    Unreachable,
}

/// <param name="Message">See <see cref="CreateReport"/>.</param>
public sealed record ReportRequest(Guid ItemId, ReportProblem Problem, string? Message);

/// <summary>Forwards the web client's calls to the container, on behalf of the logged-in user.</summary>
[ApiController]
[Authorize]
[Route("Hopparr")]
public sealed class HopparrController(
    IHttpClientFactory httpClientFactory,
    IAuthorizationContext authorizationContext,
    ILibraryManager libraryManager,
    ILogger<HopparrController> logger) : ControllerBase
{
    private const string AdminPath = "Admin/{**path:regex(^[[a-zA-Z0-9/-]]+$)}";

    [HttpGet("main.js")]
    [AllowAnonymous]
    [ResponseCache(Duration = 31536000)]
    public FileStreamResult GetScript() =>
        File(typeof(Plugin).Assembly.GetManifestResourceStream("main.js")!, "text/javascript");

    [HttpGet("Search")]
    public Task<IActionResult> Search() => Forward("search");

    [HttpGet("Requests")]
    [HttpPost("Requests")]
    public Task<IActionResult> Requests() => Forward("requests");

    [HttpGet("Requests/{id:guid}")]
    public Task<IActionResult> GetRequest(Guid id) => Forward($"requests/{id}");

    [HttpGet("Quota")]
    public Task<IActionResult> Quota() => Forward("quota");

    [HttpGet("Downloads")]
    public Task<IActionResult> Downloads() => Forward("downloads");

    [HttpGet("Series")]
    public Task<IActionResult> SearchSeries() => Forward("series");

    [HttpGet("Movies/Trending")]
    public Task<IActionResult> TrendingMovies() => Forward("movies/trending");

    [HttpGet("Series/Trending")]
    public Task<IActionResult> TrendingSeries() => Forward("series/trending");

    [HttpGet("Series/{tvdbId:int}")]
    public Task<IActionResult> GetSeries(int tvdbId) => Forward($"series/{tvdbId}");

    [HttpPost("Series/{tvdbId:int}/Requests")]
    public Task<IActionResult> RequestSeasons(int tvdbId) => Forward($"series/{tvdbId}/requests");

    [HttpGet("Series/Requests")]
    public Task<IActionResult> SeasonRequests() => Forward("series/requests");

    [HttpGet("Series/Requests/{id:guid}")]
    public Task<IActionResult> GetSeasonRequest(Guid id) => Forward($"series/requests/{id}");

    [HttpGet("Series/Downloads")]
    public Task<IActionResult> EpisodeDownloads() => Forward("series/downloads");

    [HttpGet("Reports")]
    public Task<IActionResult> Reports() => Forward("reports");

    /// <summary>Only for what is in the library and this user may see.</summary>
    [HttpPost("Reports")]
    public async Task<IActionResult> Report(ReportRequest report) =>
        libraryManager.GetItemById<BaseItem>(report.ItemId, await GetCaller()) is { IsVirtualItem: false } item && Describe(item) is { } reported
            ? await Forward("reports", JsonContent.Create(new CreateReport(reported, report.Problem, report.Message)))
            : NotFound();

    private static ReportedItem? Describe(BaseItem item) => item switch
    {
        Movie => new(item.Id, ReportedKind.Movie, item.Name, item.ProductionYear, null, null, null, item.Id,
            int.TryParse(item.GetProviderId(Provider.Tmdb), out var tmdbId) ? tmdbId : null, item.GetProviderId(Provider.Imdb)),
        Series => new(item.Id, ReportedKind.Series, item.Name, item.ProductionYear, null, null, null, item.Id, null, null),
        Season season => new(item.Id, ReportedKind.Season, season.SeriesName, null, item.IndexNumber, null, null, season.SeriesId, null, null),
        Episode episode => new(item.Id, ReportedKind.Episode, episode.SeriesName, null, item.ParentIndexNumber, item.IndexNumber, item.Name,
            episode.SeriesId, null, null),
        _ => null,
    };

    [HttpGet("Movies/{tmdbId:int}")]
    public Task<IActionResult> GetMovie(int tmdbId) => Forward($"movies/{tmdbId}");

    /// <summary>The library's items for a movie, as far as this user may see them. Jellyfin's own API can't search by these IDs.</summary>
    [HttpGet("Library/{tmdbId:int}")]
    public Task<IEnumerable<Guid>> FindInLibrary(int tmdbId, string? imdbId) => FindInLibrary(BaseItemKind.Movie, Provider.Tmdb, tmdbId, imdbId);

    /// <summary>The same for a series.</summary>
    [HttpGet("Library/Series/{tvdbId:int}")]
    public Task<IEnumerable<Guid>> FindSeriesInLibrary(int tvdbId, string? imdbId) => FindInLibrary(BaseItemKind.Series, Provider.Tvdb, tvdbId, imdbId);

    private async Task<IEnumerable<Guid>> FindInLibrary(BaseItemKind kind, Provider provider, int id, string? imdbId)
    {
        var ids = new Dictionary<string, string> { [$"{provider}"] = $"{id}" };
        if (imdbId is not null) ids[nameof(Provider.Imdb)] = imdbId;
        return libraryManager
            .GetItemList(new InternalItemsQuery(await GetCaller()) { IncludeItemTypes = [kind], HasAnyProviderId = ids, Recursive = true })
            .Select(item => item.Id);
    }

    /// <summary>The admin API's paths consist of these characters only. Without dots and escapes, no path can lead out of it.</summary>
    [HttpGet(AdminPath)]
    [HttpPost(AdminPath)]
    [HttpPut(AdminPath)]
    [HttpPatch(AdminPath)]
    [Authorize(Policy = Policies.RequiresElevation)]
    public Task<IActionResult> Admin(string path) => Forward($"admin/{path}");

    /// <summary>Tests the values typed on the settings page, before they are saved.</summary>
    [HttpPost("Test")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ConnectionTest> Test(PluginConfiguration configuration)
    {
        try
        {
            using var response = await Send(configuration, HttpMethod.Get, "/api/requests?lang=en");
            return response.StatusCode switch
            {
                HttpStatusCode.OK => ConnectionTest.Connected,
                HttpStatusCode.Unauthorized => ConnectionTest.WrongSecret,
                _ => ConnectionTest.Unreachable,
            };
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            return ConnectionTest.Unreachable;
        }
    }

    /// <summary>Passes the call and its answer through unchanged. Bodies are never logged: they can contain passwords.</summary>
    /// <param name="content">Instead of the call's own body.</param>
    private async Task<IActionResult> Forward(string path, HttpContent? content = null)
    {
        if (content is null && Request.HasJsonContentType())
            content = new StreamContent(Request.Body) { Headers = { ContentType = new("application/json") } };
        try
        {
            using var response = await Send(
                Plugin.Instance.Configuration, new HttpMethod(Request.Method), $"/api/{path}{Request.QueryString}", content);
            // This is about the plugin's secret. The browser would take it for a problem with the user's own login.
            if (response.StatusCode == HttpStatusCode.Unauthorized) throw new HttpRequestException("wrong secret");
            return new ContentResult
            {
                StatusCode = (int)response.StatusCode,
                ContentType = response.Content.Headers.ContentType?.ToString(),
                Content = await response.Content.ReadAsStringAsync(HttpContext.RequestAborted),
            };
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            logger.LogWarning("The Hopparr container did not answer {Method} {Path}: {Reason}", Request.Method, path, exception.Message);
            return StatusCode(StatusCodes.Status502BadGateway);
        }
    }

    private async Task<HttpResponseMessage> Send(PluginConfiguration configuration, HttpMethod method, string path, HttpContent? content = null)
    {
        var caller = await GetCaller();
        using var message = new HttpRequestMessage(method, configuration.ContainerUrl.TrimEnd('/') + path) { Content = content };
        message.Headers.Add(HopparrHeaders.Secret, configuration.Secret);
        message.Headers.Add(HopparrHeaders.UserId, caller.Id.ToString());
        message.Headers.Add(HopparrHeaders.IsAdmin, caller.HasPermission(PermissionKind.IsAdministrator) ? "true" : "false");
        return await httpClientFactory.CreateClient(NamedClient.Default).SendAsync(message, HttpContext.RequestAborted);
    }

    private async Task<User> GetCaller() => (await authorizationContext.GetAuthorizationInfo(HttpContext)).User
        ?? throw new SecurityException("Hopparr needs a logged-in user, not an API key.");

    /// <summary>No answer, or an address that is not a URL.</summary>
    private static bool IsConnectionFailure(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException
            or UriFormatException or InvalidOperationException or NotSupportedException;
}
