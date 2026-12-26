using Hopparr.Tests.Shows;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Scan;

public sealed class SeriesFixTests : SeasonScenario
{
    [Fact]
    public async Task Only_the_missing_episodes_are_downloaded_when_the_site_has_them()
    {
        AddPack("pack", 1, 1);
        AddEpisode("e2", 1, 2);
        AddEpisode("e3", 1, 3);
        AddBySonarr(1, 1, isLink: true);
        var report = Assert.Single(await Server.ScanAsync());

        Assert.Equal(FixStatus.Running, (await Server.FixAsync(OldVersions.Keep, report)).Single().Fix);
        Assert.Equal((true, false, true), (HasTorrent("e2"), HasTorrent("pack"), Store.GetBySeries(Id).Single().IsOneTime));
        Assert.Equal(report.Report.Id, Assert.Single(await Server.ScanAsync()).Report.Id);

        Complete("e2");
        Complete("e3");
        await PassAsync(4);
        Assert.Equal(ReportStatus.Resolved, Server.Find(report).Report.Status);
        Assert.Equal(["S01E01 sonarr", "S01E02 e2", "S01E03 e3"], Links());
        Assert.Equal((RequestStatus.Ready, null, null), (Store.GetBySeries(Id).Single().Status, Store.GetBySeries(Id).Single().NextStepAt, Store.GetBySeries(Id).Single().NextSearchAt));
    }

    [Fact]
    public async Task Else_a_pack_brings_what_is_missing()
    {
        AddPack("pack", 1, 1);
        AddEpisode("e2", 1, 2);
        AddBySonarr(1, 1, isLink: true);
        var report = Assert.Single(await Server.ScanAsync());

        await Server.FixAsync(OldVersions.Keep, report);
        Complete("pack");
        await PassAsync(4);

        Assert.Equal(["S01E01 sonarr", "S01E02 pack", "S01E03 pack"], Links());
        Assert.False(HasTorrent("e2"));
        Assert.Equal(ReportStatus.Resolved, Server.Find(report).Report.Status);
    }

    [Fact]
    public async Task What_was_ignored_is_not_downloaded()
    {
        AddEpisode("e2", 1, 2);
        AddEpisode("e3", 1, 3);
        AddBySonarr(1, 1, isLink: true);
        AddBySonarr(1, 2, isLink: true);
        Server.Get<Hopparr.Server.Storage.ReportStore>().TryClose(Assert.Single(await Server.ScanAsync()).Report.Id, ReportStatus.Ignored); // Episode 3.
        File.Delete(Path.Combine(Server.Folders.Series, Folder, "Season 01", "The Show - S01E02.mkv"));

        await Server.FixAsync(OldVersions.Keep, Assert.Single(await Server.ScanAsync()));

        Assert.Equal((true, false), (HasTorrent("e2"), HasTorrent("e3")));
    }

    [Fact]
    public async Task What_the_site_does_not_have_stays_a_problem()
    {
        AddEpisode("e2", 1, 2);
        AddBySonarr(1, 1, isLink: true);
        var report = Assert.Single(await Server.ScanAsync());

        await Server.FixAsync(OldVersions.Keep, report);
        Complete("e2");
        await PassAsync(4);
        await Server.PassAsync(TimeSpan.FromMinutes(2));

        var left = Server.Find(report);
        Assert.Equal((ReportStatus.Open, FixStatus.NothingFound, "3"), (left.Report.Status, left.Fix, string.Join(',', left.Finding!.Numbers)));
        Assert.Equal(RequestStatus.Ready, Store.GetBySeries(Id).Single().Status);
        Assert.Empty(await Server.AlertsAsync());

        Assert.Equal(FixStatus.NothingFound, (await Server.FixAsync(OldVersions.Keep, left)).Single().Fix);
        Assert.Single(Store.GetBySeries(Id));
    }

    [Fact]
    public async Task Missing_seasons_are_downloaded_and_the_one_that_airs_is_not_followed()
    {
        AddPack("both", 1, 2);
        AddBySonarr(3, 1, isLink: true);
        var report = Assert.Single(await Server.ScanAsync());
        Assert.Equal(ReportProblem.MissingSeasons, report.Report.Problem);

        await Server.FixAsync(OldVersions.Keep, report);
        Assert.Equal([1, 2], Store.GetBySeries(Id).Select(r => r.Season));
        Complete("both");
        await PassAsync(4);

        Assert.Equal(ReportStatus.Resolved, Server.Find(report).Report.Status);
        Assert.Equal(7, Links().Length);
    }

    [Fact]
    public async Task A_user_who_requests_the_season_meanwhile_gets_all_of_it()
    {
        Server.Clock.Advance(SecondAirsAt.AddDays(2) - Server.Clock.GetUtcNow());
        AddEpisode("second", 3, 2);
        AddBySonarr(3, 1, isLink: true);
        foreach (var season in new[] { 1, 2 }) foreach (var episode in new[] { 1, 2, 3 }) AddBySonarr(season, episode, isLink: true);
        await Server.FixAsync(OldVersions.Keep, Assert.Single(await Server.ScanAsync()));
        Assert.True(Store.GetBySeries(Id).Single().IsOneTime);

        var request = await RequestAsync(3, User);
        Complete("second");
        await PassAsync(4);

        Assert.Equal((false, RequestStatus.Airing), (Find(request).IsOneTime, Find(request).Status));
        Assert.Equal(2, Find(request).Requesters.Count);
    }

    [Fact]
    public async Task Folders_of_a_series_are_merged()
    {
        foreach (var episode in new[] { 1, 2 }) AddBySonarr(1, episode, isLink: true);
        var other = Path.Combine(Server.Folders.Series, "The Show [tvdbid-42]");
        Directory.CreateDirectory(Path.Combine(other, "Season 1"));
        await File.WriteAllTextAsync(Path.Combine(other, "Season 1", "The Show - S01E03.mkv"), "video");
        Server.Services.ScanSeries();

        var report = Assert.Single(await Server.ScanAsync()); // No episode is missing.
        Assert.Equal((ReportProblem.Folder, other), (report.Report.Problem, report.Finding!.Files.Single()));
        await Server.FixAsync(OldVersions.Keep, report);
        await PassAsync();

        Assert.Equal(ReportStatus.Resolved, Server.Find(report).Report.Status);
        Assert.False(Directory.Exists(other));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(Server.Folders.Series, Folder, "Season 01")).Length);
        Assert.Equal(["/Items/series/Refresh"], Server.Services.Scans);
    }

    [Fact]
    public async Task What_came_in_another_way_is_not_downloaded()
    {
        AddEpisode("e2", 1, 2);
        AddEpisode("e3", 1, 3);
        AddBySonarr(1, 1, isLink: true);
        var report = Assert.Single(await Server.ScanAsync());
        AddBySonarr(1, 2, isLink: true);
        AddBySonarr(1, 3, isLink: true);
        Server.Clock.Advance(CheckInterval);

        await Server.FixAsync(OldVersions.Keep, report);

        Assert.Equal(ReportStatus.Resolved, Server.Find(report).Report.Status);
        Assert.Empty(Store.GetBySeries(Id));
    }

    [Fact]
    public async Task Of_the_missing_seasons_only_those_that_are_still_missing_are_downloaded()
    {
        AddPack("one", 1, 1);
        AddPack("two", 2, 2);
        AddBySonarr(3, 1, isLink: true);
        var report = Assert.Single(await Server.ScanAsync());
        AddBySonarr(1, 1, isLink: true); // Not all of it.
        foreach (var episode in new[] { 1, 2, 3 }) AddBySonarr(2, episode, isLink: true);
        Server.Clock.Advance(CheckInterval);

        await Server.FixAsync(OldVersions.Keep, report);

        Assert.Equal([1], Store.GetBySeries(Id).Select(r => r.Season));
        Complete("one");
        await PassAsync(4);
        Assert.Equal(ReportStatus.Resolved, Server.Find(report).Report.Status);
    }

    [Fact]
    public async Task A_season_whose_download_failed_is_still_missing()
    {
        AddPack("one", 1, 1);
        AddPack("two", 2, 2);
        AddBySonarr(3, 1, isLink: true);
        var report = Assert.Single(await Server.ScanAsync());
        await Server.FixAsync(OldVersions.Keep, report);
        Complete("one", FileOf("one", 1, 1));
        await PassAsync();
        Server.Services.Torrents.Remove(Torrent("one"));
        Complete("two");
        await PassAsync(20);
        Assert.Equal([RequestStatus.Failed, RequestStatus.Ready], Store.GetBySeries(Id).Select(r => r.Status));

        // One episode of the first season has come. Nothing new is reported while an admin has to decide about the request.
        Assert.Equal((report.Report.Id, "1"), (Assert.Single(await Server.ScanAsync()).Report.Id, string.Join(',', Server.Find(report).Finding!.Numbers)));
    }

    [Fact]
    public async Task Episodes_whose_download_failed_are_still_missing()
    {
        AddEpisode("e2", 1, 2);
        AddEpisode("e3", 1, 3);
        AddBySonarr(1, 1, isLink: true);
        var report = Assert.Single(await Server.ScanAsync());
        await Server.FixAsync(OldVersions.Keep, report);
        Server.Services.Torrents.Clear();
        await PassAsync(20);
        Assert.Equal(FixStatus.Failed, Server.Find(report).Fix);

        Assert.Equal(report.Report.Id, Assert.Single(await Server.ScanAsync()).Report.Id);
    }

    [Fact]
    public async Task A_restart_before_Jellyfin_has_noticed_the_new_folder_reports_nothing_wrong()
    {
        foreach (var episode in new[] { 1, 2, 3 }) AddBySonarr(1, episode, isLink: true);
        Directory.Move(Path.Combine(Server.Folders.Series, Folder), Path.Combine(Server.Folders.Series, "The Show [tvdbid-42]"));
        Server.Services.ScanSeries();
        Server.Services.FindsSeries = false;
        var report = Assert.Single(await Server.ScanAsync());
        await Server.FixAsync(OldVersions.Keep, report);
        await Server.RestartAsync();

        await PassAsync(20);
        Assert.Equal(FixStatus.Running, Server.Find(report).Fix);
        Assert.Single(Server.Get<Hopparr.Server.Storage.ReportStore>().GetNewest(closed: 100).Reports);

        Server.Services.ScanSeries();
        await PassAsync();
        Assert.Equal(ReportStatus.Resolved, Server.Find(report).Report.Status);
    }
}
