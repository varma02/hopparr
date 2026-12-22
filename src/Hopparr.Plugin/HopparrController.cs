using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hopparr.Contracts;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Hopparr.Plugin;

public enum ConnectionTest
{
    Connected,
    WrongSecret,
    Unreachable,
}

/// <summary>Forwards the web client's calls to the container, on behalf of the logged-in user.</summary>
[ApiController]
[Authorize]
[Route("Hopparr")]
public sealed class HopparrController(
    IHttpClientFactory httpClientFactory,
    IAuthorizationContext authorizationContext,
    ILogger<HopparrController> logger) : ControllerBase
{
    [HttpGet("main.js")]
    [AllowAnonymous]
    [ResponseCache(Duration = 31536000)]
    public FileStreamResult GetScript() =>
        File(typeof(Plugin).Assembly.GetManifestResourceStream("main.js")!, "text/javascript");

    [HttpGet("Search")]
    public Task<ActionResult<IReadOnlyList<MovieResult>>> Search(string q, string lang) =>
        Forward<IReadOnlyList<MovieResult>>(HttpMethod.Get, $"/api/search?q={Uri.EscapeDataString(q)}&lang={Uri.EscapeDataString(lang)}");

    [HttpGet("Requests")]
    public Task<ActionResult<IReadOnlyList<RequestView>>> GetRequests(string lang) =>
        Forward<IReadOnlyList<RequestView>>(HttpMethod.Get, $"/api/requests?lang={Uri.EscapeDataString(lang)}");

    [HttpGet("Requests/{id:guid}")]
    public Task<ActionResult<RequestView>> GetRequest(Guid id, string lang) =>
        Forward<RequestView>(HttpMethod.Get, $"/api/requests/{id}?lang={Uri.EscapeDataString(lang)}");

    [HttpPost("Requests")]
    public Task<ActionResult<RequestView>> CreateRequest(CreateRequest request) =>
        Forward<RequestView>(HttpMethod.Post, "/api/requests", JsonContent.Create(request));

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

    private async Task<ActionResult<T>> Forward<T>(HttpMethod method, string path, HttpContent? content = null)
    {
        try
        {
            using var response = await Send(Plugin.Instance.Configuration, method, path, content);
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                return Conflict(await response.Content.ReadFromJsonAsync<RequestRefusal>(HttpContext.RequestAborted));
            }

            response.EnsureSuccessStatusCode();
            return Ok(await response.Content.ReadFromJsonAsync<T>(HttpContext.RequestAborted));
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            logger.LogWarning("The Hopparr container did not answer {Method} {Path}: {Reason}", method, path, exception.Message);
            return StatusCode(StatusCodes.Status502BadGateway);
        }
    }

    private async Task<HttpResponseMessage> Send(PluginConfiguration configuration, HttpMethod method, string path, HttpContent? content = null)
    {
        var caller = (await authorizationContext.GetAuthorizationInfo(HttpContext)).User
            ?? throw new SecurityException("Hopparr needs a logged-in user, not an API key.");
        using var message = new HttpRequestMessage(method, configuration.ContainerUrl.TrimEnd('/') + path) { Content = content };
        message.Headers.Add(HopparrHeaders.Secret, configuration.Secret);
        message.Headers.Add(HopparrHeaders.UserId, caller.Id.ToString());
        message.Headers.Add(HopparrHeaders.IsAdmin, caller.HasPermission(PermissionKind.IsAdministrator) ? "true" : "false");
        return await httpClientFactory.CreateClient(NamedClient.Default).SendAsync(message, HttpContext.RequestAborted);
    }

    /// <summary>No answer, an error answer, an unreadable answer, or an address that is not a URL.</summary>
    private static bool IsConnectionFailure(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException or JsonException
            or UriFormatException or InvalidOperationException or NotSupportedException;
}
