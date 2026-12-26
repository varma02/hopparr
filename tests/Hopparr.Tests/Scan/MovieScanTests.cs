using Hopparr.Server.Scan;
using Hopparr.Server.Storage;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Scan;

/// <summary>A movie of 2020 in English. Jellyfin sees 720p with Hungarian and Klingon sound in every file.</summary>
public sealed class MovieScanTests : IAsyncLifetime
{
    private const int Id = 100;
    private const string Good = "Iron.Meadow.2020.720p.BluRay.x264.HUN-A";

    private readonly TestServer server = new();

    public MovieScanTests() => server.Services.AddMovie(Id, "Vasrét");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await server.DisposeAsync();

    [Fact]
    public async Task A_good_movie_is_no_problem()
    {
        Add(Good);

        Assert.Equal((ScanOutcome.Finished, 0, 0, 0), await ScanAsync());
        Assert.Empty(Open());
        Assert.Equal((false, 1, 1), (Scan.View.IsRunning, Scan.View.Checked, Scan.View.Total));
    }

    [Fact]
    public async Task A_movie_without_a_file_that_plays_is_reported()
    {
        var item = Add(Good, "Iron.Meadow.2020.1080p.WEB-DL.HUN-A");
        File.Delete(Path.Combine(server.Folders.Downloads, $"{Good}.mkv"));
        Assert.Equal(0, (await ScanAsync()).Found); // The other version plays.

        File.Delete(item.Paths[1]);
        Assert.Equal(1, (await ScanAsync()).Found);

        var (report, reporter, finding) = Open().Single();
        Assert.Equal((ReportProblem.NoMedia, null, null), (report.Problem, report.Message, reporter));
        Assert.Equal((item.Id, ReportedKind.Movie, "In the library", 2020, item.Id, Id), (report.Item.ItemId, report.Item.Kind, report.Item.Title, report.Item.Year, report.Item.PosterItemId, report.Item.TmdbId));
        Assert.Equal(item.Paths, finding!.Files);
    }

    [Theory]
    [InlineData("Iron.Meadow.2020.HDCAM.x264.HUN-A", RejectionReason.QualityNotAllowed)]
    [InlineData("Iron.Meadow.2020.720p.BluRay.KORSUB.HUN-A", RejectionReason.BlockedWord)]
    public async Task A_movie_that_the_profile_does_not_allow_is_reported(string release, RejectionReason expected)
    {
        ChangeProfile(profile => profile with { BlockedWords = ["KORSUB"] });
        Add(release);

        await ScanAsync();

        var (report, _, finding) = Open().Single();
        Assert.Equal(ReportProblem.Quality, report.Problem);
        Assert.Equal([expected], finding!.Rejections);
        Assert.Equal([release], finding.Files);
    }

    [Fact]
    public async Task The_languages_are_those_that_Jellyfin_knows()
    {
        Add(Good);
        ChangeProfile(profile => profile with { LanguageTiers = [new(["hu", LanguageTier.Original], []), new([], ["hu"])] });
        await ScanAsync();
        Assert.Equal([RejectionReason.LanguageNotAccepted], Open().Single().Finding!.Rejections);

        ChangeProfile(profile => profile with { LanguageTiers = [new(["hu"], ["en"])] });
        Assert.Equal((ScanOutcome.Finished, 0, 1, 0), await ScanAsync());
        Assert.Empty(Open());
    }

    [Fact]
    public async Task Size_and_seeders_do_not_count_and_one_good_version_is_enough()
    {
        ChangeProfile(profile => profile with { MinSeeders = 1000, Qualities = [new(Quality.BluRay720, MaxGiB: 0.1)] });
        Add("Iron.Meadow.2020.720p.WEB-DL.HUN-A", Good);

        Assert.Equal(0, (await ScanAsync()).Found);
    }

    [Fact]
    public async Task A_file_without_a_known_source_only_needs_an_allowed_resolution()
    {
        var file = server.Folders.AddToLibrary("Iron Meadow (2020) [imdbid-tt0000100]/Iron Meadow.mkv");
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Iron Meadow", FakeServices.ImdbId(Id), null, file));
        Assert.Equal(0, (await ScanAsync()).Found);

        ChangeProfile(profile => profile with { Qualities = [new(Quality.BluRay1080)] });
        await ScanAsync();
        Assert.Equal([file], Open().Single().Finding!.Files);
    }

    [Fact]
    public async Task The_download_of_another_movie_is_reported()
    {
        const string other = "Copper.Lane.2020.720p.BluRay.x264.HUN-A";
        Add(other);

        await ScanAsync();

        var (report, _, finding) = Open().Single();
        Assert.Equal(ReportProblem.WrongTitle, report.Problem);
        Assert.Equal([other], finding!.Files);
    }

    [Fact]
    public async Task A_requested_movie_is_left_out()
    {
        Add("Copper.Lane.2020.HDCAM.HUN-A");
        await server.Requests.DownloadAsync(Id, new DownloadRelease("1", Good), Admin, default);

        Assert.Equal(0, (await ScanAsync()).Found);
    }

    [Fact]
    public async Task A_movie_that_TMDB_does_not_know_is_checked_by_what_Jellyfin_knows()
    {
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Home Video", null, null, Link("Home Video", Good)));
        ChangeProfile(profile => profile with { LanguageTiers = [new([LanguageTier.Original], [])] });

        await ScanAsync();

        Assert.Equal([ReportProblem.Folder, ReportProblem.WrongTitle], Open().Select(r => r.Report.Problem).Order(Comparer<ReportProblem>.Create((a, b) => $"{a}".CompareTo($"{b}"))));
        var folder = Open().Single(r => r.Report.Problem == ReportProblem.Folder).Finding!;
        Assert.Equal((null, FolderObstacle.UnknownMedia), (folder.Folder, folder.Blocked.Single().Reason));
    }

    [Fact]
    public async Task An_ignored_problem_does_not_come_back_but_a_new_one_does()
    {
        var item = Add("Iron.Meadow.2020.HDCAM.x264.HUN-A");
        await ScanAsync();
        Assert.Equal(0, (await ScanAsync()).Found);
        var first = Open().Single().Report.Id;
        Assert.True(server.Get<ReportStore>().TryClose(first, ReportStatus.Ignored));

        Assert.Equal((ScanOutcome.Finished, 0, 0, 0), await ScanAsync());
        Assert.Empty(Open());

        // Another file, which is no better.
        const string second = "Iron.Meadow.2020.HDTS.x264.HUN-A";
        server.Services.Items[0] = item with { Paths = [Link("Iron Meadow", second)] };
        Assert.Equal(1, (await ScanAsync()).Found);
        Assert.Equal([second], Open().Single().Finding!.Files);

        // It is still there after an admin called it resolved.
        Assert.True(server.Get<ReportStore>().TryClose(Open().Single().Report.Id, ReportStatus.Resolved));
        Assert.Equal(1, (await ScanAsync()).Found);
    }

    [Fact]
    public async Task What_is_gone_is_resolved_and_the_reports_of_users_are_left_alone()
    {
        var item = Add("Iron.Meadow.2020.HDCAM.x264.HUN-A");
        var reported = new ReportView(
            Guid.NewGuid(), new ReportedItem(item.Id, ReportedKind.Movie, "Iron Meadow", 2020, null, null, null, item.Id, Id, null), ReportProblem.Audio, null, ReportStatus.Open, default);
        server.Get<ReportStore>().Add(reported, new Requester(User.UserId, "Anna"));
        await ScanAsync();
        Assert.Equal(2, Open().Count);

        server.Services.Items.Clear();
        Add(Good);
        Assert.Equal((ScanOutcome.Finished, 0, 1, 0), await ScanAsync());

        Assert.Equal(reported.Id, Open().Single().Report.Id);
        Assert.Equal(ReportStatus.Resolved, Reports(closed: 1).Single(r => r.Reporter is null).Report.Status);
        Assert.Equal([reported], server.Get<ReportStore>().GetByUser(User.UserId));
        Assert.Single(await server.AlertsAsync()); // About what the user reported.
    }

    [Fact]
    public async Task Without_a_service_or_the_disk_nothing_changes()
    {
        Add("Iron.Meadow.2020.HDCAM.x264.HUN-A");
        await ScanAsync();

        server.Services.Down.Add("jellyfin");
        Assert.Equal(ScanOutcome.ServiceUnavailable, (await ScanAsync()).Outcome);
        server.Services.Down.Clear();

        // Not asked about this movie yet since the restart.
        await server.RestartAsync();
        server.Services.Down.Add("api.themoviedb.org");
        Assert.Equal((ScanOutcome.Finished, 0, 0, 1), await ScanAsync());
        for (var i = 0; i < 20; i++) server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), $"Movie {i}", null, $"{200 + i}", server.Services.Items[0].Paths));
        Assert.Equal(ScanOutcome.ServiceUnavailable, (await ScanAsync()).Outcome);
        server.Services.Down.Clear();
        server.Services.Items.RemoveRange(1, 20);

        Directory.Move(server.Folders.Library, server.Folders.Library + "-unmounted");
        Directory.CreateDirectory(server.Folders.Library);
        Assert.Equal(ScanOutcome.LibraryUnavailable, (await ScanAsync()).Outcome);

        Assert.Equal(ReportProblem.Quality, Open().Single().Report.Problem);
    }

    [Fact]
    public async Task Without_the_disk_of_the_downloads_nothing_changes()
    {
        Add(Good);
        Directory.Delete(server.Folders.Downloads, recursive: true);
        Directory.CreateDirectory(server.Folders.Downloads);

        Assert.Equal(ScanOutcome.LibraryUnavailable, (await ScanAsync()).Outcome);
        Assert.Empty(Open());
    }

    [Fact]
    public async Task Only_one_scan_runs_at_a_time()
    {
        Add(Good);
        server.Services.Silent.Add("jellyfin");
        Assert.True(Scan.Start().IsRunning);
        var running = Scan.Running;

        Assert.True(Scan.Start().IsRunning);

        Assert.Same(running, Scan.Running);
        await server.RestartAsync();
        await running;
    }

    private LibraryScan Scan => server.Get<LibraryScan>();

    /// <summary>Puts the movie into the library, with a link to each of these downloads.</summary>
    private LibraryItem Add(params string[] releases)
    {
        var item = new LibraryItem(Guid.NewGuid(), "In the library", FakeServices.ImdbId(Id), $"{Id}", [.. releases.Select(r => Link("Iron Meadow", r))]);
        server.Services.Items.Add(item);
        return item;
    }

    private string Link(string movie, string release)
    {
        var path = $"{movie} (2020) [imdbid-tt0000100]/{movie} - {release.Length}{release[^1]}{Guid.NewGuid():N}.mkv";
        server.Folders.LinkInLibrary(path, server.Folders.AddDownload($"{release}.mkv"));
        return Path.Combine(server.Folders.Library, path);
    }

    private void ChangeProfile(Func<QualityProfile, QualityProfile> change) => server.Settings.Update(s => s with { Profile = change(s.Profile) });

    private async Task<(ScanOutcome Outcome, int Found, int Resolved, int Unchecked)> ScanAsync()
    {
        Scan.Start();
        await Scan.Running;
        var last = Scan.View.Last!;
        return (last.Outcome, last.Found, last.Resolved, last.Unchecked);
    }

    private IReadOnlyList<AdminReportView> Open() => Reports(closed: 0);

    private IReadOnlyList<AdminReportView> Reports(int closed) => server.Get<ReportStore>().GetNewest(closed).Reports;
}
