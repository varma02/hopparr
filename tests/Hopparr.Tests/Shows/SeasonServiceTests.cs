using Hopparr.Server.Api;
using Hopparr.Server.Movies;
using Hopparr.Server.Shows;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Shows;

/// <summary>What users and admins may do with requests for seasons.</summary>
public sealed class SeasonServiceTests : SeasonScenario
{
    [Fact]
    public async Task Seasons_beyond_the_limit_wait_for_approval()
    {
        LimitAll(2);
        var requests = await RequestAsync([1, 2, 3]);

        Assert.Equal([SeasonStatus.NotFound, SeasonStatus.NotFound, SeasonStatus.WaitingForApproval], requests.Select(r => r.Status));
        Assert.Contains("S03, kérte: Kovács\\_Béla: túllépi a keretét", Assert.Single(await Server.AlertsAsync(), a => a.Contains("jóváhagyás")));
        await Server.PassAsync(TimeSpan.FromDays(1));
        Assert.Null(Find(requests[2]).SearchedAt);

        Assert.Equal(SeasonStatus.NotFound, (await Server.Seasons.ApproveAsync(requests[2].Id, default)).Status);
        await WrongStatusAsync(() => Server.Seasons.ApproveAsync(requests[2].Id, default));
    }

    [Fact]
    public async Task The_limit_counts_recent_seasons_only_and_not_movies_joins_or_denials()
    {
        LimitAll(1);
        Server.Services.AddMovie(100, "Film");
        await Server.Requests.CreateAsync(100, User, default);
        var other = await RequestAsync(1, OtherUser);
        await RequestAsync(1);
        var second = await RequestAsync(2);
        Assert.Equal((2, SeasonStatus.NotFound), (Find(other).Requesters.Count, second.Status));
        Server.Seasons.Deny(second.Id, null);
        Assert.Equal(SeasonStatus.NotFound, (await RequestAsync(3)).Status);

        Server.Seasons.Allow(second.Id);
        Assert.Equal(SeasonStatus.WaitingForApproval, (await RequestAsync(2)).Status);
        Server.Clock.Advance(TimeSpan.FromDays(8));
        Assert.Equal(SeasonStatus.WaitingForApproval, (await RequestAsync(2)).Status); // It is the same request.
        Assert.Equal(SeasonStatus.NotFound, (await Server.Seasons.CreateAsync(Id, [2], Admin, default))[0].Status);
    }

    [Fact]
    public async Task A_waiting_season_starts_when_someone_joins_who_could_have_made_it()
    {
        LimitAll(0);
        Server.Settings.SaveUserSeriesLimit(new UserSeriesLimit(OtherUser.UserId, UserLimitMode.Custom, new SeasonLimit(1, 7)));
        var waiting = await RequestAsync([1, 2]);
        Assert.All(waiting, r => Assert.Equal(SeasonStatus.WaitingForApproval, r.Status));

        var joined = await RequestAsync([1, 2], OtherUser);

        Assert.Equal(waiting.Select(r => r.Id), joined.Select(r => r.Id));
        Assert.Equal([SeasonStatus.NotFound, SeasonStatus.WaitingForApproval], joined.Select(r => r.Status));
        Assert.All(joined, r => Assert.Equal(2, r.Requesters.Count));
    }

    [Fact]
    public async Task One_season_that_cannot_be_requested_refuses_all()
    {
        Series.With(4, 1, "2027-01-01");
        foreach (var number in new[] { 1, 2, 3 }) AddBySonarr(1, number, isLink: true);

        await RefusedAsync(RefusalReason.NotReleased, () => RequestAsync([2, 4]));
        await RefusedAsync(RefusalReason.AlreadyInLibrary, () => RequestAsync([1, 2]));
        Assert.Equal(ErrorCode.InvalidInput, await FailsAsync(() => RequestAsync([2, 5])));
        Assert.Equal(ErrorCode.InvalidInput, await FailsAsync(() => RequestAsync([])));
        Assert.Equal(ErrorCode.SeriesNotFound, await FailsAsync(() => Server.Seasons.CreateAsync(7, [1], User, default)));
        Server.Seasons.Deny((await RequestAsync(2)).Id, null);
        await RefusedAsync(RefusalReason.Denied, () => RequestAsync([2, 3]));
        Server.Settings.SaveUserSeriesLimit(new UserSeriesLimit(User.UserId, UserLimitMode.Blocked, null));
        await RefusedAsync(RefusalReason.UserBlocked, () => RequestAsync([3]));

        Assert.Single(Store.GetBySeries(Id));
        Assert.Equal(
            [SeasonState.InLibrary, SeasonState.Denied, SeasonState.Requestable, SeasonState.NotAired],
            (await Server.Seasons.GetSeriesAsync(Id, default)).Seasons.Select(s => s.State));
    }

    [Fact]
    public async Task A_denied_season_can_be_requested_again_after_the_time_or_when_it_is_allowed()
    {
        AddEpisode("e1", 1, 1);
        var request = await RequestAsync(1);
        await WrongStatusAsync(async () => Server.Seasons.Deny((await RequestAsync(1)).Id, null)); // It is downloading.
        await Server.Seasons.StopAsync(request.Id, deleteFiles: true);
        var denied = Server.Seasons.Deny(request.Id, " Nem jó ");
        Assert.Equal((SeasonStatus.Denied, "Nem jó", null), (denied.Status, denied.DenialReason, denied.NextStepAt));
        await RefusedAsync(RefusalReason.Denied, () => RequestAsync(1, Admin));

        Server.Clock.Advance(TimeSpan.FromDays(90));
        var again = await RequestAsync(1);
        Assert.NotEqual(request.Id, again.Id);
        await Server.Seasons.StopAsync(again.Id, deleteFiles: true);
        Server.Seasons.Deny(again.Id, null);
        await WrongStatusAsync(async () => Server.Seasons.Allow((await RequestAsync(2)).Id));
        Assert.Null(Server.Seasons.Allow(again.Id).DeniedAt);
        Assert.Equal(SeasonStatus.Downloading, (await RequestAsync(1)).Status);
    }

    [Fact]
    public async Task An_admin_pauses_resumes_and_stops_everything_that_downloads()
    {
        foreach (var number in new[] { 1, 2 }) AddEpisode($"e{number}", 1, number);
        var request = await RequestAsync(1);
        await Server.Seasons.SetPausedAsync(request.Id, isPaused: true, default);
        Assert.All(Server.Services.Torrents, t => Assert.Equal("stoppedDL", t.State));
        await PassAsync();
        Assert.All(Server.Services.Torrents, t => Assert.Equal("stoppedDL", t.State));
        Assert.Equal((true, 0.25), await ViewAsync());
        await Server.Seasons.SetPausedAsync(request.Id, isPaused: false, default);
        Assert.Equal((false, 0.25), await ViewAsync());

        Complete("e1");
        await PassAsync();
        var stopped = await Server.Seasons.StopAsync(request.Id, deleteFiles: false);
        Assert.Equal(["S01E01 e1"], Links());
        Assert.Equal([FakeServices.HashOf("e1")], Server.Services.Torrents.Select(t => t.Hash));
        Assert.Equal(["e1"], stopped.Downloads.Select(d => d.TorrentId));
        await Server.PassAsync(TimeSpan.FromDays(1));
        Assert.Equal(SeasonStatus.Stopped, Find(request).Status);
        await WrongStatusAsync(() => Server.Seasons.StopAsync(request.Id, deleteFiles: true));
        await WrongStatusAsync(() => Server.Seasons.SetPausedAsync(request.Id, isPaused: true, default));

        async Task<(bool, double?)> ViewAsync()
        {
            var view = await Server.Get<SeasonViews>().ShowAsync(Find(request), Language.English, User, default);
            return (view.IsPaused, view.Progress);
        }
    }

    [Fact]
    public async Task Nothing_changes_when_qBittorrent_does_not_answer_a_stop()
    {
        AddPack("pack", 1, 1);
        var request = await RequestAsync(1);
        Server.Services.Down.Add("qbittorrent");
        await Assert.ThrowsAsync<Hopparr.Server.Downloads.QBittorrentUnreachableException>(() => Server.Seasons.StopAsync(request.Id, true));
        Assert.Equal((SeasonStatus.Downloading, 1), (Find(request).Status, Find(request).Downloads.Count));
    }

    [Fact]
    public async Task An_airing_season_can_be_stopped()
    {
        AddEpisode("e1", 3, 1);
        AddEpisode("e2", 3, 2);
        var request = await RequestAsync(3);
        Complete("e1");
        await PassAsync();

        await Server.Seasons.StopAsync(request.Id, deleteFiles: true);
        await PassUntilAsync(SecondAirsAt.AddDays(1), TimeSpan.FromHours(6));

        Assert.False(HasTorrent("e2"));
        Assert.Equal(["S03E01 e1"], Links());
    }

    [Fact]
    public async Task An_admins_release_replaces_links_once_it_is_complete_but_no_real_files()
    {
        var link = AddBySonarr(1, 1, isLink: true);
        AddBySonarr(1, 2, isLink: false);
        AddBySonarr(1, 3, isLink: true);
        AddPack("uhd", 1, 2, tags: "2160p.WEB-DL.HUN.ENG-A");

        var request = await Server.Seasons.DownloadAsync(Id, new DownloadSeriesRelease(1, "uhd", "The.Show.S01-S02.2160p"), Admin, default);
        Assert.Equal((SeasonStatus.Downloading, Admin.UserId), (request.Status, Assert.Single(request.Requesters).UserId));
        Assert.Equal(3, Torrent("uhd").Unwanted.Count);
        Assert.True((await ReleaseAsync("uhd")).IsDownloading);
        await PassAsync();
        Assert.True(File.Exists(link));

        Complete("uhd");
        await PassAsync();
        Assert.False(File.Exists(link));
        Assert.Equal(["S01E01 uhd", "S01E02 ..", "S01E03 uhd"], Links());
        Assert.Equal((SeasonStatus.Ready, null), (Find(request).Status, Find(request).NextStepAt));
        Assert.Equal((2, false), ((await ReleaseAsync("uhd")).InLibrary, (await ReleaseAsync("uhd")).IsDownloading));
        Assert.Equal(0, (await Server.Seasons.SearchReleasesAsync(Id, 2, null, default)).Single().InLibrary);

        async Task<FoundSeriesRelease> ReleaseAsync(string id) =>
            (await Server.Seasons.SearchReleasesAsync(Id, 1, null, default)).Single(f => f.Candidate.Release.Torrent.Id == id);
    }

    [Fact]
    public async Task An_admins_choice_goes_to_the_active_request_and_the_rest_is_searched()
    {
        LimitAll(0);
        var request = await RequestAsync(1);
        AddEpisode("e1", 1, 1, "2160p.WEB-DL.HUN.ENG-A");
        AddEpisode("e2", 1, 2);

        var chosen = await Server.Seasons.DownloadAsync(Id, new DownloadSeriesRelease(1, "e1", "The.Show.S01E01.2160p"), Admin, default);

        Assert.Equal((request.Id, SeasonStatus.Downloading), (chosen.Id, chosen.Status));
        Assert.Equal([("e1", true), ("e2", false)], chosen.Downloads.Select(d => (d.TorrentId!, d.IsChosen)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_admin_gets_a_deleted_episode_back_by_choosing_its_release_again(bool withTorrent)
    {
        AddEpisode("e1", 3, 1);
        var request = await RequestAsync(3);
        Complete("e1");
        await PassAsync();
        File.Delete(Directory.GetFiles(Server.Folders.Series, "*.mkv", SearchOption.AllDirectories).Single());
        Server.Services.ScanSeries();
        if (withTorrent) Server.Services.Torrents.Clear();
        await PassAsync();

        var chosen = await Server.Seasons.DownloadAsync(Id, new DownloadSeriesRelease(3, "e1", $"The.Show.S03E01.{Tags}"), Admin, default);
        Assert.Equal((request.Id, SeasonStatus.Downloading), (chosen.Id, chosen.Status));
        Complete("e1");
        await PassAsync();

        Assert.Equal(["S03E01 e1"], Links());
        Assert.Equal(SeasonStatus.Airing, Find(request).Status);
    }

    [Fact]
    public async Task A_release_that_has_nothing_of_the_season_fails()
    {
        AddPack("other", 2, 2);
        var request = await Server.Seasons.DownloadAsync(Id, new DownloadSeriesRelease(1, "other", "The.Show.S02"), Admin, default);

        Assert.Equal((SeasonStatus.Failed, ImportFailure.NoVideo), (request.Status, request.ImportFailure));
        Assert.Empty(Server.Services.Torrents);
        Assert.Contains("egy letöltött részt nem sikerült", Assert.Single(await Server.AlertsAsync()));
    }

    [Fact]
    public async Task An_admin_assigns_files_of_any_torrent_to_episodes()
    {
        var foreign = new FakeTorrent("abc", Server.Folders.Downloads) { Name = "Mixed" };
        Server.Services.Torrents.Add(foreign);
        Server.AddFile(foreign, "Mixed/first part.mkv");
        Server.AddFile(foreign, "Mixed/S01E02.mkv");
        Server.AddFile(foreign, "Mixed/other.mkv");
        foreign.Priorities["Mixed/other.mkv"] = 0;
        foreign.State = "stoppedUP";
        Assert.Equal(
            [("Mixed/S01E02.mkv", 1, 2), ("Mixed/first part.mkv", null, null), ("Mixed/other.mkv", null, null)],
            (await Server.Seasons.GetVideosAsync("abc", default)).OrderBy(v => v.Path, StringComparer.Ordinal).Select(v => (v.Path, v.Season, v.Episode)));

        foreach (var files in new EpisodeFileChoice[][] { [], [new("x.mkv", 1)], [new("Mixed/S01E02.mkv", 0)], [new("Mixed/S01E02.mkv", 1), new("Mixed/other.mkv", 1)] })
            Assert.Equal(ErrorCode.InvalidInput, await FailsAsync(() => ImportAsync(files)));

        var request = await ImportAsync(new EpisodeFileChoice("Mixed/first part.mkv", 1), new("Mixed/S01E02.mkv", 3));
        Assert.Equal((SeasonStatus.NotFound, "stoppedUP"), (request.Status, foreign.State)); // The second episode was searched for.
        await PassAsync();
        Assert.Equal(["S01E01 Mixed", "S01E03 Mixed"], Links());
        Assert.Equal(SeasonStatus.NotFound, Find(request).Status);

        // The next choice from the same torrent downloads what it needs, and the first one stays.
        await ImportAsync(new EpisodeFileChoice("Mixed/other.mkv", 2));
        await PassAsync(3);
        Assert.Empty(foreign.Unwanted);
        Assert.Equal((1, 6), (foreign.PriorityOf("Mixed/first part.mkv"), foreign.PriorityOf("Mixed/other.mkv"))); // The first one is complete.
        Assert.Equal(["S01E01 Mixed", "S01E02 Mixed", "S01E03 Mixed"], Links());
        Assert.Equal(SeasonStatus.Ready, Find(request).Status);

        Task<SeasonRequest> ImportAsync(params EpisodeFileChoice[] files) =>
            Server.Seasons.ImportAsync(Id, new ImportEpisodes("abc", 1, files), Admin, default);
    }

    [Fact]
    public async Task Search_leaves_out_series_that_have_not_started_and_those_that_are_complete()
    {
        Server.Services.Tvdb.Add(new FakeSeries(43, "The Show Next", "tt0000201") { FirstAired = "2027-01-01" }).With(1, 1, "2027-01-01");
        Server.Services.Tvdb.Add(new FakeSeries(44, "Other Show", "tt0000202")).With(1, 1, "2021-01-01");
        Server.Services.Tvdb.Add(new FakeSeries(45, "Old Show", "tt0000203") { Status = "Ended" }).With(1, 1, "2021-01-01").With(2, 1, null);
        var path = Path.Combine(Server.Folders.Series, "Old Show (2021) [imdbid-tt0000203]", "Season 01", "Old Show S01E01.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "video");
        AddBySonarr(1, 1, isLink: true);
        Server.Services.Tvdb.Requests.Clear();

        Assert.Equal([(Id, true), (44, false)], await SearchAsync("show"));
        Assert.DoesNotContain(Server.Services.Tvdb.Requests, r => r.Contains("/44/")); // Jellyfin does not have it.
        Assert.Equal([(Id, true)], await SearchAsync($"https://www.imdb.com/title/{Imdb}/"));
        Assert.Empty(await SearchAsync("tt0000203"));
        Assert.Empty(await SearchAsync("tt0000201"));
        Assert.Empty(await SearchAsync("tt9999999"));

        // An admin finds them all the same.
        var all = await Server.Seasons.FindSeriesAsync("show", Language.English, default);
        Assert.Equal([(Id, true), (43, false), (44, false), (45, true)], all.Select(f => (f.Hit.TvdbId, f.IsInLibrary)).Order());

        async Task<IEnumerable<(int, bool)>> SearchAsync(string query) =>
            (await Server.Seasons.SearchAsync(query, Language.English, default)).Select(f => (f.Hit.TvdbId, f.IsInLibrary)).ToList();
    }

    private Task<IReadOnlyList<SeasonRequest>> RequestAsync(int[] seasons) => base.RequestAsync(seasons);

    private void LimitAll(int seasons) => Server.Settings.Save(ServerSettings.Default with { GlobalSeriesLimit = new SeasonLimit(seasons, 7) });

    private static async Task<ErrorCode> FailsAsync(Func<Task> action) => (await Assert.ThrowsAsync<ApiException>(action)).Code;
}
