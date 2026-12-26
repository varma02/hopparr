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
    [InlineData("GET", "requests?lang=hu&finished=50")]
    [InlineData("POST", "requests/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/approve?lang=hu")]
    [InlineData("POST", "requests/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/deny?lang=hu")]
    [InlineData("POST", "requests/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/allow?lang=hu")]
    [InlineData("POST", "requests/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/pause?lang=hu")]
    [InlineData("POST", "requests/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/resume?lang=hu")]
    [InlineData("POST", "requests/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/stop?lang=hu", """{"deleteFiles":true}""")]
    [InlineData("GET", "reports?closed=50")]
    [InlineData("POST", "reports/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/resolve?lang=hu")]
    [InlineData("POST", "reports/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/ignore?lang=hu")]
    [InlineData("GET", "movies?q=x")]
    [InlineData("GET", "movies/100/releases")]
    [InlineData("GET", "downloads")]
    [InlineData("GET", "downloads/abc/videos")]
    [InlineData("POST", "movies/100/import?lang=hu", """{"hash":"1","path":"x"}""")]
    [InlineData("POST", "movies/100/download?lang=hu", """{"torrentId":"1","name":"x"}""")]
    [InlineData("GET", "settings")]
    [InlineData("GET", "users/limits")]
    [InlineData("PUT", "users/limits", """{"movies":{"global":null,"users":[]},"series":{"global":null,"users":[{"userId":"7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11","mode":"Unlimited","limit":null}]}}""")]
    [InlineData("GET", "site")]
    [InlineData("POST", "site/login", """{"twoFactorCode":"1"}""")]
    [InlineData("POST", "discord/test")]
    [InlineData("PUT", "site/credentials", """{"userName":"a","password":"b"}""")]
    [InlineData("GET", "discord")]
    [InlineData("PUT", "discord", """{"webhookUrl":null}""")]
    [InlineData("GET", "library")]
    [InlineData("GET", "library/movies")]
    [InlineData("GET", "library/movies/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/versions/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/deletion")]
    [InlineData("POST", "library/movies/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/versions/7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11/deletion", """{"linkTarget":null,"torrents":[],"otherLinks":[]}""")]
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
    public async Task Users_list_only_their_own_requests_without_torrent_or_failure()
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
        Assert.Equal(created with { IsMine = false }, await other.GetFromJsonAsync<RequestView>($"/api/requests/{created.Id}?lang=hu"));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.RequestNotFound, await other.GetAsync($"/api/requests/{Guid.NewGuid()}?lang=hu"));

        var seenByAdmin = Assert.Single((await admin.GetFromJsonAsync<AdminRequests>("/api/admin/requests?lang=hu&finished=0"))!.Requests);
        Assert.Equal(("Kovács_Béla", "Some.Movie.2020.720p.BluRay.x264.HUN.ENG-A"), (Assert.Single(seenByAdmin.Requesters).UserName, seenByAdmin.TorrentName));
    }

    [Fact]
    public async Task A_second_user_can_join_a_request_and_only_admins_see_who_did()
    {
        server.Services.UserNames[OtherUser.UserId] = "Anna";
        using var user = Client(User);
        using var other = Client(OtherUser);
        using var admin = Client(Admin);
        var created = await ReadAsync<RequestView>(await user.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId)));
        Assert.True(created.IsMine);

        Assert.False(Assert.Single((await other.GetFromJsonAsync<MovieResult[]>("/api/search?q=a&lang=hu"))!).Request!.IsMine);
        var joined = await ReadAsync<RequestView>(await other.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId)));

        Assert.Equal((created.Id, true), (joined.Id, joined.IsMine));
        Assert.Equal(joined, await other.GetFromJsonAsync<RequestView>($"/api/requests/{created.Id}?lang=hu"));
        foreach (var client in new[] { user, other })
        {
            var list = await client.GetStringAsync("/api/requests?lang=hu");
            Assert.Contains(created.Id.ToString(), list);
            Assert.DoesNotContain("Anna", list);
            Assert.DoesNotContain("Kov", list);
            Assert.DoesNotContain(User.UserId.ToString(), list);
        }
        var seenByAdmin = Assert.Single((await admin.GetFromJsonAsync<AdminRequests>("/api/admin/requests?lang=hu&finished=0"))!.Requests);
        Assert.Equal([new(User.UserId, "Kovács_Béla"), new Requester(OtherUser.UserId, "Anna")], seenByAdmin.Requesters);
        Assert.False(seenByAdmin.Request.IsMine);
    }

    [Fact]
    public async Task Admins_get_finished_requests_in_parts_and_all_others_at_once()
    {
        for (var id = 200; id < 206; id++)
        {
            server.Services.AddMovie(id, $"Film {id}");
            await server.Requests.CreateAsync(id, Admin, default);
            server.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        foreach (var request in server.Store.GetAll())
        {
            if (request.Movie.TmdbId == 200) continue; // Not found, so it is open.
            if (request.Movie.TmdbId == 202) server.Store.TrySave(request with { Status = RequestStatus.Ready });
            else server.Requests.Deny(request.Id, null);
            if (request.Movie.TmdbId is 203 or 204) server.Requests.Allow(request.Id);
        }
        using var admin = Client(Admin);

        Assert.Equal("205 201 200 +", await SeenAsync(0));
        Assert.Equal("205 204 203 201 200 +", await SeenAsync(2));
        Assert.Equal("205 204 203 202 201 200", await SeenAsync(3));
        server.Clock.Advance(TimeSpan.FromDays(90)); // The denials are over.
        Assert.Equal("205 200 +", await SeenAsync(1));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.GetAsync("/api/admin/requests?finished=-1"));

        async Task<string> SeenAsync(int finished)
        {
            var (requests, hasMore) = (await admin.GetFromJsonAsync<AdminRequests>($"/api/admin/requests?finished={finished}"))!;
            return string.Join(' ', requests.Select(r => r.Request.TmdbId)) + (hasMore ? " +" : "");
        }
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
        server.Accounts.SaveSite("ncore", new SiteCredentials("me", "password"));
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
        var changed = new ServerSettings(profile, new RequestLimit(5, 7), RetryHours: 2, AlertLanguage: "en", DenialDays: null, WatchablePercent: null);
        await ReadAsync<ServerSettings>(await client.PatchAsJsonAsync("/api/admin/settings", changed));
        Assert.Equal(
            JsonSerializer.Serialize(changed),
            JsonSerializer.Serialize(await client.GetFromJsonAsync<ServerSettings>("/api/admin/settings")));

        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput,
            await client.PatchAsJsonAsync("/api/admin/settings", changed with { RetryHours = 0 }));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput,
            await client.PatchAsJsonAsync("/api/admin/settings", changed with { AlertLanguage = "xx" }));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput,
            await client.PatchAsJsonAsync("/api/admin/settings", changed with { DenialDays = -1 }));
        foreach (var percent in new[] { 0, 100 })
        {
            await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput,
                await client.PatchAsJsonAsync("/api/admin/settings", changed with { WatchablePercent = percent }));
        }

        await client.PostAsync("/api/admin/discord/test", null);
        Assert.Contains("messages work", Assert.Single(server.Services.DiscordMessages));
    }

    [Fact]
    public async Task Only_the_requesters_and_admins_see_why_a_request_was_denied()
    {
        using var user = Client(User);
        using var other = Client(OtherUser);
        using var admin = Client(Admin);
        var created = await ReadAsync<RequestView>(await user.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId)));
        var deny = $"/api/admin/requests/{created.Id}/deny";

        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.PostAsJsonAsync(deny, new DenyRequest(new string('x', 501))));
        var denied = await ReadAsync<AdminRequestView>(await admin.PostAsJsonAsync(deny, new DenyRequest(" Túl <b>hosszú</b> ")));

        Assert.Equal((RequestStatus.Denied, "Túl <b>hosszú</b>"), (denied.Request.Status, denied.Request.DenialReason));
        Assert.Equal("Túl <b>hosszú</b>", Assert.Single((await user.GetFromJsonAsync<RequestView[]>("/api/requests"))!).DenialReason);
        Assert.Null((await other.GetFromJsonAsync<RequestView>($"/api/requests/{created.Id}"))!.DenialReason);

        // Everyone sees that it can't be requested, and until when.
        var found = Assert.Single((await other.GetFromJsonAsync<MovieResult[]>("/api/search?q=a"))!).Request;
        Assert.Equal((created.Id, new RequestBlock(server.Clock.GetUtcNow().AddDays(90)), null), (found!.Id, found.Block, found.DenialReason));
        var refused = await other.PostAsJsonAsync("/api/requests", new CreateRequest(MovieId));
        Assert.Equal((HttpStatusCode.Conflict, new RequestRefusal(RefusalReason.Denied)),
            (refused.StatusCode, await refused.Content.ReadFromJsonAsync<RequestRefusal>()));
        await admin.PatchAsJsonAsync("/api/admin/settings", ServerSettings.Default with { DenialDays = 0 });
        Assert.Null(Assert.Single((await other.GetFromJsonAsync<MovieResult[]>("/api/search?q=a"))!).Request);
    }

    [Fact]
    public async Task Any_movie_can_be_shown_and_found_by_its_IMDb_ID()
    {
        server.Services.AddMovie(101, "Megvan");
        server.Services.Library.Add(101);
        using var client = Client(User);
        await client.PostAsJsonAsync("/api/requests", new CreateRequest(MovieId));

        var movie = (await client.GetFromJsonAsync<MovieResult>($"/api/movies/{MovieId}?lang=en"))!;
        Assert.Equal(("Iron Meadow", "In English.", "tt0000100", RequestStatus.NotFound), (movie.Title, movie.Overview, movie.ImdbId, movie.Request?.Status));
        var hungarian = (await client.GetFromJsonAsync<MovieResult>("/api/movies/101?lang=hu"))!;
        Assert.Equal(("Megvan", null, null), (hungarian.Title, hungarian.Overview, hungarian.Request));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.MovieNotFound, await client.GetAsync("/api/movies/999"));

        Assert.Equal(movie, Assert.Single((await client.GetFromJsonAsync<MovieResult[]>("/api/search?q=tt0000100&lang=en"))!));
        Assert.Empty((await client.GetFromJsonAsync<MovieResult[]>("/api/search?q=tt0000101"))!); // In the library.
        Assert.Empty((await client.GetFromJsonAsync<MovieResult[]>("/api/search?q=tt0000999"))!); // Unknown.
    }

    [Theory]
    [InlineData(true, 1, null, null, null)]
    [InlineData(true, 0, 0.0, 10.0, 10.0)]
    [InlineData(true, 0, 10.0, 10.0, 12.0)]
    [InlineData(false, -1, null, null, null)]
    [InlineData(false, 0, -1.0, null, null)]
    [InlineData(false, 0, null, -1.0, null)]
    [InlineData(false, 0, null, 0.0, null)]
    [InlineData(false, 0, 11.0, 10.0, 12.0)]
    [InlineData(false, 0, null, null, 12.0)]
    [InlineData(false, 0, null, 10.0, 9.0)]
    public async Task A_profile_must_not_contradict_itself(bool isValid, int minSeeders, double? min, double? max, double? lastResort)
    {
        var quality = new AllowedQuality(Quality.BluRay720, min, max, lastResort);

        await SavesAsync(isValid, QualityProfile.Default with { MinSeeders = minSeeders, Qualities = [new(Quality.WebDl720), quality] });
    }

    [Fact]
    public async Task A_profile_must_not_list_a_quality_twice() =>
        await SavesAsync(false, QualityProfile.Default with { Qualities = [new(Quality.WebDl720), new(Quality.WebDl720, MaxGiB: 5)] });

    private async Task SavesAsync(bool isValid, QualityProfile profile)
    {
        using var client = Client(Admin);
        var response = await client.PatchAsJsonAsync("/api/admin/settings", ServerSettings.Default with { Profile = profile });

        if (isValid)
            await ReadAsync<ServerSettings>(response);
        else
            await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, response);
    }

    [Fact]
    public async Task Users_see_how_much_they_can_still_request()
    {
        using var client = Client(User);
        server.Settings.Update(settings => settings with { GlobalSeriesLimit = new RequestLimit(3, 14) });
        Assert.Equal(new RequestQuotas(new(false, null, 0), new(false, new RequestLimit(3, 14), 3)), await Quota());

        server.LimitMovies(new UserLimit(User.UserId, UserLimitMode.Custom, new RequestLimit(2, 7)));
        await client.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId));
        Assert.Equal(new RequestQuota(false, new RequestLimit(2, 7), 1), (await Quota()).Movies);

        // One that waits for an approval counts, too, but nothing is below zero.
        server.LimitMovies(new UserLimit(User.UserId, UserLimitMode.Custom, new RequestLimit(0, 7)));
        Assert.Equal(0, (await Quota()).Movies.Left);

        server.LimitMovies(new UserLimit(User.UserId, UserLimitMode.Custom, new RequestLimit(2, 7)));
        server.Clock.Advance(TimeSpan.FromDays(8));
        Assert.Equal(2, (await Quota()).Movies.Left);

        server.LimitMovies(new UserLimit(User.UserId, UserLimitMode.Blocked, null));
        Assert.Equal(new RequestQuota(true, null, 0), (await Quota()).Movies);

        async Task<RequestQuotas> Quota() => (await client.GetFromJsonAsync<RequestQuotas>("/api/quota"))!;
    }

    [Fact]
    public async Task Admins_have_no_quota()
    {
        server.Settings.Update(settings => settings with { GlobalLimit = new RequestLimit(1, 7) });
        using var client = Client(Admin);
        Assert.Equal(new RequestQuota(false, null, 0), (await client.GetFromJsonAsync<RequestQuotas>("/api/quota"))!.Movies);
    }

    [Fact]
    public async Task A_user_can_get_an_own_limit_and_go_back_to_the_global_one()
    {
        using var client = Client(Admin);
        const string path = "/api/admin/users/limits";
        var custom = new UserLimit(User.UserId, UserLimitMode.Custom, new RequestLimit(1, 30));
        var global = new RequestLimit(5, 7);
        RequestLimits Movies(params UserLimit[] users) => new(new(global, users), new(null, []));

        Assert.Equal([custom], (await ReadAsync<RequestLimits>(await client.PutAsJsonAsync(path, Movies(custom)))).Movies.Users);
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await client.PutAsJsonAsync(path, Movies(custom with { Limit = null })));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await client.PutAsJsonAsync(path, Movies(custom, custom)));
        // Who is not mentioned keeps the own limit.
        var other = new UserLimit(OtherUser.UserId, UserLimitMode.Blocked, null);
        Assert.Equal(2, (await ReadAsync<RequestLimits>(await client.PutAsJsonAsync(path, Movies(other)))).Movies.Users.Count);
        var saved = await ReadAsync<RequestLimits>(await client.PutAsJsonAsync(path, Movies(new UserLimit(User.UserId, UserLimitMode.Global, null))));
        Assert.Equal((global, null, other), (saved.Movies.Global, saved.Series.Global, Assert.Single(saved.Movies.Users)));
        Assert.Equal(global, (await client.GetFromJsonAsync<ServerSettings>("/api/admin/settings"))!.GlobalLimit);
    }

    [Fact]
    public async Task Only_the_settings_that_are_sent_change()
    {
        using var client = Client(Admin);
        const string path = "/api/admin/settings";

        await ReadAsync<ServerSettings>(await client.PatchAsJsonAsync(path, new { retryHours = 3 }));
        var saved = await ReadAsync<ServerSettings>(await client.PatchAsJsonAsync(path, new { denialDays = (int?)null }));

        Assert.Equal(JsonSerializer.Serialize(ServerSettings.Default with { RetryHours = 3, DenialDays = null }), JsonSerializer.Serialize(saved));
        foreach (object wrong in new object[] { new { unknown = 1 }, new { retryHours = "often" }, new { retryHours = (int?)null }, new { profile = (object?)null } })
            await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await client.PatchAsJsonAsync(path, wrong));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await client.PatchAsJsonAsync(path, new { denialDays = 5, retryHours = 0 }));
        Assert.Null((await client.GetFromJsonAsync<ServerSettings>(path))!.DenialDays);
    }

    [Fact]
    public async Task Manual_search_shows_every_release_with_its_rejections()
    {
        server.Site.AddBadRelease(FakeServices.ImdbId(MovieId));
        server.Site.AddGoodRelease(FakeServices.ImdbId(MovieId));
        using var client = Client(Admin);

        var releases = (await client.GetFromJsonAsync<MovieReleaseView[]>($"/api/admin/movies/{MovieId}/releases"))!;

        Assert.Equal(["good", "bad"], releases.Select(r => r.Release.TorrentId));
        Assert.Empty(releases[0].Release.Rejections);
        Assert.NotEmpty(releases[1].Release.Rejections);
        Assert.Equal("https://site.example/bad", releases[1].Release.DetailsUrl.ToString());
    }

    [Fact]
    public async Task Manual_search_reads_the_languages_of_all_releases_once_a_day()
    {
        for (var i = 0; i < 20; i++) server.Site.Add(FakeServices.ImdbId(MovieId), $"{i}", $"Some.Movie.2020.720p.BluRay.x264.HUN-{i}");
        server.Site.TechInfo["19"] = new TechInfo(new HashSet<string> { "hu", "en" }, new HashSet<string> { "de" }, 1280, 720);
        server.Site.TechInfo["18"] = new TechInfo(new HashSet<string>(), new HashSet<string>(), 1280, 720);
        using var client = Client(Admin);

        var releases = (await client.GetFromJsonAsync<MovieReleaseView[]>($"/api/admin/movies/{MovieId}/releases"))!;

        var read = Assert.Single(releases, r => !r.Release.IsAudioGuessed).Release;
        Assert.Equal(("19", "hu en", "de"), (read.TorrentId, string.Join(' ', read.AudioLanguages), string.Join(' ', read.SubtitleLanguages)));
        Assert.Equal(20, server.Site.TechInfoFetches);
        await client.GetStringAsync($"/api/admin/movies/{MovieId}/releases");
        Assert.Equal(20, server.Site.TechInfoFetches);
    }

    [Fact]
    public async Task Manual_search_for_a_text_finds_releases_that_are_not_marked_as_the_movie()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(MovieId));
        server.Site.Add(null, "odd", "Vasret 1080p");
        using var client = Client(Admin);

        var release = Assert.Single((await client.GetFromJsonAsync<MovieReleaseView[]>($"/api/admin/movies/{MovieId}/releases?q=Vasret%201"))!).Release;
        Assert.Equal(("odd", "Vasret 1", 0), (release.TorrentId, server.Site.LastText, server.Site.Searches));
        Assert.Contains(RejectionReason.WrongMovie, release.Rejections);

        await client.PostAsJsonAsync($"/api/admin/movies/{MovieId}/download", new DownloadRelease(release.TorrentId, release.Name));
        var found = (await client.GetFromJsonAsync<MovieReleaseView[]>($"/api/admin/movies/{MovieId}/releases?q=Vas"))!;
        Assert.True(Assert.Single(found).Release.IsDownloading);
        Assert.False(Assert.Single((await client.GetFromJsonAsync<MovieReleaseView[]>($"/api/admin/movies/{MovieId}/releases?q="))!).Release.IsDownloading);
    }

    [Fact]
    public async Task Admins_find_movies_that_users_do_not()
    {
        server.Services.AddMovie(101, "Csak moziban", cinema: "2025-12-01", homeRelease: null);
        server.Services.AddMovie(102, "Megvan");
        server.Services.Library.Add(102);
        using var client = Client(Admin);

        var movies = (await client.GetFromJsonAsync<AdminMovie[]>("/api/admin/movies?q=a&lang=hu"))!;
        Assert.Equal([(100, false), (101, false), (102, true)], movies.Select(m => (m.TmdbId, m.IsInLibrary)));
        Assert.Equal(
            new AdminMovie(101, "tt0000101", "Csak moziban", "Eredeti cím", 2025, "https://image.tmdb.org/t/p/w342/poster.jpg", false),
            Assert.Single((await client.GetFromJsonAsync<AdminMovie[]>("/api/admin/movies?q=tt0000101&lang=hu"))!));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await client.GetAsync("/api/admin/movies?q="));
    }

    [Fact]
    public async Task A_download_is_controlled_and_an_imported_file_picked_in_the_panel()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(MovieId));
        using var admin = Client(Admin);
        using var user = Client(User);
        var request = await ReadAsync<RequestView>(await user.PostAsJsonAsync("/api/requests", new CreateRequest(MovieId)));
        var path = $"/api/admin/requests/{request.Id}";

        Assert.True((await ReadAsync<AdminRequestView>(await admin.PostAsync($"{path}/pause", null))).Request.IsPaused);
        var resumed = await ReadAsync<AdminRequestView>(await admin.PostAsync($"{path}/resume", null));
        Assert.Equal((false, FakeServices.HashOf("good"), 0L, false), (resumed.Request.IsPaused, resumed.TorrentHash, resumed.SizeBytes, resumed.IsExtra));
        Assert.Equal(RequestStatus.Stopped, (await ReadAsync<AdminRequestView>(await admin.PostAsJsonAsync($"{path}/stop", new StopDownload(DeleteFiles: true)))).Request.Status);
        await ErrorAsync(HttpStatusCode.Conflict, ErrorCode.WrongStatus, await admin.PostAsJsonAsync($"{path}/stop", new StopDownload(DeleteFiles: true)));
        await ErrorAsync(HttpStatusCode.Conflict, ErrorCode.WrongStatus, await admin.PostAsync($"{path}/allow", null));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.RequestNotFound, await admin.PostAsJsonAsync($"/api/admin/requests/{Guid.NewGuid()}/stop", new StopDownload(DeleteFiles: true)));

        server.Services.Torrents.Add(new FakeTorrent("old", server.Folders.Downloads) { AddedOn = 1 });
        var torrent = new FakeTorrent("new", server.Folders.Downloads) { AddedOn = 2, State = "stalledUP" };
        server.Services.Torrents.Add(torrent);
        server.AddFile(torrent, "a.mkv", megabytes: 10);
        server.AddFile(torrent, "b.avi", megabytes: 20);
        server.AddFile(torrent, "c.srt");
        Assert.Equal(
            [new("new", "Torrent new", 130_000_000, 1), new DownloadView("old", "Torrent old", 0, 0.25)],
            (await admin.GetFromJsonAsync<DownloadView[]>("/api/admin/downloads"))!);
        Assert.Equal(
            [new("b.avi", 20_000_000), new DownloadedVideo("a.mkv", 10_000_000)],
            (await admin.GetFromJsonAsync<DownloadedVideo[]>("/api/admin/downloads/new/videos"))!);
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.GetAsync("/api/admin/downloads/gone/videos"));

        var imported = await ReadAsync<AdminRequestView>(
            await admin.PostAsJsonAsync($"/api/admin/movies/{MovieId}/import", new ImportVideo("new", "a.mkv")));
        Assert.Equal((request.Id, "new"), (imported.Request.Id, imported.TorrentHash));
        Assert.Contains(server.Folders.LibraryFiles(), f => f.EndsWith("[imdbid-tt0000100].mkv"));
    }

    [Fact]
    public async Task Everyone_sees_which_downloads_can_be_watched()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(MovieId));
        using var user = Client(User);
        using var other = Client(OtherUser);
        var request = await ReadAsync<RequestView>(await user.PostAsJsonAsync("/api/requests", new CreateRequest(MovieId)));
        Assert.Equal("[]", await other.GetStringAsync("/api/downloads"));

        server.AddFile(server.Services.Torrents.Single(), "movie.mkv", progress: 0.5);
        server.Services.Library.Add(MovieId);
        await PassUntilAsync(() => server.Store.Find(request.Id)!.IsWatchable);

        var watchable = Assert.Single((await other.GetFromJsonAsync<RequestView[]>("/api/downloads?lang=hu"))!);
        Assert.Equal((request.Id, "Vasrét", true, 0L, false), (watchable.Id, watchable.Title, watchable.IsWatchable, watchable.WaitSeconds, watchable.IsMine));

        // Another version is no reason to warn, because the movie has a complete one then.
        using var admin = Client(Admin);
        var extra = await ReadAsync<AdminRequestView>(await admin.PostAsJsonAsync($"/api/admin/movies/{MovieId}/download", new DownloadRelease("other", "x")));
        server.AddFile(server.Services.Torrents[^1], "other.mkv", progress: 0.5);
        await PassUntilAsync(() => server.Store.Find(extra.Request.Id)!.IsWatchable);
        Assert.Equal(request.Id, Assert.Single((await other.GetFromJsonAsync<RequestView[]>("/api/downloads"))!).Id);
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
        await PassUntilAsync(() => !server.Services.DiscordMessages.IsEmpty);

        var message = JsonDocument.Parse(Assert.Single(server.Services.DiscordMessages)).RootElement;
        Assert.Contains("nem találtam megfelelő kiadást", message.GetProperty("content").GetString());
        Assert.Empty(message.GetProperty("allowed_mentions").GetProperty("parse").EnumerateArray());
    }

    [Fact]
    public async Task Site_credentials_are_write_only_and_used_by_the_next_login()
    {
        using var client = Client(Admin);
        await ErrorAsync(HttpStatusCode.Conflict, ErrorCode.SiteCredentialsMissing,
            await client.PostAsJsonAsync("/api/admin/site/login", new SiteLogin("1")));
        Assert.Equal(new SiteView("ncore", SiteStatus.Ok, null), await client.GetFromJsonAsync<SiteView>("/api/admin/site"));

        var saved = await client.PutAsJsonAsync("/api/admin/site/credentials", new SiteCredentials("me", "pass-word"));
        Assert.Equal("""{"id":"ncore","status":"Ok","userName":"me"}""", await saved.Content.ReadAsStringAsync());
        Assert.Equal(0, server.Site.Logins);
        await client.PatchAsJsonAsync("/api/admin/settings", ServerSettings.Default);

        await ReadAsync<SiteView>(await client.PostAsJsonAsync("/api/admin/site/login", new SiteLogin("1")));
        Assert.Equal(new SiteCredentials("me", "pass-word"), server.Site.UsedCredentials);
        Assert.DoesNotContain("pass-word", await client.GetStringAsync("/api/admin/site"));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput,
            await client.PutAsJsonAsync("/api/admin/site/credentials", new SiteCredentials("me", "")));
    }

    [Theory]
    [InlineData("http://discord.com/api/webhooks/1/token")]
    [InlineData("https://discord.com.evil.example/api/webhooks/1/token")]
    [InlineData("https://user@discord.com/api/webhooks/1/token")]
    [InlineData("https://discord.com:8443/api/webhooks/1/token")]
    [InlineData("https://discord.com/api/webhooks/1")]
    [InlineData("https://discord.com/channels/1/2/3")]
    [InlineData("discord")]
    public async Task Only_a_Discord_webhook_is_accepted(string address)
    {
        using var client = Client(Admin);

        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput,
            await client.PutAsJsonAsync("/api/admin/discord", new DiscordSettings(address)));
    }

    [Fact]
    public async Task The_webhook_is_write_only_and_alerts_wait_for_it()
    {
        server.Services.AddMovie(101, "Második");
        using var client = Client(Admin);
        var removed = await client.PutAsJsonAsync("/api/admin/discord", new DiscordSettings(null));
        Assert.Equal("""{"isWebhookSet":false}""", await removed.Content.ReadAsStringAsync());
        await ErrorAsync(HttpStatusCode.Conflict, ErrorCode.DiscordWebhookMissing, await client.PostAsync("/api/admin/discord/test", null));

        await client.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(MovieId));
        var outdated = await ReadAsync<RequestView>(await client.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(101)));
        await client.PostAsync($"/api/admin/requests/{outdated.Id}/deny", null);
        server.Clock.Advance(TimeSpan.FromMinutes(1));

        var set = await client.PutAsJsonAsync("/api/admin/discord", new DiscordSettings("https://discord.com/api/webhooks/1/token"));
        Assert.Equal("""{"isWebhookSet":true}""", await set.Content.ReadAsStringAsync());
        await PassUntilAsync(() => !server.Services.DiscordMessages.IsEmpty);
        Assert.Contains("Vasr", Assert.Single(await server.AlertsAsync()));
    }

    [Fact]
    public void Only_the_owner_can_read_the_database()
    {
        var files = Directory.GetFiles(server.DataFolder, "hopparr.db*");

        Assert.True(files.Length >= 2);
        if (OperatingSystem.IsWindows()) return;
        foreach (var file in files)
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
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
