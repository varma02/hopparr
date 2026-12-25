using Hopparr.Server.Scan;
using Hopparr.Server.Storage;
using Hopparr.Tests.Shows;
using Xunit;

namespace Hopparr.Tests.Scan;

public sealed class SeriesScanTests : SeasonScenario
{
    [Fact]
    public async Task Missing_episodes_of_a_season_in_the_library_are_reported()
    {
        foreach (var episode in new[] { 1, 2, 3 }) AddBySonarr(1, episode, isLink: true);
        AddBySonarr(2, 2, isLink: false);

        Assert.Equal(1, await ScanAsync());

        var (report, reporter, finding) = Open().Single();
        Assert.Equal((ReportProblem.MissingEpisodes, null), (report.Problem, reporter));
        Assert.Equal((ReportedKind.Season, Folder, 2, Id, Imdb), (report.Item.Kind, report.Item.Title, report.Item.Season, report.Item.TvdbId, report.Item.ImdbId));
        Assert.Equal([1, 3], finding!.Numbers);
    }

    [Fact]
    public async Task An_episode_whose_file_is_gone_is_missing()
    {
        foreach (var episode in new[] { 1, 2 }) AddBySonarr(1, episode, isLink: true);
        File.Delete(new FileInfo(AddBySonarr(1, 3, isLink: true)).LinkTarget!);

        await ScanAsync();

        Assert.Equal([3], Open().Single().Finding!.Numbers);
    }

    [Fact]
    public async Task A_new_episode_is_only_missing_after_the_days_that_the_admin_set()
    {
        AddBySonarr(1, 1, isLink: true);
        AddBySonarr(1, 2, isLink: true);
        AddBySonarr(1, 3, isLink: true);
        foreach (var episode in new[] { 1, 2, 3 }) AddBySonarr(2, episode, isLink: true);
        AddBySonarr(3, 1, isLink: true);
        Assert.Equal(0, await ScanAsync());

        Server.Clock.Advance(SecondAirsAt - Server.Clock.GetUtcNow() + TimeSpan.FromHours(23));
        Assert.Equal(0, await ScanAsync());

        Server.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(1, await ScanAsync());
        Assert.Equal((3, "2"), (Open().Single().Report.Item.Season, string.Join(',', Open().Single().Finding!.Numbers)));
    }

    [Fact]
    public async Task Missing_seasons_before_one_in_the_library_are_one_problem_of_the_series()
    {
        AddBySonarr(3, 1, isLink: true);

        Assert.Equal(1, await ScanAsync());

        var (report, _, finding) = Open().Single();
        Assert.Equal((ReportProblem.MissingSeasons, ReportedKind.Series, null), (report.Problem, report.Item.Kind, report.Item.Season));
        Assert.Equal([1, 2], finding!.Numbers);
    }

    [Fact]
    public async Task Later_seasons_that_are_not_there_are_no_problem()
    {
        foreach (var episode in new[] { 1, 2, 3 }) AddBySonarr(1, episode, isLink: true);

        Assert.Equal(0, await ScanAsync());
    }

    [Fact]
    public async Task Only_what_was_not_ignored_comes_back()
    {
        AddBySonarr(1, 1, isLink: true);
        AddBySonarr(1, 2, isLink: true);
        await ScanAsync();
        Assert.True(Reports.TryClose(Open().Single().Report.Id, ReportStatus.Ignored)); // Episode 3.
        Assert.Equal(0, await ScanAsync());

        File.Delete(AddBySonarr(1, 2, isLink: false));
        Server.Clock.Advance(TimeSpan.FromSeconds(6)); // Jellyfin was asked a moment ago.
        Assert.Equal(1, await ScanAsync());
        Assert.Equal([2], Open().Single().Finding!.Numbers);

        // An open one follows what is missing.
        File.Delete(Path.Combine(Server.Folders.Series, Folder, "Season 01", "The Show - S01E01.mkv"));
        Server.Clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(0, await ScanAsync());
        Assert.Equal([1, 2], Open().Single().Finding!.Numbers);
    }

    [Fact]
    public async Task A_requested_season_is_left_out()
    {
        AddPack("pack", 1, 1);
        AddBySonarr(1, 1, isLink: true);
        AddBySonarr(3, 1, isLink: true);
        await RequestAsync([1, 2]);

        Assert.Equal(0, await ScanAsync());
    }

    [Fact]
    public async Task The_download_of_another_series_or_season_is_reported()
    {
        foreach (var episode in new[] { 1, 2, 3 }) Link(1, episode, $"The.Show.S01.{Tags}/the.show.s01e0{episode}.mkv");
        foreach (var episode in new[] { 1, 2, 3 }) Link(2, episode, episode == 3 ? $"The.Show.S02E03.{Tags}.mkv" : $"Copper.Lane.S02.{Tags}/copper.lane.s02e0{episode}.mkv");
        Server.Services.ScanSeries();

        Assert.Equal(1, await ScanAsync());

        var (report, _, finding) = Open().Single();
        Assert.Equal((ReportProblem.WrongTitle, 2), (report.Problem, report.Item.Season));
        Assert.Equal([$"Copper.Lane.S02.{Tags}"], finding!.Files);
    }

    [Fact]
    public async Task Of_a_series_that_TVDB_does_not_know_only_the_downloads_are_checked()
    {
        var folder = Path.Combine(Server.Folders.Series, "Home Series", "Season 02");
        Directory.CreateDirectory(folder);
        File.CreateSymbolicLink(Path.Combine(folder, "Home Series - S02E05.mkv"), Server.Folders.AddDownload($"Copper.Lane.S02E05.{Tags}.mkv"));
        Server.Services.ScanSeries();

        Assert.Equal(2, await ScanAsync());
        var report = Open().Single(r => r.Report.Problem == ReportProblem.WrongTitle).Report;
        Assert.Null(report.Item.TvdbId);
        var blocked = Open().Single(r => r.Report.Problem == ReportProblem.Folder).Finding!.Blocked.Single();
        Assert.Equal(new BlockedFolder(Path.GetDirectoryName(folder)!, FolderObstacle.UnknownMedia), blocked);
    }

    private ReportStore Reports => Server.Get<ReportStore>();

    private IReadOnlyList<AdminReportView> Open() => Reports.GetNewest(closed: 0).Reports;

    private void Link(int season, int episode, string download)
    {
        var path = AddBySonarr(season, episode, isLink: false);
        File.Delete(path);
        File.CreateSymbolicLink(path, Server.Folders.AddDownload(download));
    }

    /// <returns>How many problems are new.</returns>
    private async Task<int> ScanAsync()
    {
        var scan = Server.Get<LibraryScan>();
        scan.Start();
        await scan.Running;
        Assert.Equal((ScanOutcome.Finished, 0), (scan.View.Last!.Outcome, scan.View.Last.Unchecked));
        return scan.View.Last.Found;
    }
}
