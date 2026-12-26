using System.Net;
using Hopparr.Server.Library;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Shows;

/// <summary>Seasons that are over: packs, shared torrents and what goes wrong with them.</summary>
public sealed class SeasonWorkflowTests : SeasonScenario
{
    [Fact]
    public async Task A_finished_season_comes_as_a_pack_one_episode_after_the_other()
    {
        AddPack("pack", 1, 1);
        AddEpisode("one", 1, 1);

        var request = await RequestAsync(1);
        Assert.Equal((RequestStatus.Downloading, "pack"), (request.Status, Assert.Single(request.Downloads).Key));
        Assert.Contains("name=stopped\r\n\r\ntrue", Assert.Single(Server.Services.AddedTorrents));
        Assert.Contains("sequentialDownload", Server.Services.AddedTorrents[0]);
        Assert.Equal(("downloading", 4), (Torrent("pack").State, Wanted("pack").Length));

        Complete("pack", FileOf("pack", 1, 1));
        await PassAsync();
        Assert.Equal(["S01E01 pack"], Links());
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);

        Complete("pack");
        await PassAsync(1);
        Assert.Equal(RequestStatus.Downloading, Find(request).Status); // Jellyfin has not been asked yet.
        await PassAsync(1);
        Assert.Equal(["S01E01 pack", "S01E02 pack", "S01E03 pack"], Links());
        Assert.Equal((RequestStatus.Ready, null, null), (Find(request).Status, Find(request).NextStepAt, Find(request).NextSearchAt));
        Assert.Equal(["/Items/series/Refresh", "/Items/series/Refresh"], Server.Services.Scans);
        Assert.Equal(1, Server.Site.Searches);
        Assert.Empty(await Server.AlertsAsync());
    }

    [Fact]
    public async Task Everything_is_scanned_when_the_library_scan_misses_the_episodes_and_then_they_count_as_there()
    {
        Server.Services.FindsSeries = false;
        AddPack("pack", 1, 1);
        var request = await RequestAsync(1);
        Complete("pack");

        await PassAsync(13);
        Assert.Equal(["/Items/series/Refresh", "/Library/Refresh"], Server.Services.Scans);
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);
        await PassAsync(13);
        Assert.Equal(2, Server.Services.Scans.Count);
        Assert.Equal(RequestStatus.Ready, Find(request).Status);
    }

    [Fact]
    public async Task Single_episodes_are_used_when_no_pack_fits_and_an_old_season_waits_for_no_pack()
    {
        Server.Site.Add(Imdb, "huge", "The.Show.S01.1080p.WEB-DL.HUN.ENG-A", gib: 60);
        for (var episode = 1; episode <= 3; episode++) AddEpisode($"e{episode}", 1, episode);

        var request = await RequestAsync(1);
        Assert.Equal(["e1", "e2", "e3"], request.Downloads.Select(d => d.Key));
        foreach (var id in new[] { "e1", "e2", "e3" }) Complete(id);
        await PassAsync();

        Assert.Equal(["S01E01 e1", "S01E02 e2", "S01E03 e3"], Links());
        Assert.Equal((RequestStatus.Ready, null, null), (Find(request).Status, Find(request).NextStepAt, Find(request).NextSearchAt));
        Assert.Equal(1, Server.Site.Searches);
    }

    [Fact]
    public async Task Another_season_later_extends_the_same_torrent_without_a_search()
    {
        AddPack("both", 1, 2);
        var first = await RequestAsync(1);
        Assert.Equal(["S01/the.show.s01e01.mkv", "S01/the.show.s01e02.mkv", "S01/the.show.s01e03.mkv", "The.Show.S01-S02." + Tags + ".nfo"], Wanted("both"));
        Complete("both");
        await PassAsync();
        Assert.Equal(RequestStatus.Ready, Find(first).Status);

        Server.Site.Failure = new SiteLayoutException("ncore", "not needed");
        var second = await RequestAsync(2);
        Assert.Equal(RequestStatus.Downloading, second.Status);
        Assert.Equal((1, 1), (Server.Site.Searches, Server.Services.Torrents.Count));
        Assert.Empty(Torrent("both").Unwanted); // Every season in it is requested.

        await PassAsync();
        Assert.Equal(3, Links().Length);
        Complete("both");
        await PassAsync();
        Assert.Equal(6, Links().Length);
        Assert.Equal(RequestStatus.Ready, Find(second).Status);
    }

    [Fact]
    public async Task All_seasons_at_once_share_a_torrent_and_a_listing()
    {
        AddPack("both", 1, 2);
        AddEpisode("new", 3, 1);

        var requests = await RequestAsync([3, 1, 2, 1]);

        Assert.Equal([1, 2, 3], requests.Select(r => r.Season));
        Assert.Equal(["both", "both", "new"], requests.Select(r => Assert.Single(r.Downloads).Key));
        Assert.Empty(Torrent("both").Unwanted);
        Assert.Equal((1, 2), (Server.Site.Searches, Server.Services.AddedTorrents.Count));
        Complete("both");
        Complete("new");
        await PassAsync();
        Assert.Equal([RequestStatus.Ready, RequestStatus.Ready, RequestStatus.Airing], requests.Select(r => Find(r).Status));
    }

    [Fact]
    public async Task The_first_two_episodes_of_each_season_come_first()
    {
        AddPack("three", 1, 3, episodes: 4);
        // Two episodes in a file are one video, and samples are none.
        Server.Services.Contents["three"] =
        [
            .. Server.Services.Contents["three"].Where(f => f.Name != FileOf("three", 1, 1) && f.Name != FileOf("three", 1, 2)),
            ("three/S01/the.show.s01e01-e02.mkv", 200), ("three/S01/Sample/sample-the.show.s01e01.mkv", 1),
        ];

        await RequestAsync([1, 2]);
        string[] both =
        [
            "S01/Sample/sample-the.show.s01e01.mkv 1", "S01/the.show.s01e01-e02.mkv 7", "S01/the.show.s01e03.mkv 6", "S01/the.show.s01e04.mkv 1",
            "S02/the.show.s02e01.mkv 7", "S02/the.show.s02e02.mkv 6", "S02/the.show.s02e03.mkv 1", "S02/the.show.s02e04.mkv 1",
        ];
        Assert.Equal(both, Priorities("three", 1, 2));
        Assert.All(Priorities("three", 3), f => Assert.EndsWith(" 0", f));

        // What an admin changes in qBittorrent stays, also when another season is added.
        Torrent("three").Priorities[FileOf("three", 2, 4)] = 7;
        await PassAsync();
        await RequestAsync(3);
        both[^1] = "S02/the.show.s02e04.mkv 7";
        Assert.Equal(both, Priorities("three", 1, 2));
        Assert.Equal(
            ["S03/the.show.s03e01.mkv 7", "S03/the.show.s03e02.mkv 6", "S03/the.show.s03e03.mkv 1", "S03/the.show.s03e04.mkv 1"], Priorities("three", 3));
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(true, HttpStatusCode.Forbidden)] // The download goes on without it.
    [InlineData(false, HttpStatusCode.OK)]
    public async Task Only_a_complete_torrent_that_gets_more_files_gets_an_unreachable_peer_if_that_is_turned_on(bool isOn, HttpStatusCode answer)
    {
        Server.Settings.Update(_ => ServerSettings.Default with { AddsUnreachablePeer = isOn });
        Server.Services.PeersAnswer = answer;
        AddPack("three", 1, 3);

        await RequestAsync(1);
        await RequestAsync(2); // It is not complete yet, so it is connected to its seeds.
        Complete("three");
        await PassAsync();
        Assert.Empty(Torrent("three").AddedPeers);

        var request = await RequestAsync(3);
        await PassAsync();
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);
        Complete("three");
        await PassAsync();
        Assert.Equal((RequestStatus.Airing, 7), (Find(request).Status, Links().Length)); // One has aired.

        // An admin wants it again, but nothing of it is missing.
        await Server.Seasons.DownloadAsync(Id, new DownloadSeriesRelease(1, "three", "The.Show.S01-S03"), Admin, default);
        await PassAsync();
        Assert.Equal(isOn ? ["127.0.0.1:9 downloading"] : [], Torrent("three").AddedPeers);
        Assert.Empty(await Server.AlertsAsync());
    }

    [Fact]
    public async Task A_single_video_is_downloaded_from_its_beginning_on()
    {
        AddEpisode("e1", 3, 1);

        await RequestAsync(3);

        Assert.Equal(["S03/the.show.s03e01.mkv 1"], Priorities("e1", 3));
    }

    [Fact]
    public async Task Episodes_of_a_torrent_that_runs_already_are_put_in_order_without_a_stop()
    {
        AddPack("pack", 1, 1);
        var running = new FakeTorrent(FakeServices.HashOf("pack"), Server.Folders.Downloads);
        running.Files.AddRange(Server.Services.Contents["pack"].Select(f => (f.Name, f.Megabytes * 1_000_000L, 0.1)));
        Server.Services.Torrents.Add(running);

        await RequestAsync(1);

        Assert.Equal(["S01/the.show.s01e01.mkv 7", "S01/the.show.s01e02.mkv 6", "S01/the.show.s01e03.mkv 1"], Priorities("pack", 1));
        Assert.Equal(0, running.Stops);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public async Task A_shared_torrent_shrinks_with_the_first_stop_and_goes_with_the_second(int first, int second)
    {
        AddPack("three", 1, 2);
        Server.Services.Contents["three"] = [.. Server.Services.Contents["three"], (FileOf("three", 3, 1), 100)]; // A season nobody asks for.
        var requests = await RequestAsync([1, 2]);
        Assert.Equal([FileOf("three", 3, 1)], Torrent("three").Unwanted);

        await Server.Seasons.StopAsync(requests[first - 1].Id, deleteFiles: true);
        Assert.Equal([$"S0{second}"], Wanted("three").Where(n => n.StartsWith('S')).Select(n => n[..3]).Distinct());
        await PassAsync();
        Assert.Equal(RequestStatus.Downloading, Find(requests[second - 1]).Status);

        await Server.Seasons.StopAsync(requests[second - 1].Id, deleteFiles: true);
        Assert.Empty(Server.Services.Torrents);
    }

    [Fact]
    public async Task Stopping_a_season_leaves_the_finished_one_and_its_torrent()
    {
        AddPack("both", 1, 2);
        await RequestAsync(1);
        Complete("both");
        await PassAsync();
        var second = await RequestAsync(2);
        Complete("both", FileOf("both", 2, 1));
        await PassAsync();

        var stopped = await Server.Seasons.StopAsync(second.Id, deleteFiles: true);

        Assert.Equal((RequestStatus.Stopped, null), (stopped.Status, stopped.NextStepAt));
        Assert.Equal(["S01E01 both", "S01E02 both", "S01E03 both", "S02E01 both"], Links());
        Assert.Equal([FileOf("both", 2, 2), FileOf("both", 2, 3)], Torrent("both").Unwanted.Order());

        // Approving it again goes on where it was.
        var approved = await Server.Seasons.ApproveAsync(second.Id, default);
        Assert.Equal((RequestStatus.Downloading, 1), (approved.Status, Server.Services.Torrents.Count));
        Assert.Empty(Torrent("both").Unwanted);
        Complete("both");
        await PassAsync();
        Assert.Equal((RequestStatus.Ready, 6), (Find(second).Status, Links().Length));
    }

    [Fact]
    public async Task A_pack_without_the_wanted_episodes_is_dropped_and_not_picked_again()
    {
        AddPack("wrong", 1, 1);
        Server.Services.Contents["wrong"] = [(FileOf("wrong", 2, 1), 100)];
        AddEpisode("e1", 1, 1);

        var request = await RequestAsync(1);

        Assert.Equal(["e1"], request.Downloads.Select(d => d.Key));
        Assert.Equal(["wrong"], request.RejectedTorrents);
        Assert.False(HasTorrent("wrong"));
        await PassUntilAsync(Server.Clock.GetUtcNow().AddDays(1), TimeSpan.FromHours(1));
        Assert.Equal(2, Server.Services.AddedTorrents.Count);
    }

    [Fact]
    public async Task What_a_pack_lacks_is_searched_elsewhere()
    {
        AddPack("two", 1, 1, episodes: 2);
        AddEpisode("e3", 1, 3);

        var request = await RequestAsync(1);

        Assert.Equal([("two", "1,2"), ("e3", "3")], request.Downloads.Select(d => (d.Key, string.Join(',', d.Episodes))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_Sonarr_has_brought_stays_as_it_is(bool isLink)
    {
        var path = AddBySonarr(1, 2, isLink);
        AddPack("pack", 1, 1);

        var request = await RequestAsync(1);
        Assert.Equal([1, 3], Assert.Single(request.Downloads).Episodes);
        Assert.Empty(Torrent("pack").Unwanted);
        Complete("pack");
        await PassAsync();

        Assert.Equal((RequestStatus.Ready, 3), (Find(request).Status, Links().Length));
        Assert.True(File.Exists(path));
        Assert.Equal(isLink ? "sonarr" : "..", Links()[1].Split(' ')[1]);
    }

    [Fact]
    public async Task What_Sonarr_brings_while_a_pack_downloads_is_not_replaced()
    {
        AddPack("pack", 1, 1);
        var request = await RequestAsync(1);
        AddBySonarr(1, 2, isLink: true);
        Complete("pack");
        await PassAsync();

        Assert.Equal(["S01E01 pack", "S01E02 sonarr", "S01E03 pack"], Links());
        Assert.Equal(RequestStatus.Ready, Find(request).Status);
    }

    [Theory]
    [InlineData(null, FailureReason.TorrentMissing, "eltűnt")]
    [InlineData("error", FailureReason.TorrentBroken, "hibát jelez")]
    public async Task A_lost_torrent_fails_the_season_once_and_leaves_what_is_there(string? state, FailureReason reason, string alert)
    {
        AddPack("pack", 1, 1);
        AddEpisode("e1", 3, 1);
        var other = await RequestAsync(3);
        var request = await RequestAsync(1);
        Complete("pack", FileOf("pack", 1, 1));
        await PassAsync();
        if (state is null) Server.Services.Torrents.Remove(Torrent("pack"));
        else Torrent("pack").State = state;

        await Server.PassAsync(CheckInterval);
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);
        for (var i = 0; i < 6; i++) await Server.PassAsync(TimeSpan.FromMinutes(1));

        var failed = Find(request);
        Assert.Equal((RequestStatus.Failed, reason, null, null), (failed.Status, failed.Failure, failed.NextStepAt, failed.NextSearchAt));
        Assert.Equal(["S01E01 pack"], Links());
        Assert.Contains(alert, Assert.Single(await Server.AlertsAsync()));
        Assert.Contains(@"**A \*sorozat\*** S01, kérte: Kovács\_Béla", (await Server.AlertsAsync())[0]);
        Assert.Equal(RequestStatus.Downloading, Find(other).Status);

        Server.Services.Torrents.RemoveAll(t => t.Hash == FakeServices.HashOf("pack"));
        var approved = await Server.Seasons.ApproveAsync(request.Id, default);
        Assert.Equal((RequestStatus.Downloading, null), (approved.Status, approved.Failure));
        Assert.Equal([2, 3], approved.Downloads.Where(d => d.IsDownloading).SelectMany(d => d.Pending));
    }

    [Fact]
    public async Task A_torrent_that_is_missing_only_once_goes_on()
    {
        AddPack("pack", 1, 1);
        var request = await RequestAsync(1);
        var torrent = Torrent("pack");
        for (var i = 0; i < 2; i++)
        {
            Server.Services.Torrents.Clear();
            await Server.PassAsync(CheckInterval);
            Server.Services.Torrents.Add(torrent); // qBittorrent was only starting.
            await Server.PassAsync(CheckInterval);
        }
        Assert.Equal((RequestStatus.Downloading, 0), (Find(request).Status, Find(request).Problems));
    }

    [Theory]
    [InlineData("jellyfin")]
    [InlineData("qbittorrent")]
    public async Task An_unreachable_service_is_not_a_failure(string host)
    {
        AddPack("pack", 1, 1);
        var request = await RequestAsync(1);
        Complete("pack");
        Server.Services.Down.Add(host);
        for (var i = 0; i < 20; i++) await Server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);

        Server.Services.Down.Clear();
        for (var i = 0; i < 3; i++) await Server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal((RequestStatus.Ready, 3), (Find(request).Status, Links().Length));
        Assert.Empty(await Server.AlertsAsync());
    }

    [Fact]
    public async Task A_torrent_that_could_not_be_added_yet_is_added_later()
    {
        AddPack("pack", 1, 1);
        Server.Services.Errors["qbittorrent"] = HttpStatusCode.BadGateway;
        var request = await RequestAsync(1);
        Assert.Equal((RequestStatus.Downloading, null), (request.Status, Assert.Single(request.Downloads).Hash));

        await Server.RestartAsync();
        Server.Services.Errors.Clear();
        await Server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal((FakeServices.HashOf("pack"), 1), (Assert.Single(Find(request).Downloads).Hash, Server.Site.Searches));
    }

    [Fact]
    public async Task Every_phase_goes_on_after_a_restart()
    {
        AddPack("both", 1, 2);
        Server.Site.Delay = new TaskCompletionSource().Task;
        var creating = RequestAsync(1);
        await WaitUntilAsync(() => Server.Site.Searches == 1);
        Server.Clock.Advance(TimeSpan.FromSeconds(5));
        var request = (await creating);
        Assert.Equal(RequestStatus.Searching, request.Status);

        await Server.RestartAsync(); // While searching.
        Server.Site.Delay = Task.CompletedTask;
        await PassAsync(1);
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);

        // The torrent was added, but Hopparr stopped before it had chosen the files and saved that.
        Store.TrySave(Find(request) with
        {
            Downloads = [Find(request).Downloads[0] with { Hash = null, Stage = DownloadStage.Queued }], NextStepAt = Server.Clock.GetUtcNow(),
        });
        Torrent("both").Priorities.Clear();
        Torrent("both").State = "stoppedDL";
        await Server.RestartAsync();
        await PassAsync(1);
        Assert.Equal((3, "downloading"), (Torrent("both").Unwanted.Count, Torrent("both").State));

        // Episodes were linked, but not saved.
        Complete("both", FileOf("both", 1, 1));
        var before = Find(request);
        await PassAsync(1);
        Store.TrySave(before with { Version = Find(request).Version });
        await Server.RestartAsync();
        Complete("both");
        await PassAsync(3);
        Assert.Equal((RequestStatus.Ready, 3), (Find(request).Status, Links().Length));
        Assert.Single(Server.Services.Torrents);
        Assert.Empty(await Server.AlertsAsync());
    }

    [Fact]
    public async Task Searches_wait_for_a_new_login_and_resume_after_it()
    {
        AddPack("pack", 1, 1);
        Server.Site.Failure = new SiteLoginRequiredException("ncore");
        var request = await RequestAsync(1);
        await Server.PassAsync(TimeSpan.FromHours(7));
        Assert.Equal((RequestStatus.Searching, 1), (Find(request).Status, Server.Site.Searches));
        Assert.Contains("bejelentkezés", Assert.Single(await Server.AlertsAsync()));

        Server.Get<SiteMonitor>().SaveCredentials(new SiteCredentials("me", "password"));
        await Server.Get<SiteMonitor>().LoginAsync(null, default);
        await Server.PassAsync(TimeSpan.Zero);
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);
    }

    [Fact]
    public async Task A_changed_site_is_never_reported_as_not_found()
    {
        AddPack("pack", 1, 1);
        Server.Site.Failure = new SiteLayoutException("ncore", "no table");
        var request = await RequestAsync(1);
        await Server.PassAsync(TimeSpan.FromHours(7));
        Assert.Equal((RequestStatus.Searching, 2), (Find(request).Status, Server.Site.Searches));
        Assert.Contains("megváltozott", Assert.Single(await Server.AlertsAsync()));
    }

    [Fact]
    public async Task A_season_that_is_not_found_is_alerted_once_and_downloaded_when_it_turns_up()
    {
        var request = await RequestAsync(1);
        Assert.Equal(RequestStatus.NotFound, request.Status);
        Assert.Contains("S01, kérte: Kovács\\_Béla: nem találtam megfelelő kiadást", Assert.Single(await Server.AlertsAsync()));

        await Server.PassAsync(TimeSpan.FromHours(5));
        Assert.Equal(1, Server.Site.Searches); // An old season is searched every 6 hours from the start.
        await Server.PassAsync(TimeSpan.FromHours(1));
        Assert.Equal(2, Server.Site.Searches);

        AddPack("pack", 1, 1);
        await Server.PassAsync(TimeSpan.FromHours(6));
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);
        Assert.Single(await Server.AlertsAsync());
    }

    [Fact]
    public async Task Two_requests_of_a_series_at_the_same_time_share_the_torrent()
    {
        AddPack("both", 1, 2);
        var answers = await Task.WhenAll(RequestAsync(1), RequestAsync(2, OtherUser), RequestAsync(1, Admin));

        Assert.Equal(answers[0].Id, answers[2].Id);
        Assert.Single(Server.Services.Torrents);
        Assert.Empty(Torrent("both").Unwanted);
        Assert.Equal(1, Server.Site.Searches);
    }

    [Fact]
    public async Task A_broken_series_folder_holds_the_episodes_and_is_alerted_once()
    {
        AddPack("pack", 1, 1);
        var request = await RequestAsync(1);
        Complete("pack");
        Directory.Move(Server.Folders.Series, Server.Folders.Series + "-gone");
        for (var i = 0; i < 10; i++) await Server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);
        Assert.Single(await Server.AlertsAsync());

        Directory.Move(Server.Folders.Series + "-gone", Server.Folders.Series);
        await Server.PassAsync(TimeSpan.FromMinutes(1));
        await PassAsync();
        Assert.Equal(RequestStatus.Ready, Find(request).Status);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
    [Fact]
    public async Task A_folder_from_Sonarr_gets_the_right_name_and_nothing_is_downloaded_again()
    {
        // The third season airs. Its first episode and the older seasons are from Sonarr.
        AddBySonarr(1, 1, isLink: true);
        foreach (var (season, episode) in new[] { (1, 2), (1, 3), (3, 1) }) AddBySonarr(season, episode, isLink: season == 1);
        var (right, sonarr) = (Path.Combine(Server.Folders.Series, Folder), Path.Combine(Server.Folders.Series, "The Show [tvdbid-42]"));
        Directory.Move(right, sonarr);
        Server.Services.ScanSeries();
        Server.Services.FindsSeries = false; // Jellyfin takes its time.
        AddEpisode("e1", 1, 1);
        AddEpisode("late", 3, 2);
        AddEpisode("again", 3, 1);
        var request = await RequestAsync(3);
        await PassUntilAsync(SecondAirsAt.AddHours(1), TimeSpan.FromMinutes(15));

        Complete("late");
        await PassAsync(4);

        Assert.False(Directory.Exists(sonarr));
        Assert.Equal(5, Directory.GetFiles(right, "*.mkv", SearchOption.AllDirectories).Length);
        Assert.Equal(["late"], Server.Services.Torrents.Select(t => t.Files[0].Name.Split('/')[0]));
        Assert.Equal(RequestStatus.Downloading, Find(request).Status); // Until Jellyfin has the new one.

        Server.Services.ScanSeries();
        await PassAsync();
        Assert.Equal((RequestStatus.Airing, 1), (Find(request).Status, Server.Services.Torrents.Count));
    }

    [Fact]
    public async Task Other_seasons_know_where_their_episodes_went()
    {
        AddPack("pack", 1, 2);
        await RequestAsync([1, 2]);
        await PassAsync();
        Complete("pack", FileOf("pack", 1, 1), FileOf("pack", 2, 1));
        await PassAsync();
        var (right, wrong) = (Path.Combine(Server.Folders.Series, Folder), Path.Combine(Server.Folders.Series, "The Show [tvdbid-42]"));
        Directory.Move(right, wrong);
        var moves = Store.GetBySeries(Id).SelectMany(r => r.Links).ToDictionary(l => l.VideoPath, l => l.VideoPath.Replace(right, wrong));
        Store.MovePaths(moves);
        Server.Services.ScanSeries();

        Complete("pack", FileOf("pack", 1, 2));
        await PassAsync();

        Assert.False(Directory.Exists(wrong));
        Assert.All(Store.GetBySeries(Id).SelectMany(r => r.Links), l => Assert.Equal(l.Target, LibraryFolder.TargetOf(l.VideoPath)));
        Assert.Equal(3, Links().Length);
    }

    [Fact]
    public async Task A_request_whose_import_fails_after_a_rename_knows_where_its_episodes_went()
    {
        AddPack("pack", 1, 1);
        var request = await RequestAsync(1);
        await PassAsync();
        Complete("pack", FileOf("pack", 1, 1));
        await PassAsync();
        var (right, wrong) = (Path.Combine(Server.Folders.Series, Folder), Path.Combine(Server.Folders.Series, "The Show [tvdbid-42]"));
        Directory.Move(right, wrong);
        Store.MovePaths(Find(request).Links.ToDictionary(l => l.VideoPath, l => l.VideoPath.Replace(right, wrong)));
        Server.Services.ScanSeries();

        Complete("pack", FileOf("pack", 1, 2));
        File.Delete(Path.Combine(Server.Folders.Downloads, FileOf("pack", 1, 2)));
        await PassAsync();
        Assert.False(Directory.Exists(wrong));
        var link = Assert.Single(Find(request).Links);
        Assert.Equal(link.Target, LibraryFolder.TargetOf(link.VideoPath));

        Complete("pack");
        for (var i = 0; i < 3; i++) await Server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(RequestStatus.Ready, Find(request).Status);
    }

    [Fact]
    public async Task Stopping_keeps_the_files_while_the_other_library_is_not_mounted()
    {
        AddPack("pack", 1, 1);
        var request = await RequestAsync(1);
        Complete("pack", FileOf("pack", 1, 1));
        Server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Film", null, "1", Path.Combine(Server.Folders.Library, "Film/film.mkv"))); // Its disk is gone.

        await Server.Seasons.StopAsync(request.Id, deleteFiles: true);

        Assert.False(HasTorrent("pack"));
        Assert.True(File.Exists(Path.Combine(Server.Folders.Downloads, FileOf("pack", 1, 1))));
    }
}
