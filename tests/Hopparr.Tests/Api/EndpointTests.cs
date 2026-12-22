using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hopparr.Server.Api;
using Hopparr.Server.Sites;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Api;

public sealed class EndpointTests : IAsyncLifetime
{
    private const int MovieId = 100;

    private readonly TestServer server = new();

    public Task InitializeAsync()
    {
        server.Services.AddMovie(MovieId, "Vasrét");
        return server.App.StartAsync();
    }

    public Task DisposeAsync() => server.DisposeAsync().AsTask();

    [Theory]
    [InlineData(null)]
    [InlineData("Secret")]
    [InlineData("secret2")]
    public async Task Every_call_needs_the_secret(string? secret)
    {
        using var client = Client(Admin);
        client.DefaultRequestHeaders.Remove(HopparrHeaders.Secret);
        if (secret is not null) client.DefaultRequestHeaders.Add(HopparrHeaders.Secret, secret);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        foreach (var path in new[] { "/api/requests?lang=hu", "/api/search?q=x&lang=hu", "/api/admin/settings", "/API/admin/site", "/api/x" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId))).StatusCode);
    }

    [Fact]
    public async Task A_call_without_a_user_is_refused()
    {
        using var client = Client(User);
        client.DefaultRequestHeaders.Remove(HopparrHeaders.UserId);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/requests?lang=hu")).StatusCode);
    }

    [Theory]
    [InlineData("GET", "requests?lang=hu")]
    [InlineData("POST", "requests/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/approve?lang=hu")]
    [InlineData("POST", "requests/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/deny?lang=hu")]
    [InlineData("GET", "movies/100/releases")]
    [InlineData("POST", "movies/100/download?lang=hu", """{"torrentId":"1","name":"x"}""")]
    [InlineData("GET", "settings")]
    [InlineData("GET", "users/limits")]
    [InlineData("PUT", "users/limits", """{"userId":"7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11","mode":"Unlimited","limit":null}""")]
    [InlineData("GET", "site")]
    [InlineData("POST", "site/login", """{"twoFactorCode":"1"}""")]
    [InlineData("POST", "discord/test")]
    [InlineData("GET", "library")]
    public async Task Admin_endpoints_refuse_users(string method, string path, string? body = null)
    {
        using var client = Client(User);
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/admin/{path}");
        if (body is not null) request.Content = new StringContent(body, new MediaTypeHeaderValue("application/json"));

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
        Assert.Equal(0, server.Site.Logins + server.Site.Searches);
        Assert.Empty(server.Services.DiscordMessages);
    }

    [Fact]
    public async Task Users_see_only_their_own_requests_without_torrent_or_failure()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(MovieId));
        using var user = Client(User);
        using var other = Client(OtherUser);
        using var admin = Client(Admin);

        var created = await ReadAsync<RequestView>(await user.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId)));
        Assert.Equal((RequestStatus.Downloading, 0.25, 600L, "Vasrét"), (created.Status, created.Progress, created.EtaSeconds, created.Title));

        var own = await user.GetStringAsync("/api/requests?lang=en");
        Assert.Contains("Iron Meadow", own);
        Assert.Equal(own, await user.GetStringAsync("/api/requests"));
        Assert.DoesNotContain("BluRay", own);
        Assert.DoesNotContain("torrent", own, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("failure", own, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("[]", await other.GetStringAsync("/api/requests?lang=hu"));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.RequestNotFound, await other.GetAsync($"/api/requests/{created.Id}?lang=hu"));

        var seenByAdmin = Assert.Single((await admin.GetFromJsonAsync<AdminRequestView[]>("/api/admin/requests?lang=hu"))!);
        Assert.Equal(("Kovács_Béla", "Some.Movie.2020.720p.BluRay.x264.HUN.ENG-A"), (seenByAdmin.UserName, seenByAdmin.TorrentName));
    }

    [Fact]
    public async Task Search_hides_unreleased_movies_and_the_library_and_shows_requests()
    {
        server.Services.AddMovie(101, "Csak moziban", cinema: "2025-12-01", homeRelease: null);
        server.Services.AddMovie(102, "Megvan");
        server.Services.AddMovie(103, "Szabad");
        server.Services.Library.Add(102);
        using var client = Client(User);
        await client.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId));

        var results = (await client.GetFromJsonAsync<MovieResult[]>("/api/search?q=a&lang=hu"))!;

        Assert.Equal([(MovieId, RequestStatus.NotFound), (103, null)], results.Select(r => (r.TmdbId, r.Request?.Status)));
        Assert.Equal("tt0000100", results[0].ImdbId);
    }

    [Fact]
    public async Task A_refused_request_is_a_conflict_with_the_reason()
    {
        server.Services.Library.Add(MovieId);
        using var client = Client(User);

        var response = await client.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("""{"reason":"AlreadyInLibrary"}""", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Errors_are_typed()
    {
        using var client = Client(Admin);
        server.Site.LoginFailure = new SiteLoginRejectedException("ncore");
        await ErrorAsync(HttpStatusCode.UnprocessableEntity, ErrorCode.SiteLoginRejected,
            await client.PostAsJsonAsync("/api/admin/site/login", new SiteLogin("1")));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.MovieNotFound,
            await client.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(999)));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput,
            await client.PostAsJsonAsync("/api/requests?lang=hu", new { }));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await client.GetAsync("/api/search?lang=hu"));

        server.Services.Down.Add("api.themoviedb.org");
        await ErrorAsync(HttpStatusCode.ServiceUnavailable, ErrorCode.ServiceUnavailable, await client.GetAsync("/api/search?q=x&lang=hu"));
    }

    [Fact]
    public async Task Every_preference_can_be_changed()
    {
        using var client = Client(Admin);
        var settings = (await client.GetFromJsonAsync<ServerSettings>("/api/admin/settings"))!;
        Assert.Equal(6, settings.RetryHours);

        var profile = new QualityProfile(
            Qualities: [new AllowedQuality(Quality.Remux2160, MinGiB: 1.5)],
            LanguageTiers: [new LanguageTier(["en"], ["hu"])],
            MinSeeders: 3,
            PreferredWords: ["atmos"],
            BlockedWords: ["cam"]);
        var changed = new ServerSettings(profile, new RequestLimit(5, 7), RetryHours: 2);
        await ReadAsync<ServerSettings>(await client.PutAsJsonAsync("/api/admin/settings", changed));
        Assert.Equal(
            JsonSerializer.Serialize(changed),
            JsonSerializer.Serialize(await client.GetFromJsonAsync<ServerSettings>("/api/admin/settings")));

        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput,
            await client.PutAsJsonAsync("/api/admin/settings", changed with { RetryHours = 0 }));
    }

    [Fact]
    public async Task A_user_can_get_an_own_limit_and_go_back_to_the_global_one()
    {
        using var client = Client(Admin);
        const string path = "/api/admin/users/limits";
        var custom = new UserLimit(User.UserId, UserLimitMode.Custom, new RequestLimit(1, 30));

        Assert.Equal([custom], await ReadAsync<UserLimit[]>(await client.PutAsJsonAsync(path, custom)));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await client.PutAsJsonAsync(path, custom with { Limit = null }));
        var global = new UserLimit(User.UserId, UserLimitMode.Global, null);
        Assert.Empty(await ReadAsync<UserLimit[]>(await client.PutAsJsonAsync(path, global)));
    }

    [Fact]
    public async Task Manual_search_shows_every_release_with_its_rejections()
    {
        server.Site.AddBadRelease(FakeServices.ImdbId(MovieId));
        server.Site.AddGoodRelease(FakeServices.ImdbId(MovieId));
        using var client = Client(Admin);

        var releases = (await client.GetFromJsonAsync<ReleaseView[]>($"/api/admin/movies/{MovieId}/releases"))!;

        Assert.Equal(["good", "bad"], releases.Select(r => r.TorrentId));
        Assert.Empty(releases[0].Rejections);
        Assert.NotEmpty(releases[1].Rejections);
        Assert.Equal("https://site.example/bad", releases[1].DetailsUrl.ToString());
    }

    [Fact]
    public async Task The_worker_sends_an_alert_once_even_when_Discord_asks_to_wait()
    {
        var tooMany = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        tooMany.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(20));
        server.Services.DiscordRefusals.Enqueue(tooMany);
        using var client = Client(User);
        await client.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId));

        await PassUntilAsync(() => server.Services.DiscordRefusals.IsEmpty);
        await PassUntilAsync(() => server.Alerts.Count == 0);

        var message = JsonDocument.Parse(Assert.Single(server.Services.DiscordMessages)).RootElement;
        Assert.Contains("nem találtam megfelelő kiadást", message.GetProperty("content").GetString());
        Assert.Empty(message.GetProperty("allowed_mentions").GetProperty("parse").EnumerateArray());
    }

    private HttpClient Client(Caller caller)
    {
        var client = new HttpClient { BaseAddress = new Uri(server.App.Urls.Single()) };
        client.DefaultRequestHeaders.Add(HopparrHeaders.Secret, "secret");
        client.DefaultRequestHeaders.Add(HopparrHeaders.UserId, caller.UserId.ToString("N")); // Jellyfin writes IDs without dashes.
        client.DefaultRequestHeaders.Add(HopparrHeaders.IsAdmin, caller.IsAdmin.ToString());
        return client;
    }

    /// <summary>Moves the clock in small steps while the worker runs beside the test.</summary>
    private async Task PassUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            server.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(20);
        }
        Assert.True(condition());
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task ErrorAsync(HttpStatusCode status, ErrorCode code, HttpResponseMessage response)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<ApiError>())!.Code);
    }
}
