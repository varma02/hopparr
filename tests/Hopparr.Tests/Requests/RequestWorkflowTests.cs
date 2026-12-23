using System.Net;
using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Library;
using Hopparr.Server.Requests;
using Hopparr.Server.Sites;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Requests;

public sealed class RequestWorkflowTests : IAsyncLifetime
{
    private const int MovieId = 100;
    private static readonly string ImdbId = FakeServices.ImdbId(MovieId);
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(6.7); // 6 hours and the most jitter.

    private readonly TestServer server = new();

    public RequestWorkflowTests() => server.Services.AddMovie(MovieId, "Vasrét*");

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => server.DisposeAsync().AsTask();

    [Fact]
    public async Task A_found_movie_is_downloaded_imported_and_ready_once_Jellyfin_lists_it()
    {
        server.Site.AddBadRelease(ImdbId);
        server.Site.AddGoodRelease(ImdbId);

        var request = await CreateAsync();
        Assert.Equal((RequestStatus.Downloading, "good", FakeServices.HashOf("good")), (request.Status, request.TorrentId, request.TorrentHash));
        var added = Assert.Single(server.Services.AddedTorrents);
        Assert.Contains(FakeSite.TorrentFile, added);
        Assert.Contains(server.Folders.Downloads, added);

        FinishDownload();
        await server.PassAsync(Soon);
        Assert.Equal(RequestStatus.Importing, Status(request));
        Assert.Equal(["/Items/movies/Refresh"], server.Services.Scans);

        server.Services.Library.Add(MovieId);
        await server.PassAsync(Soon);
        Assert.Equal(RequestStatus.Ready, Status(request));
        Assert.Empty(await server.AlertsAsync());
    }

    [Theory]
    [InlineData("Iron Meadow", "Iron Meadow (2020) [imdbid-tt0000100]")]
    [InlineData("", "Eredeti cím (2020) [imdbid-tt0000100]")]
    public async Task The_library_uses_the_English_title_or_the_original_one(string english, string expectedName)
    {
        server.Services.AddMovie(MovieId, "Vasrét", english);
        server.Site.AddGoodRelease(ImdbId);
        var request = await CreateAsync();
        Assert.Equal("Vasrét", request.Movie.HungarianTitle);

        server.Services.Down.Add("api.themoviedb.org"); // The names were stored with the request.
        await server.RestartAsync();
        FinishDownload();
        await server.PassAsync(Soon);

        Assert.Equal([$"{expectedName}/{expectedName}.mkv"], server.Folders.LibraryFiles());
    }

    [Fact]
    public async Task Everything_is_scanned_when_the_library_scan_misses_the_movie_and_then_it_counts_as_ready()
    {
        server.Site.AddGoodRelease(ImdbId);
        var request = await CreateAsync();
        FinishDownload();
        await server.PassAsync(Soon);

        await server.PassAsync(TimeSpan.FromMinutes(2));
        Assert.Equal(["/Items/movies/Refresh", "/Library/Refresh"], server.Services.Scans);
        Assert.Equal(RequestStatus.Importing, Status(request));

        await server.PassAsync(TimeSpan.FromMinutes(2));
        Assert.Equal(2, server.Services.Scans.Count);
        Assert.Equal(RequestStatus.Ready, Status(request));
    }

    [Fact]
    public async Task A_movie_that_is_not_found_is_alerted_once_and_downloaded_when_it_turns_up()
    {
        server.Site.AddBadRelease(ImdbId);
        var request = await CreateAsync();
        Assert.Equal(RequestStatus.NotFound, request.Status);
        Assert.Contains(@"**Vasrét\*** (2020), kérte: Kovács\_Béla: nem találtam megfelelő kiadást", Assert.Single(await server.AlertsAsync()));

        await server.PassAsync(TimeSpan.FromHours(5));
        Assert.Equal(1, server.Site.Searches);
        await server.PassAsync(RetryInterval);
        Assert.Equal(2, server.Site.Searches);
        Assert.Equal(RequestStatus.NotFound, Status(request));

        server.Site.AddGoodRelease(ImdbId);
        await server.PassAsync(RetryInterval);
        Assert.Equal(RequestStatus.Downloading, Status(request));
        Assert.Single(await server.AlertsAsync());
    }

    [Fact]
    public async Task A_request_over_the_limit_is_searched_only_after_approval()
    {
        server.Services.AddMovie(101, "Második");
        server.Settings.Save(ServerSettings.Default with { GlobalLimit = new RequestLimit(Movies: 1, Days: 7) });
        await CreateAsync();

        var second = await server.Requests.CreateAsync(101, User, default);
        Assert.Equal(RequestStatus.WaitingForApproval, second.Status);
        Assert.Contains("Második", Assert.Single(await server.AlertsAsync(), a => a.Contains("jóváhagyás")));
        await server.PassAsync(Soon);
        Assert.Equal(1, server.Site.Searches);

        Assert.Equal(RequestStatus.NotFound, (await server.Requests.ApproveAsync(second.Id, default)).Status);
        Assert.Equal(2, server.Site.Searches);
        await FailsAsync(ErrorCode.WrongStatus, () => server.Requests.ApproveAsync(second.Id, default));
    }

    [Fact]
    public async Task The_limit_only_counts_recent_requests_and_yields_to_the_users_own_setting()
    {
        server.Services.AddMovie(101, "Második");
        server.Services.AddMovie(102, "Harmadik");
        server.Settings.Save(ServerSettings.Default with { GlobalLimit = new RequestLimit(Movies: 1, Days: 7) });
        await CreateAsync();

        server.Clock.Advance(TimeSpan.FromDays(8));
        Assert.Equal(RequestStatus.NotFound, (await server.Requests.CreateAsync(101, User, default)).Status);

        server.Settings.SaveUserLimit(new UserLimit(User.UserId, UserLimitMode.Unlimited, null));
        Assert.Equal(RequestStatus.NotFound, (await server.Requests.CreateAsync(102, User, default)).Status);
    }

    [Fact]
    public async Task Administrators_are_not_limited()
    {
        server.Settings.Save(ServerSettings.Default with { GlobalLimit = new RequestLimit(Movies: 0, Days: 7) });

        Assert.Equal(RequestStatus.NotFound, (await server.Requests.CreateAsync(MovieId, Admin, default)).Status);
    }

    [Fact]
    public async Task A_denied_request_is_never_searched()
    {
        server.Settings.Save(ServerSettings.Default with { GlobalLimit = new RequestLimit(Movies: 0, Days: 7) });
        var request = await CreateAsync();

        Assert.Equal(RequestStatus.Denied, server.Requests.Deny(request.Id, reason: null).Status);
        await server.PassAsync(RetryInterval);
        Assert.Equal(0, server.Site.Searches);
    }

    [Fact]
    public async Task A_denied_movie_can_be_requested_again_after_the_time_that_is_set()
    {
        var denied = await CreateAsync();
        server.Clock.Advance(TimeSpan.FromDays(10)); // The time runs from the denial.
        server.Requests.Deny(denied.Id, reason: null);

        server.Clock.Advance(TimeSpan.FromDays(90) - TimeSpan.FromMinutes(1));
        await RefusedAsync(RefusalReason.Denied, CreateAsync);
        await RefusedAsync(RefusalReason.Denied, () => server.Requests.CreateAsync(MovieId, Admin, default));
        server.Settings.Save(ServerSettings.Default with { DenialDays = null });
        server.Clock.Advance(TimeSpan.FromDays(3650));
        await RefusedAsync(RefusalReason.Denied, CreateAsync);

        server.Settings.Save(ServerSettings.Default with { DenialDays = 3750 });
        await RefusedAsync(RefusalReason.Denied, CreateAsync);
        server.Settings.Save(ServerSettings.Default);
        Assert.NotEqual(denied.Id, (await CreateAsync()).Id);
    }

    [Fact]
    public async Task An_admin_can_still_download_a_denied_movie_and_others_can_join_that()
    {
        server.Requests.Deny((await CreateAsync()).Id, reason: null);
        server.Site.AddGoodRelease(FakeServices.ImdbId(MovieId));

        var download = await server.Requests.DownloadAsync(MovieId, new DownloadRelease("good", "x"), Admin, default);

        Assert.Equal(download.Id, (await CreateAsync()).Id);
    }

    [Fact]
    public async Task Blocked_users_and_unavailable_movies_are_refused()
    {
        server.Services.AddMovie(101, "Csak moziban", cinema: "2025-12-01", homeRelease: null);
        server.Services.AddMovie(102, "Megvan");
        server.Services.Library.Add(102);

        await RefusedAsync(RefusalReason.NotReleased, () => server.Requests.CreateAsync(101, User, default));
        await RefusedAsync(RefusalReason.AlreadyInLibrary, () => server.Requests.CreateAsync(102, User, default));
        await FailsAsync(ErrorCode.MovieNotFound, () => server.Requests.CreateAsync(999, User, default));
        server.Settings.SaveUserLimit(new UserLimit(User.UserId, UserLimitMode.Blocked, null));
        await RefusedAsync(RefusalReason.UserBlocked, CreateAsync);
        Assert.Empty(server.Store.GetAll());
    }

    [Fact]
    public async Task Joining_costs_nothing_and_alerts_name_everyone()
    {
        server.Services.AddMovie(101, "Második");
        server.Services.UserNames[OtherUser.UserId] = "Anna";
        server.Settings.Save(ServerSettings.Default with { GlobalLimit = new RequestLimit(Movies: 1, Days: 7) });
        server.Site.AddGoodRelease(ImdbId);
        var first = await CreateAsync();

        await JoinAsync(OtherUser);
        var joined = await JoinAsync(OtherUser);
        Assert.Equal((first.Id, 2), (joined.Id, joined.Requesters.Count));
        Assert.Equal(1, server.Site.Searches);

        server.Services.Torrents.Clear();
        for (var i = 0; i < 2; i++) await server.PassAsync(Soon);
        Assert.Contains(@"kérte: Kovács\_Béla, Anna:", Assert.Single(await server.AlertsAsync()));
        Assert.NotEqual(RequestStatus.WaitingForApproval, (await server.Requests.CreateAsync(101, OtherUser, default)).Status);
    }

    [Fact]
    public async Task A_waiting_request_starts_when_someone_joins_who_could_have_made_it()
    {
        server.Services.AddMovie(101, "Második");
        server.Settings.SaveUserLimit(new UserLimit(User.UserId, UserLimitMode.Custom, new RequestLimit(Movies: 0, Days: 7)));
        server.Settings.SaveUserLimit(new UserLimit(OtherUser.UserId, UserLimitMode.Custom, new RequestLimit(Movies: 1, Days: 7)));
        var thirdUser = new Caller(Guid.NewGuid(), IsAdmin: false);
        server.Settings.SaveUserLimit(new UserLimit(thirdUser.UserId, UserLimitMode.Custom, new RequestLimit(Movies: 0, Days: 7)));
        Assert.Equal(RequestStatus.WaitingForApproval, (await CreateAsync()).Status);

        Assert.Equal(RequestStatus.WaitingForApproval, (await JoinAsync(thirdUser)).Status);
        Assert.Equal(RequestStatus.NotFound, (await JoinAsync(OtherUser)).Status);

        // It was taken from the joiner's limit.
        Assert.Equal(RequestStatus.WaitingForApproval, (await server.Requests.CreateAsync(101, OtherUser, default)).Status);
        Assert.Equal(RequestStatus.NotFound, (await server.Requests.CreateAsync(101, Admin, default)).Status);
    }

    [Fact]
    public async Task Blocked_users_cannot_join()
    {
        await CreateAsync();
        server.Settings.SaveUserLimit(new UserLimit(OtherUser.UserId, UserLimitMode.Blocked, null));

        await RefusedAsync(RefusalReason.UserBlocked, () => JoinAsync(OtherUser));
    }

    [Fact]
    public async Task Searches_wait_for_a_new_login_and_resume_after_it()
    {
        server.Services.AddMovie(101, "Második");
        server.Site.AddGoodRelease(ImdbId);
        server.Site.Failure = new SiteLoginRequiredException("ncore");
        var request = await CreateAsync();
        await server.Requests.CreateAsync(101, User, default);
        await server.PassAsync(RetryInterval);

        Assert.Equal(RequestStatus.Searching, Status(request));
        Assert.Equal(1, server.Site.Searches); // The site is left alone until the login.
        Assert.Contains("bejelentkezés", Assert.Single(await server.AlertsAsync()));

        var monitor = server.Get<SiteMonitor>();
        monitor.SaveCredentials(new SiteCredentials("me", "password"));
        server.Site.LoginFailure = new SiteLoginRejectedException("ncore");
        await Assert.ThrowsAsync<SiteLoginRejectedException>(() => monitor.LoginAsync("000000", default));
        await server.PassAsync(RetryInterval);
        Assert.Equal(1, server.Site.Logins);
        Assert.Equal(SiteStatus.LoginRequired, monitor.View.Status);

        server.Site.LoginFailure = null;
        await monitor.LoginAsync("123456", default);
        await server.PassAsync(TimeSpan.Zero);
        Assert.Equal(RequestStatus.Downloading, Status(request));
        Assert.Equal(SiteStatus.Ok, monitor.View.Status);
    }

    [Fact]
    public async Task A_changed_site_is_alerted_once_and_never_reported_as_not_found()
    {
        server.Site.AddGoodRelease(ImdbId);
        server.Site.Failure = new SiteLayoutException("ncore", "no table");
        var request = await CreateAsync();
        await server.PassAsync(RetryInterval);

        Assert.Equal(2, server.Site.Searches);
        Assert.Equal(RequestStatus.Searching, Status(request));
        Assert.Contains("megváltozott", Assert.Single(await server.AlertsAsync()));

        server.Site.Failure = null;
        await server.PassAsync(RetryInterval);
        Assert.Equal(RequestStatus.Downloading, Status(request));
    }

    [Fact]
    public async Task A_download_continues_after_a_restart()
    {
        server.Site.AddGoodRelease(ImdbId);
        var request = await CreateAsync();

        await server.RestartAsync();
        FinishDownload();
        await server.PassAsync(Soon);

        Assert.Equal(RequestStatus.Importing, Status(request));
        Assert.Single(server.Services.AddedTorrents);
    }

    [Fact]
    public async Task A_search_that_a_restart_interrupted_starts_again()
    {
        server.Site.AddGoodRelease(ImdbId);
        server.Site.Delay = new TaskCompletionSource().Task;
        var request = await CreateWithSlowSiteAsync();

        await server.RestartAsync();
        server.Site.Delay = Task.CompletedTask;
        await server.PassAsync(TimeSpan.Zero);

        Assert.Equal(RequestStatus.Downloading, Status(request));
        Assert.Empty(await server.AlertsAsync());
    }

    [Fact]
    public async Task An_import_failure_tells_the_reason_once()
    {
        server.Site.AddGoodRelease(ImdbId);
        var request = await CreateAsync();
        server.AddFile(server.Services.Torrents.Single(), "Movie/readme.txt");
        FinishDownload();
        await server.PassAsync(Soon);
        await server.PassAsync(RetryInterval);

        var failed = server.Store.Find(request.Id)!;
        Assert.Equal(
            (RequestStatus.Failed, FailureReason.ImportFailed, ImportFailure.NoVideo),
            (failed.Status, failed.Failure, failed.ImportFailure));
        Assert.Contains("könyvtárba", Assert.Single(await server.AlertsAsync()));
    }

    [Fact]
    public async Task A_torrent_that_is_missing_twice_in_a_row_fails_the_request()
    {
        server.Site.AddGoodRelease(ImdbId);
        var request = await CreateAsync();
        var torrent = server.Services.Torrents.Single();
        server.Services.Torrents.Clear();
        await server.PassAsync(CheckInterval);
        Assert.Equal(RequestStatus.Downloading, Status(request));
        server.Services.Torrents.Add(torrent); // qBittorrent was only starting.
        await server.PassAsync(CheckInterval);

        server.Services.Torrents.Clear();
        await server.PassAsync(CheckInterval);
        Assert.Equal(RequestStatus.Downloading, Status(request));
        await server.PassAsync(CheckInterval);
        var failed = server.Store.Find(request.Id)!;
        Assert.Equal((RequestStatus.Failed, FailureReason.TorrentMissing, null), (failed.Status, failed.Failure, failed.TorrentHash));
        Assert.Contains("eltűnt", Assert.Single(await server.AlertsAsync()));
    }

    [Theory]
    [InlineData("jellyfin")]
    [InlineData("qbittorrent")]
    public async Task An_unreachable_service_is_not_a_failure(string host)
    {
        server.Site.AddGoodRelease(ImdbId);
        var request = await CreateAsync();
        FinishDownload();
        server.Services.Down.Add(host);
        for (var i = 0; i < 20; i++) await server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Contains(Status(request), new[] { RequestStatus.Downloading, RequestStatus.Importing });

        server.Services.Down.Clear();
        server.Services.Library.Add(MovieId);
        for (var i = 0; i < 2; i++) await server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(RequestStatus.Ready, Status(request));
        Assert.Empty(await server.AlertsAsync());
    }

    [Theory]
    [InlineData("jellyfin", "Jellyfin")]
    [InlineData("qbittorrent", "qBittorrent")]
    public async Task A_service_that_stays_away_is_alerted_once_per_outage(string host, string name)
    {
        server.Site.AddGoodRelease(ImdbId);
        await CreateAsync();
        if (host == "jellyfin") FinishDownload(); // The import is what needs Jellyfin.
        for (var outage = 1; outage <= 2; outage++)
        {
            server.Services.Errors[host] = HttpStatusCode.BadGateway;
            for (var i = 0; i < 25; i++) await server.PassAsync(TimeSpan.FromMinutes(1));
            Assert.Equal(outage - 1, (await server.AlertsAsync()).Count);
            for (var i = 0; i < 60; i++) await server.PassAsync(TimeSpan.FromMinutes(1));
            Assert.Equal(outage, (await server.AlertsAsync()).Count);
            Assert.All(await server.AlertsAsync(), a => Assert.Contains($"{name}: legalább fél órája", a));

            server.Services.Errors.Clear();
            await server.PassAsync(TimeSpan.FromMinutes(1));
        }
    }

    [Fact]
    public async Task Refused_credentials_are_one_alert_and_no_failed_requests()
    {
        server.Services.AddMovie(101, "Második");
        server.Site.AddGoodRelease(ImdbId);
        server.Site.AddGoodRelease(FakeServices.ImdbId(101));
        var first = await CreateAsync();
        var second = await server.Requests.CreateAsync(101, User, default);

        server.Services.Errors["qbittorrent"] = HttpStatusCode.Forbidden;
        for (var i = 0; i < 10; i++) await server.PassAsync(TimeSpan.FromMinutes(1));
        await server.RestartAsync();
        await server.PassAsync(TimeSpan.FromMinutes(1));

        Assert.Contains("qBittorrent: elutasította", Assert.Single(await server.AlertsAsync()));
        Assert.Equal((RequestStatus.Downloading, RequestStatus.Downloading), (Status(first), Status(second)));
    }

    [Fact]
    public async Task A_refused_TMDB_key_is_alerted_once()
    {
        server.Services.Errors["api.themoviedb.org"] = HttpStatusCode.Unauthorized;

        for (var i = 0; i < 3; i++) await Assert.ThrowsAsync<HttpRequestException>(CreateAsync);

        Assert.Contains("TMDB: elutasította", Assert.Single(await server.AlertsAsync()));
    }

    [Fact]
    public async Task A_service_that_never_answers_counts_as_unreachable()
    {
        server.Services.Silent.Add("qbittorrent");
        var asking = server.Get<QBittorrentClient>().GetAsync(["abc"], default);

        server.Clock.Advance(TimeSpan.FromSeconds(20));

        await Assert.ThrowsAsync<QBittorrentUnreachableException>(() => asking);
    }

    [Fact]
    public async Task A_broken_library_folder_is_alerted_once_and_holds_the_import()
    {
        server.Site.AddGoodRelease(ImdbId);
        var request = await CreateAsync();
        FinishDownload();
        Directory.Move(server.Folders.Library, server.Folders.Library + "-gone");
        for (var i = 0; i < 10; i++) await server.PassAsync(TimeSpan.FromMinutes(1));
        await server.RestartAsync();
        Assert.Equal(RequestStatus.Importing, Status(request));
        Assert.Contains("könyvtárba", Assert.Single(await server.AlertsAsync()));

        Directory.Move(server.Folders.Library + "-gone", server.Folders.Library);
        await server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Single(server.Folders.LibraryFiles());

        // The series have a status of their own.
        Directory.Delete(server.Folders.Series);
        Assert.Equal(LibraryCheckStatus.Missing, server.Get<LibraryMonitor>().CheckSeries().Status);
        Assert.Equal(LibraryCheckStatus.Ok, server.Get<LibraryMonitor>().CheckMovies().Status);
        Assert.Contains(@"\/series)", (await server.AlertsAsync())[^1]);
    }

    [Theory]
    [InlineData(true, RequestStatus.Downloading, 8)]  // Good enough already, so the user should not wait for more.
    [InlineData(false, RequestStatus.NotFound, 20)]   // "Not found" is only said after a look at every release.
    public async Task Reading_tech_info_stops_early_once_a_release_is_acceptable(bool isHungarian, RequestStatus status, int fetches)
    {
        for (var i = 0; i < 20; i++) server.Site.Add(ImdbId, $"{i}", $"Some.Movie.2020.720p.BluRay.x264-{i}", isHungarian);

        Assert.Equal(status, (await CreateAsync()).Status);
        Assert.Equal(fetches, server.Site.TechInfoFetches);
    }

    [Fact]
    public async Task A_slow_search_is_answered_after_5_seconds_and_goes_on()
    {
        server.Site.AddGoodRelease(ImdbId);
        var siteAnswers = new TaskCompletionSource();
        server.Site.Delay = siteAnswers.Task;

        var request = await CreateWithSlowSiteAsync();
        Assert.Equal(RequestStatus.Searching, request.Status);

        await server.PassAsync(Soon); // Does not start a second search.
        siteAnswers.SetResult();
        await WaitUntilAsync(() => server.Store.Find(request.Id)!.TorrentHash is not null);
        Assert.Equal(RequestStatus.Downloading, Status(request));
        Assert.Equal(1, server.Site.Searches);
    }

    [Fact]
    public async Task An_admin_can_download_a_rejected_release_for_a_users_request()
    {
        server.Site.AddBadRelease(ImdbId);
        var request = await CreateAsync();

        var rejected = Assert.Single(await server.Requests.SearchReleasesAsync(MovieId, null, default)).Candidate.Torrent;
        var chosen = await server.Requests.DownloadAsync(MovieId, new DownloadRelease(rejected.Id, rejected.Name), Admin, default);

        Assert.Equal((request.Id, User.UserId), (chosen.Id, Assert.Single(chosen.Requesters).UserId));
        Assert.Equal((RequestStatus.Downloading, "bad"), (chosen.Status, chosen.TorrentId));
    }

    [Fact]
    public async Task An_admins_choice_wins_over_a_search_that_is_still_running()
    {
        server.Site.AddGoodRelease(ImdbId);
        var siteAnswers = new TaskCompletionSource();
        server.Site.Delay = siteAnswers.Task;
        var request = await CreateWithSlowSiteAsync();

        await server.Requests.DownloadAsync(MovieId, new DownloadRelease("chosen", "Chosen"), Admin, default);
        siteAnswers.SetResult();

        await WaitUntilAsync(() => server.Store.Find(request.Id)!.TorrentHash is not null);
        Assert.Equal("chosen", server.Store.Find(request.Id)!.TorrentId);
        Assert.Single(server.Services.AddedTorrents);
    }

    private Task<MovieRequest> CreateAsync() => server.Requests.CreateAsync(MovieId, User, default);

    private Task<MovieRequest> JoinAsync(Caller caller) => server.Requests.CreateAsync(MovieId, caller, default);

    private async Task<MovieRequest> CreateWithSlowSiteAsync()
    {
        var creating = CreateAsync();
        await WaitUntilAsync(() => server.Site.Searches == 1);
        server.Clock.Advance(TimeSpan.FromSeconds(4));
        await Task.Delay(50);
        Assert.False(creating.IsCompleted);
        server.Clock.Advance(TimeSpan.FromSeconds(1));
        return await creating;
    }

    private RequestStatus Status(MovieRequest request) => server.Store.Find(request.Id)!.Status;

    private void FinishDownload() => server.Finish(server.Services.Torrents[^1]);

    private static async Task RefusedAsync(RefusalReason reason, Func<Task> action) =>
        Assert.Equal(reason, (await Assert.ThrowsAsync<RequestRefusedException>(action)).Reason);

    private static async Task FailsAsync(ErrorCode code, Func<Task> action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<ApiException>(action)).Code);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
