using Hopparr.Server.Api;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Shows;

/// <summary>A season that is requested while it airs, from its first episode to the pack that replaces them.</summary>
public sealed class AiringSeasonTests : SeasonScenario
{
    private static readonly TimeSpan Quarter = TimeSpan.FromMinutes(15);

    [Fact]
    public async Task A_season_is_followed_from_its_first_episode_to_the_pack()
    {
        Server.Site.RequiredSeedSecondsPerByte = 20; // 10,000 seconds, of which 3,600 are over.
        AddEpisode("e1", 3, 1);
        AddPack("fake", 3, 3); // No pack is believed before the finale.
        var request = await RequestAsync(3);
        Assert.Equal(["e1"], request.Downloads.Select(d => d.TorrentId));
        Complete("e1");
        await PassAsync();
        Assert.Equal((RequestStatus.Airing, SecondAirsAt), (Find(request).Status, (await ViewAsync(request)).NextAirsAt));
        Server.Site.Remove("fake");

        // Nothing is searched until the next episode airs.
        await PassUntilAsync(SecondAirsAt - Quarter, TimeSpan.FromHours(1));
        Assert.Equal(1, Server.Site.Searches);
        await PassUntilAsync(SecondAirsAt, Quarter);
        Assert.Equal((RequestStatus.NotFound, 2), (Find(request).Status, Server.Site.Searches));
        await PassUntilAsync(SecondAirsAt.AddHours(2), Quarter);
        Assert.Equal(10, Server.Site.Searches);
        AddEpisode("e2", 3, 2);
        await Server.PassAsync(Quarter);
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);
        Complete("e2");
        await PassAsync();
        Assert.Equal(RequestStatus.Airing, Find(request).Status);

        AddEpisode("e3", 3, 3);
        await PassUntilAsync(FinaleAirsAt, TimeSpan.FromHours(1));
        Complete("e3");
        await PassAsync();
        Assert.Equal(RequestStatus.Ready, Find(request).Status);
        Assert.Equal(["S03E01 e1", "S03E02 e2", "S03E03 e3"], Links());

        // The same rhythm looks for the pack, and the request stays Ready.
        AddPack("english", 3, 3, tags: "720p.WEB-DL-B", isHungarian: false);
        Server.Site.TechInfo["english"] = new TechInfo(new HashSet<string> { "en" }, new HashSet<string> { "hu" }, 1280, 720);
        var searches = Server.Site.Searches;
        await PassUntilAsync(FinaleAirsAt.AddHours(5), Quarter);
        Assert.InRange(Server.Site.Searches - searches, 18, 20);
        Assert.False(HasTorrent("english"));
        AddPack("pack", 3, 3);
        await PassUntilAsync(FinaleAirsAt.AddHours(6), Quarter);
        Assert.True(HasTorrent("pack"));
        Assert.Equal((RequestStatus.Ready, null), (Find(request).Status, (await ViewAsync(request)).Progress));

        // Each link switches when its episode is there.
        Complete("pack", FileOf("pack", 3, 2));
        await PassAsync();
        Assert.Equal(["S03E01 e1", "S03E02 pack", "S03E03 e3"], Links());
        Assert.Equal((RequestStatus.Ready, 4), (Find(request).Status, Server.Services.Torrents.Count));
        await Server.RestartAsync();
        Complete("pack");
        await PassAsync();
        Assert.Equal(["S03E01 pack", "S03E02 pack", "S03E03 pack"], Links());

        // The old torrents seed as long as they must, unless the site has dropped them.
        Assert.Equal(4, Server.Services.Torrents.Count);
        await Server.RestartAsync();
        Torrent("e1").TrackerError = "unregistered torrent";
        await Server.PassAsync(TimeSpan.FromHours(1));
        Assert.False(HasTorrent("e1"));
        Assert.True(HasTorrent("e2"));
        Assert.False(File.Exists(Path.Combine(Server.Folders.Downloads, FileOf("e1", 3, 1))));
        Torrent("e2").SeedingSeconds = Torrent("e3").SeedingSeconds = 10_000;
        await Server.PassAsync(TimeSpan.FromHours(1));
        Assert.Equal([FakeServices.HashOf("pack")], Server.Services.Torrents.Select(t => t.Hash));

        var done = Find(request);
        Assert.Equal((RequestStatus.Ready, null, null, 1), (done.Status, done.NextStepAt, done.NextSearchAt, done.Downloads.Count));
        Assert.Equal(["S03E01 pack", "S03E02 pack", "S03E03 pack"], Links());
        Assert.Empty(await Server.AlertsAsync());
    }

    [Fact]
    public async Task An_episode_that_is_accepted_only_days_later_is_alerted_once()
    {
        AddEpisode("e1", 3, 1);
        var request = await RequestAsync(3);
        Complete("e1");
        await PassAsync();
        AddEpisode("cam", 3, 2, "HDCAM.HUN-X");

        await PassUntilAsync(SecondAirsAt.AddHours(23), Quarter);
        Assert.Empty(await Server.AlertsAsync());
        await PassUntilAsync(SecondAirsAt.AddDays(3), Quarter);
        Assert.Contains("S03, kérte: Kovács\\_Béla: még mindig nincs megfelelő kiadás (S03E02)", Assert.Single(await Server.AlertsAsync()));
        Assert.Equal(1 + 96 + 48, Server.Site.Searches, tolerance: 2);

        AddEpisode("e2", 3, 2);
        await PassUntilAsync(SecondAirsAt.AddDays(3).AddHours(1), Quarter);
        Complete("e2");
        await PassAsync();
        Assert.Equal((RequestStatus.Airing, 2), (Find(request).Status, Links().Length));
        Assert.Single(await Server.AlertsAsync());
    }

    [Fact]
    public async Task Several_missing_episodes_are_one_message_that_survives_a_change_of_status()
    {
        Server.Settings.Update(_ => ServerSettings.Default with { MissingEpisodeDays = 5 });
        Series.With(3, 4, "2026-01-08").With(3, 5, "2026-01-08");
        AddEpisode("e1", 3, 1);
        var request = await RequestAsync(3);
        Complete("e1");
        Server.Accounts.SaveDiscordWebhook(null); // Messages wait.
        await PassUntilAsync(SecondAirsAt, TimeSpan.FromHours(1));
        Assert.Equal([4, 5], Find(request).AlertedEpisodes);

        AddEpisode("e2", 3, 2);
        await Server.PassAsync(Quarter);
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);
        Server.Accounts.SaveDiscordWebhook(new Uri("https://discord.com/api/webhooks/1/token"));
        Assert.Contains("(S03E04, S03E05)", Assert.Single(await Server.AlertsAsync()));
    }

    [Fact]
    public async Task A_new_episode_that_is_not_there_yet_is_no_alert()
    {
        Server.Clock.Advance(SecondAirsAt - Server.Clock.GetUtcNow() + TimeSpan.FromHours(1));
        AddEpisode("e1", 3, 1);
        await RequestAsync(3);
        Assert.Empty(await Server.AlertsAsync());
    }

    [Fact]
    public async Task A_season_whose_aired_episodes_are_all_there_can_be_requested_and_waits()
    {
        AddBySonarr(3, 1, isLink: true);
        Assert.Contains(await Server.Seasons.SearchAsync("show", Hopparr.Server.Movies.Language.English, default), f => f.Hit.TvdbId == Id);
        var season = (await Server.Seasons.GetSeriesAsync(Id, default)).Seasons[2];
        Assert.Equal((SeasonState.Requestable, 1), (season.State, season.Progress.InLibrary.Count));

        var request = await RequestAsync(3);
        Assert.Equal((RequestStatus.Airing, 0), (request.Status, Server.Site.Searches));

        AddEpisode("e2", 3, 2);
        await PassUntilAsync(SecondAirsAt, TimeSpan.FromHours(6));
        Assert.Equal(["e2"], Find(request).Downloads.Select(d => d.TorrentId));
    }

    [Fact]
    public async Task Earlier_air_dates_are_noticed()
    {
        AddEpisode("e1", 3, 1);
        AddEpisode("e2", 3, 2);
        var request = await RequestAsync(3);
        Complete("e1");
        await PassAsync();
        Series.Episodes.RemoveAt(7);
        Series.With(3, 2, "2026-01-11");
        await Server.RestartAsync(); // What TVDB said is kept for some hours of real time.
        await PassUntilAsync(new(2026, 1, 12, 13, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(1));
        Assert.True(HasTorrent("e2"));
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);
    }

    [Fact]
    public async Task An_episode_that_an_admin_deletes_is_not_fetched_again()
    {
        AddEpisode("e1", 3, 1);
        var request = await RequestAsync(3);
        Complete("e1");
        await PassAsync();
        Server.Services.Torrents.Clear();
        File.Delete(Directory.GetFiles(Server.Folders.Series, "*.mkv", SearchOption.AllDirectories).Single());
        Server.Services.ScanSeries();

        await PassUntilAsync(Server.Clock.GetUtcNow().AddDays(2), TimeSpan.FromHours(1));
        Assert.Equal((RequestStatus.Airing, 1), (Find(request).Status, Server.Site.Searches));
        var admin = await Server.Get<SeasonViews>().ShowToAdminAsync(Find(request), Hopparr.Server.Movies.Language.English, Admin, default);
        Assert.Equal([1], admin.Missing);
    }

    [Fact]
    public async Task The_pack_also_comes_for_an_episode_whose_own_torrent_stalls_and_no_language_gets_worse()
    {
        AddEpisode("e1", 3, 1);
        AddEpisode("e2", 3, 2, "720p.WEB-DL-B", isHungarian: false);
        Server.Site.TechInfo["e2"] = new TechInfo(new HashSet<string> { "en" }, new HashSet<string> { "hu" }, 1280, 720);
        AddEpisode("e3", 3, 3, "720p.WEB-DL-B", isHungarian: false);
        Server.Site.TechInfo["e3"] = Server.Site.TechInfo["e2"];
        var request = await RequestAsync(3);
        Complete("e1");
        await PassUntilAsync(SecondAirsAt, TimeSpan.FromHours(6));
        Complete("e2");
        await PassUntilAsync(FinaleAirsAt, TimeSpan.FromHours(6));
        await PassAsync();
        Assert.Equal((RequestStatus.Downloading, true), (Find(request).Status, HasTorrent("e3"))); // It stays like that.

        AddPack("english", 3, 3, tags: "720p.WEB-DL-B", isHungarian: false);
        Server.Site.TechInfo["english"] = Server.Site.TechInfo["e2"];
        await PassUntilAsync(FinaleAirsAt.AddHours(1), Quarter);
        Complete("english");
        await PassAsync();

        Assert.Equal(["S03E01 e1", "S03E02 english", "S03E03 english"], Links());
        Assert.Equal((RequestStatus.Ready, false), (Find(request).Status, HasTorrent("e2")));
    }

    [Theory]
    [InlineData(false, RequestStatus.Airing)]
    [InlineData(true, RequestStatus.Ready)] // Then that request follows them.
    public async Task More_episodes_are_followed_unless_someone_has_requested_the_season_again(bool isRequestedAgain, RequestStatus expected)
    {
        Server.Clock.Advance(FinaleAirsAt - Server.Clock.GetUtcNow() + TimeSpan.FromHours(1));
        foreach (var number in new[] { 1, 2, 3, 4 }) AddEpisode($"e{number}", 3, number);
        var request = await RequestAsync(3);
        foreach (var number in new[] { 1, 2, 3 }) Complete($"e{number}");
        await PassAsync();
        Assert.Equal(RequestStatus.Ready, Find(request).Status);

        Series.With(3, 4, "2026-02-10");
        await Server.RestartAsync();
        if (isRequestedAgain) Assert.Equal(RequestStatus.Airing, (await RequestAsync(3, OtherUser)).Status);
        await Server.PassAsync(TimeSpan.FromDays(1));
        Assert.Equal(expected, Find(request).Status);
        await PassUntilAsync(new(2026, 2, 11, 2, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(6));

        Assert.Equal(["e4"], Store.GetActive().Single().Downloads.Where(d => d.IsDownloading).Select(d => d.TorrentId));
        Assert.Equal(4, Server.Services.Torrents.Count);
    }

    [Fact]
    public async Task The_search_for_a_pack_ends_after_90_days()
    {
        AddEpisode("e1", 3, 1);
        AddEpisode("e2", 3, 2);
        AddEpisode("e3", 3, 3);
        Server.Clock.Advance(FinaleAirsAt - Server.Clock.GetUtcNow() + TimeSpan.FromDays(20));
        var request = await RequestAsync(3);
        foreach (var id in new[] { "e1", "e2", "e3" }) Complete(id);
        await PassAsync();
        Assert.NotNull(Find(request).NextSearchAt);

        await PassUntilAsync(FinaleAirsAt.AddDays(91), TimeSpan.FromHours(6));
        Assert.Equal((RequestStatus.Ready, null, null), (Find(request).Status, Find(request).NextStepAt, Find(request).NextSearchAt));
        Assert.Equal(3, Server.Services.Torrents.Count);
    }

    [Fact]
    public async Task A_pack_that_someone_removes_leaves_the_season_as_it_was()
    {
        Server.Clock.Advance(FinaleAirsAt - Server.Clock.GetUtcNow() + TimeSpan.FromHours(1));
        foreach (var number in new[] { 1, 2, 3 }) AddEpisode($"e{number}", 3, number);
        var request = await RequestAsync(3);
        foreach (var number in new[] { 1, 2, 3 }) Complete($"e{number}");
        await PassAsync();
        AddPack("pack", 3, 3);
        await PassUntilAsync(FinaleAirsAt.AddHours(2), Quarter);
        Server.Services.Torrents.Remove(Torrent("pack"));

        await PassUntilAsync(FinaleAirsAt.AddDays(2), TimeSpan.FromHours(1));

        Assert.Equal((RequestStatus.Ready, false), (Find(request).Status, HasTorrent("pack")));
        Assert.Equal(["S03E01 e1", "S03E02 e2", "S03E03 e3"], Links());
        Assert.Empty(await Server.AlertsAsync());
    }

    [Fact]
    public async Task A_replaced_torrent_stays_while_a_library_link_needs_it()
    {
        Server.Clock.Advance(FinaleAirsAt - Server.Clock.GetUtcNow() + TimeSpan.FromHours(1));
        foreach (var number in new[] { 1, 2, 3 }) AddEpisode($"e{number}", 3, number);
        await RequestAsync(3);
        foreach (var number in new[] { 1, 2, 3 }) Complete($"e{number}");
        Server.Folders.LinkInLibrary("Extra/extra.mkv", Path.Combine(Server.Folders.Downloads, FileOf("e2", 3, 2)));
        await PassAsync();
        AddPack("pack", 3, 3);
        await PassUntilAsync(FinaleAirsAt.AddHours(2), Quarter);
        Complete("pack");
        await PassAsync();
        await Server.PassAsync(TimeSpan.FromHours(1));

        Assert.Equal((false, true, false), (HasTorrent("e1"), HasTorrent("e2"), HasTorrent("e3")));
        Assert.True(File.Exists(Path.Combine(Server.Folders.Downloads, FileOf("e2", 3, 2))));
    }

    [Fact]
    public async Task Nothing_is_cleaned_up_while_the_library_is_not_mounted()
    {
        Server.Site.RequiredSeedSecondsPerByte = 20;
        Server.Clock.Advance(FinaleAirsAt - Server.Clock.GetUtcNow() + TimeSpan.FromHours(1));
        foreach (var number in new[] { 1, 2, 3 }) AddEpisode($"e{number}", 3, number);
        await RequestAsync(3);
        foreach (var number in new[] { 1, 2, 3 }) Complete($"e{number}");
        await PassAsync();
        AddPack("pack", 3, 3);
        await PassUntilAsync(FinaleAirsAt.AddHours(2), Quarter);
        Torrent("e1").SeedingSeconds = 0;
        Complete("pack");
        await PassAsync();
        Assert.True(HasTorrent("e1"));

        var unmounted = Server.Folders.Series + "-unmounted";
        Directory.Move(Server.Folders.Series, unmounted);
        Torrent("e1").SeedingSeconds = 10_000;
        await Server.PassAsync(TimeSpan.FromHours(1));
        Directory.CreateDirectory(Server.Folders.Series);
        await Server.PassAsync(TimeSpan.FromHours(1));
        Assert.True(HasTorrent("e1"));

        Directory.Delete(Server.Folders.Series);
        Directory.Move(unmounted, Server.Folders.Series);
        await Server.PassAsync(TimeSpan.FromHours(1));
        Assert.False(HasTorrent("e1"));
    }

    [Fact]
    public async Task A_single_episode_can_be_watched_while_it_downloads()
    {
        AddEpisode("e1", 3, 1);
        var request = await RequestAsync(3);
        var torrent = Torrent("e1");
        Server.AddFile(torrent, FileOf("e1", 3, 1), progress: 0.29);
        await PassAsync();
        Assert.Empty(Links());

        Server.AddFile(torrent, FileOf("e1", 3, 1), progress: 0.5);
        await PassAsync();
        torrent.Eta = 50 * 60;
        var view = await ViewAsync(request);
        Assert.Equal((RequestStatus.Downloading, 0, 0.25, 3000L), (view.Status, view.InLibrary, view.Progress, view.EtaSeconds));
        // The episode runs for 40 minutes, and Jellyfin reads 4 minutes ahead.
        Assert.Equal([new EpisodeDownload(Id, Imdb, 3, 1, 0.25, false, 14 * 60)], await Server.Get<SeasonViews>().ShowWatchableAsync(default));

        // Half an episode leaves the library with its download.
        await Server.Seasons.StopAsync(request.Id, deleteFiles: true);
        Assert.Empty(Links());
        await Server.Seasons.ApproveAsync(request.Id, default);
        Server.AddFile(Torrent("e1"), FileOf("e1", 3, 1), progress: 0.5);
        await PassAsync();
        Assert.Single(Links());
        Complete("e1");
        await PassAsync();
        Assert.Equal((RequestStatus.Airing, 1), (Find(request).Status, (await ViewAsync(request)).InLibrary));
        Assert.Empty(await Server.Get<SeasonViews>().ShowWatchableAsync(default));
    }

    private Task<SeasonRequestView> ViewAsync(SeasonRequest request) =>
        Server.Get<SeasonViews>().ShowAsync(Find(request), Hopparr.Server.Movies.Language.English, User, default);
}
