using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hopparr.Server.Sites;
using Hopparr.Tests.Shows;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Api;

/// <summary>The endpoints of Series.cs and AdminSeries.cs, with the background worker running.</summary>
public sealed class SeriesEndpointTests : SeasonScenario
{
    private const string SomeId = "7e0d1b34-0b5f-4c3c-9d5f-2f7a4f2b8d11";

    [Theory]
    [InlineData("GET", "series/requests?lang=hu&finished=50")]
    [InlineData("POST", $"series/requests/{SomeId}/approve?lang=hu")]
    [InlineData("POST", $"series/requests/{SomeId}/deny?lang=hu")]
    [InlineData("POST", $"series/requests/{SomeId}/allow?lang=hu")]
    [InlineData("POST", $"series/requests/{SomeId}/pause?lang=hu")]
    [InlineData("POST", $"series/requests/{SomeId}/resume?lang=hu")]
    [InlineData("POST", $"series/requests/{SomeId}/stop?lang=hu", """{"deleteFiles":true}""")]
    [InlineData("GET", "series?q=show&lang=hu")]
    [InlineData("GET", "series/42/releases?season=1")]
    [InlineData("POST", "series/42/download?lang=hu", """{"season":1,"torrentId":"1","name":"x"}""")]
    [InlineData("GET", "downloads/abc/episodes")]
    [InlineData("GET", "series/42/episode-order")]
    [InlineData("PUT", "series/42/episode-order", """{"type":null}""")]
    [InlineData("POST", "series/42/import?lang=hu", """{"hash":"abc","season":1,"files":[{"path":"x","episode":1}]}""")]
    [InlineData("GET", "library/series")]
    [InlineData("GET", $"library/series/{SomeId}")]
    [InlineData("POST", $"library/series/{SomeId}/deletion-preview", $$"""{"versionIds":["{{SomeId}}"]}""")]
    [InlineData("POST", $"library/series/{SomeId}/deletion", $$"""{"versionIds":["{{SomeId}}"],"files":[],"torrents":[],"otherLinks":[]}""")]
    public async Task Admin_endpoints_refuse_users(string method, string path, string? body = null)
    {
        using var client = await ClientAsync(User);
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/admin/{path}");
        if (body is not null) request.Content = new StringContent(body, new MediaTypeHeaderValue("application/json"));

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
        Assert.Equal(0, Server.Site.Searches);
        Assert.Empty(Server.Services.Torrents);
    }

    [Fact]
    public async Task A_user_finds_a_series_requests_seasons_and_follows_them()
    {
        AddPack("both", 1, 2);
        AddBySonarr(3, 1, isLink: true);
        using var user = await ClientAsync(User);
        using var other = await ClientAsync(OtherUser);

        var found = Assert.Single((await user.GetFromJsonAsync<SeriesResult[]>("/api/series?q=show&lang=hu"))!);
        Assert.Equal((Id, Imdb, "A *sorozat*", "The Show", 2021, true), (found.TvdbId, found.ImdbId, found.Title, found.OriginalTitle, found.Year, found.IsInLibrary));
        var series = (await user.GetFromJsonAsync<SeriesView>($"/api/series/{Id}?lang=en"))!;
        Assert.Equal("The Show", series.Series.Title);
        Assert.Equal(
            [(1, 3, 3, 0, SeasonState.Requestable), (2, 3, 3, 0, SeasonState.Requestable), (3, 3, 1, 1, SeasonState.Requestable)],
            series.Seasons.Select(s => (s.Number, s.Episodes, s.Aired, s.InLibrary, s.State)));
        Assert.Equal(new DateTimeOffset(2021, 8, 2, 1, 0, 0, TimeSpan.Zero), series.Seasons[0].FirstAirsAt);
        Assert.All(series.Seasons, s => Assert.Null(s.Request));

        var created = await ReadAsync<SeasonRequestView[]>(await user.PostAsJsonAsync($"/api/series/{Id}/requests?lang=hu", new CreateSeasonRequests([1, 2, 3])));
        Assert.Equal([RequestStatus.Downloading, RequestStatus.Downloading, RequestStatus.Airing], created.Select(r => r.Status));
        Assert.Equal((0.25, 600L, true, false, null), (created[0].Progress, created[0].EtaSeconds, created[0].IsMine, created[0].IsPaused, created[0].NextAirsAt));
        Assert.Equal((SecondAirsAt, null), (created[2].NextAirsAt, created[2].Progress));

        Assert.Equal("[]", await other.GetStringAsync("/api/series/requests?lang=hu"));
        var seen = (await other.GetFromJsonAsync<SeriesView>($"/api/series/{Id}?lang=hu"))!.Seasons[0];
        Assert.Equal((SeasonState.Requested, created[0] with { IsMine = false }), (seen.State, seen.Request));
        Assert.Equal(created[1] with { IsMine = false }, await other.GetFromJsonAsync<SeasonRequestView>($"/api/series/requests/{created[1].Id}?lang=hu"));
        Assert.Equal([3, 2, 1], (await user.GetFromJsonAsync<SeasonRequestView[]>("/api/series/requests?lang=hu"))!.Select(r => r.Season));
        Assert.Equal("[]", await user.GetStringAsync("/api/series/downloads"));

        var own = await user.GetStringAsync("/api/series/requests?lang=hu");
        Assert.DoesNotContain("WEB-DL", own);
        Assert.DoesNotContain("torrent", own, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("failure", own, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Looking_at_a_series_again_and_again_costs_little()
    {
        AddPack("pack", 1, 1);
        using var user = await ClientAsync(User);
        await user.PostAsJsonAsync($"/api/series/{Id}/requests", new CreateSeasonRequests([1]));
        await user.GetAsync($"/api/series/{Id}");
        var searches = Server.Site.Searches;
        Server.Services.Calls.Clear();

        for (var i = 0; i < 5; i++) await user.GetAsync($"/api/series/{Id}");

        Assert.Equal(searches, Server.Site.Searches);
        Assert.Equal(Enumerable.Repeat("qbittorrent", 5), Server.Services.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Requests_are_shown_while_the_services_are_away(bool isStalled)
    {
        AddPack("pack", 1, 1);
        using var admin = await ClientAsync(Admin);
        await admin.PostAsJsonAsync($"/api/series/{Id}/requests", new CreateSeasonRequests([1]));
        await Server.RestartAsync();
        Server.Services.Down.UnionWith(["api4.thetvdb.com", "jellyfin", "qbittorrent"]);
        Server.Services.IsStalled = isStalled;
        using var again = await ClientAsync(Admin);

        var shown = Assert.Single((await again.GetFromJsonAsync<AdminSeasonRequests>("/api/admin/series/requests?finished=0"))!.Requests);
        Assert.Equal((RequestStatus.Downloading, "The Show", null), (shown.Request.Status, shown.Request.Title, shown.Request.Progress));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await again.GetAsync($"/api/series/{Id}")).StatusCode);
    }

    [Fact]
    public async Task What_cannot_be_requested_is_a_conflict_or_an_error()
    {
        foreach (var number in new[] { 1, 2, 3 }) AddBySonarr(1, number, isLink: true);
        using var user = await ClientAsync(User);

        var refused = await user.PostAsJsonAsync($"/api/series/{Id}/requests", new CreateSeasonRequests([1, 2]));
        Assert.Equal((HttpStatusCode.Conflict, """{"reason":"AlreadyInLibrary"}"""), (refused.StatusCode, await refused.Content.ReadAsStringAsync()));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await user.PostAsJsonAsync($"/api/series/{Id}/requests", new { }));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await user.GetAsync("/api/series?q=%20"));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.SeriesNotFound, await user.GetAsync("/api/series/7"));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.RequestNotFound, await user.GetAsync($"/api/series/requests/{SomeId}"));
        Assert.Equal("[]", await user.GetStringAsync("/api/series/requests"));
    }

    [Fact]
    public async Task A_slow_search_is_answered_after_5_seconds_and_goes_on()
    {
        AddPack("both", 1, 2);
        var siteAnswers = new TaskCompletionSource();
        Server.Site.Delay = siteAnswers.Task;
        using var user = await ClientAsync(User);
        var creating = user.PostAsJsonAsync($"/api/series/{Id}/requests", new CreateSeasonRequests([1, 2]));
        await WaitUntilAsync(() => Server.Site.Searches == 1);
        Server.Clock.Advance(TimeSpan.FromSeconds(4));
        await Task.Delay(50);
        Assert.False(creating.IsCompleted);
        Server.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.All(await ReadAsync<SeasonRequestView[]>(await creating), r => Assert.Equal(RequestStatus.Searching, r.Status));
        siteAnswers.SetResult();
        await WaitUntilAsync(() => Store.GetBySeries(Id).All(r => r.Status == RequestStatus.Downloading));
        Assert.Equal((1, 1), (Server.Site.Searches, Server.Services.Torrents.Count));
    }

    [Fact]
    public async Task An_admin_controls_a_request()
    {
        AddPack("both", 1, 2);
        using var user = await ClientAsync(User);
        using var admin = await ClientAsync(Admin);
        var id = (await ReadAsync<SeasonRequestView[]>(await user.PostAsJsonAsync($"/api/series/{Id}/requests", new CreateSeasonRequests([1]))))[0].Id;

        var seen = Assert.Single((await admin.GetFromJsonAsync<AdminSeasonRequests>("/api/admin/series/requests?lang=hu&finished=0"))!.Requests);
        Assert.Equal("Kovács_Béla", Assert.Single(seen.Requesters).UserName);
        var download = Assert.Single(seen.Downloads);
        Assert.Equal(($"The.Show.S01-S02.{Tags}", FakeServices.HashOf("both"), 300_000_000L, 0.25), (download.Name, download.Hash, download.SizeBytes, download.Progress));
        Assert.Equal([1, 2, 3], download.Episodes);
        Assert.Empty(seen.Missing);

        Assert.True((await PostAsync("pause")).Request.IsPaused);
        Assert.False((await PostAsync("resume")).Request.IsPaused);
        var stopped = await PostAsync("stop", new StopDownload(true));
        Assert.Equal((RequestStatus.Stopped, 3, 0), (stopped.Request.Status, stopped.Missing.Count, stopped.Downloads.Count));
        Assert.Equal(RequestStatus.Downloading, (await PostAsync("approve")).Request.Status);
        await ErrorAsync(HttpStatusCode.Conflict, ErrorCode.WrongStatus, await admin.PostAsync($"/api/admin/series/requests/{id}/approve", null));
        await PostAsync("stop", new StopDownload(false));
        var denied = await PostAsync("deny", new DenyRequest("Nem"));
        Assert.Equal((RequestStatus.Denied, "Nem", true), (denied.Request.Status, denied.Request.DenialReason, denied.Request.Block is not null));
        Assert.Equal(SeasonState.Denied, (await user.GetFromJsonAsync<SeriesView>($"/api/series/{Id}"))!.Seasons[0].State);
        Assert.Single((await admin.GetFromJsonAsync<AdminSeasonRequests>("/api/admin/series/requests?finished=0"))!.Requests);
        Assert.Null((await PostAsync("allow")).Request.Block);
        var newest = (await admin.GetFromJsonAsync<AdminSeasonRequests>("/api/admin/series/requests?finished=0"))!;
        Assert.Equal((0, true), (newest.Requests.Count, newest.HasMore));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.GetAsync("/api/admin/series/requests?finished=-1"));

        async Task<AdminSeasonRequestView> PostAsync(string action, object? body = null) =>
            await ReadAsync<AdminSeasonRequestView>(await admin.PostAsJsonAsync($"/api/admin/series/requests/{id}/{action}?lang=hu", body));
    }

    [Fact]
    public async Task An_admin_searches_downloads_assigns_and_deletes()
    {
        AddPack("both", 1, 2);
        AddEpisode("e2", 1, 2, "HDCAM.HUN-X");
        AddEpisode("next", 2, 1);
        using var admin = await ClientAsync(Admin);

        var releases = (await admin.GetFromJsonAsync<SeriesReleaseView[]>($"/api/admin/series/{Id}/releases?season=1"))!;
        Assert.Equal(["both", "e2", "next"], releases.Select(r => r.Release.TorrentId));
        Assert.Equal((1, 2, 0, 1L << 30, 0), (releases[0].FirstSeason, releases[0].LastSeason, releases[0].Episodes.Count, releases[0].BytesPerEpisode, releases[0].InLibrary));
        Assert.Equal([2], releases[1].Episodes);
        Assert.Equal([RejectionReason.WrongSeason], releases[2].Release.Rejections);
        await admin.GetAsync($"/api/admin/series/{Id}/releases?season=1&q=Show.S01E02");
        Assert.Equal("Show.S01E02", Server.Site.LastText);
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.GetAsync($"/api/admin/series/{Id}/releases?season=9"));

        var chosen = await ReadAsync<AdminSeasonRequestView>(
            await admin.PostAsJsonAsync($"/api/admin/series/{Id}/download?lang=hu", new DownloadSeriesRelease(1, "e2", releases[1].Release.Name)));
        Assert.Equal([2], chosen.Downloads.Single(d => d.Name == releases[1].Release.Name).Episodes);
        var hash = FakeServices.HashOf("e2");
        Complete("e2");
        Assert.Equal(
            [new DownloadedEpisode(FileOf("e2", 1, 2), 100_000_000, 1, 2)], (await admin.GetFromJsonAsync<DownloadedEpisode[]>($"/api/admin/downloads/{hash}/episodes"))!);
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.GetAsync("/api/admin/downloads/abc/episodes"));
        await ReadAsync<AdminSeasonRequestView>(await admin.PostAsJsonAsync(
            $"/api/admin/series/{Id}/import", new ImportEpisodes(hash, 2, [new EpisodeFileChoice(FileOf("e2", 1, 2), 3)])));
        await PassUntilAsync(() => Links().Length == 2);
        Assert.Equal(["S01E02 e2", "S02E03 e2"], Links());

        await PassUntilAsync(() => Server.Services.Series is [{ Episodes.Length: 2 }]);
        Server.Clock.Advance(TimeSpan.FromSeconds(6));
        var item = Assert.Single((await admin.GetFromJsonAsync<LibrarySeriesPage>("/api/admin/library/series?sort=Added"))!.Series);
        var seasons = (await admin.GetFromJsonAsync<LibrarySeasonView[]>($"/api/admin/library/series/{item.ItemId}"))!;
        var ids = seasons.SelectMany(s => s.Episodes).Select(e => e.File.VersionId).ToList();
        var preview = await ReadAsync<DeletionPreview>(
            await admin.PostAsJsonAsync($"/api/admin/library/series/{item.ItemId}/deletion-preview", new EpisodeFiles(ids)));
        Assert.Equal((2, hash), (preview.Files.Count, Assert.Single(preview.Torrents).Hash));
        await ReadAsync<DeletionResult>(await admin.PostAsJsonAsync(
            $"/api/admin/library/series/{item.ItemId}/deletion", new DeleteEpisodeFiles(ids, preview.Files, [hash], [])));
        Assert.Empty(Links());
        Assert.False(HasTorrent("e2"));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.SeriesNotFound, await admin.GetAsync($"/api/admin/library/series/{SomeId}"));
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.GetAsync("/api/admin/library/series?start=-1"));
    }

    [Fact]
    public async Task An_admin_sets_the_order_of_a_series()
    {
        Series.WithOrder("alternate", "Parts", 2, 2, 2, 3);
        AddPack("four", 4, 4, episodes: 3);
        using var admin = await ClientAsync(Admin);
        var path = $"/api/admin/series/{Id}/episode-order";

        Assert.Equal("""{"choice":null,"automatic":"default","orders":[{"type":"default","name":null,"seasons":[{"number":1,"episodes":3},{"number":2,"episodes":3},{"number":3,"episodes":3}]},{"type":"alternate","name":"Parts","seasons":[{"number":1,"episodes":2},{"number":2,"episodes":2},{"number":3,"episodes":2},{"number":4,"episodes":3}]}]}""", await admin.GetStringAsync(path));
        Assert.Equal("alternate", (await ReadAsync<EpisodeOrderSetting>(await admin.PutAsJsonAsync(path, new ChooseEpisodeOrder("alternate")))).Choice);
        var releases = (await admin.GetFromJsonAsync<SeriesReleaseView[]>($"/api/admin/series/{Id}/releases?season=3"))!;
        Assert.Equal((3, 3, "1,2,3"), (releases[0].FirstSeason, releases[0].LastSeason, string.Join(',', releases[0].Episodes)));
        Assert.Null((await ReadAsync<EpisodeOrderSetting>(await admin.PutAsJsonAsync(path, new ChooseEpisodeOrder(null)))).Choice);
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.PutAsJsonAsync(path, new ChooseEpisodeOrder("dvd")));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.SeriesNotFound, await admin.GetAsync("/api/admin/series/7/episode-order"));
    }

    [Fact]
    public async Task Settings_and_limits_for_series_are_saved_and_checked()
    {
        using var admin = await ClientAsync(Admin);
        var settings = (await admin.GetFromJsonAsync<ServerSettings>("/api/admin/settings"))!;
        Assert.Equal((1, null, 2.0), (settings.MissingEpisodeDays, settings.GlobalSeriesLimit, settings.SeriesProfile.Qualities[0].MaxGiB));
        var changed = settings with { MissingEpisodeDays = 3, GlobalSeriesLimit = new RequestLimit(4, 30), SeriesProfile = settings.SeriesProfile with { MinSeeders = 2 } };
        await ReadAsync<ServerSettings>(await admin.PatchAsJsonAsync("/api/admin/settings", changed));
        Assert.Equal(JsonSerializer.Serialize(changed), JsonSerializer.Serialize(await admin.GetFromJsonAsync<ServerSettings>("/api/admin/settings")));
        foreach (var wrong in new[]
        {
            changed with { MissingEpisodeDays = 0 },
            changed with { GlobalSeriesLimit = new RequestLimit(-1, 7) },
            changed with { GlobalSeriesLimit = new RequestLimit(1, 0) },
            changed with { SeriesProfile = settings.SeriesProfile with { MinSeeders = -1 } },
        })
        {
            await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.PatchAsJsonAsync("/api/admin/settings", wrong));
        }

        const string path = "/api/admin/users/limits";
        var limit = new UserLimit(User.UserId, UserLimitMode.Custom, new RequestLimit(2, 7));
        RequestLimits Series(UserLimit user) => new(new(null, []), new(changed.GlobalSeriesLimit, [user]));
        var saved = await ReadAsync<RequestLimits>(await admin.PutAsJsonAsync(path, Series(limit)));
        Assert.Equal((new RequestLimit(4, 30), limit, 0), (saved.Series.Global, Assert.Single(saved.Series.Users), saved.Movies.Users.Count));
        foreach (var wrong in new[] { limit with { Limit = null }, limit with { Mode = UserLimitMode.Blocked }, limit with { Limit = new RequestLimit(1, 0) } })
            await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.PutAsJsonAsync(path, Series(wrong)));
        saved = await ReadAsync<RequestLimits>(await admin.PutAsJsonAsync(path, Series(new UserLimit(User.UserId, UserLimitMode.Global, null))));
        Assert.Empty(saved.Series.Users);
    }

    [Fact]
    public async Task The_library_check_names_the_broken_folder()
    {
        using var admin = await ClientAsync(Admin);
        Assert.Equal(new LibraryView(LibraryCheckStatus.Ok, null, null), await admin.GetFromJsonAsync<LibraryView>("/api/admin/library"));

        Directory.Delete(Server.Folders.Series);
        var broken = (await admin.GetFromJsonAsync<LibraryView>("/api/admin/library"))!;
        Assert.Equal((LibraryCheckStatus.Missing, Server.Folders.Series), (broken.Status, broken.Folder));
        Directory.Delete(Server.Folders.Library);
        Assert.Equal(Server.Folders.Library, (await admin.GetFromJsonAsync<LibraryView>("/api/admin/library"))!.Folder);
    }

    [Fact]
    public async Task The_worker_follows_seasons_while_a_movie_search_hangs()
    {
        AddPack("pack", 1, 1);
        using var user = await ClientAsync(User);
        await user.PostAsJsonAsync($"/api/series/{Id}/requests", new CreateSeasonRequests([1]));
        Server.Services.AddMovie(100, "Vasrét");
        var searches = Server.Site.Searches;
        Server.Site.Delay = new TaskCompletionSource().Task;
        var movie = user.PostAsJsonAsync("/api/requests", new CreateRequest(100));
        await WaitUntilAsync(() => Server.Site.Searches == searches + 1);

        Complete("pack");
        await PassUntilAsync(() => Store.GetBySeries(Id)[0].Status == RequestStatus.Ready);
        await movie;
        Assert.Equal(RequestStatus.Searching, Server.Store.GetAll()[0].Status);
    }

    [Fact]
    public async Task The_worker_follows_seasons_while_the_search_for_another_series_hangs()
    {
        AddPack("pack", 1, 1);
        Server.Services.Tvdb.Add(new FakeSeries(43, "Slow", "tt0000201")).With(1, 1, "2021-01-01");
        using var user = await ClientAsync(User);
        await user.PostAsJsonAsync($"/api/series/{Id}/requests", new CreateSeasonRequests([1]));
        Server.Site.Delay = new TaskCompletionSource().Task;
        var slow = user.PostAsJsonAsync("/api/series/43/requests", new CreateSeasonRequests([1]));
        await WaitUntilAsync(() => Server.Site.Searches == 2);

        Complete("pack");
        await PassUntilAsync(() => Store.GetBySeries(Id)[0].Status == RequestStatus.Ready);

        Assert.Equal(RequestStatus.Searching, Assert.Single(await ReadAsync<SeasonRequestView[]>(await slow)).Status);
    }

    private async Task<HttpClient> ClientAsync(Hopparr.Server.Api.Caller caller)
    {
        if (!Server.App.Lifetime.ApplicationStarted.IsCancellationRequested) await Server.App.StartAsync();
        var client = new HttpClient { BaseAddress = new Uri(Server.App.Urls.Single()) };
        client.DefaultRequestHeaders.Add(HopparrHeaders.Secret, "secret");
        client.DefaultRequestHeaders.Add(HopparrHeaders.UserId, caller.UserId.ToString("N"));
        client.DefaultRequestHeaders.Add(HopparrHeaders.IsAdmin, caller.IsAdmin.ToString());
        return client;
    }

    /// <summary>Moves the clock in small steps while the worker runs beside the test.</summary>
    private Task PassUntilAsync(Func<bool> condition) => WaitUntilAsync(() =>
    {
        Server.Clock.Advance(TimeSpan.FromSeconds(1));
        return condition();
    });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (condition()) return;
            await Task.Delay(20);
        }
        Assert.Fail("It did not happen.");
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
