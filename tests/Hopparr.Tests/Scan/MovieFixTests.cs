using Hopparr.Server.Api;
using Hopparr.Server.Library;
using Hopparr.Server.Scan;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Scan;

/// <summary>A movie of 2020 in English, of which the site has a good release. Jellyfin finds everything whose path has the movie's IMDb ID.</summary>
public sealed class MovieFixTests : IAsyncLifetime
{
    private const int Id = 100;
    private const string Name = "Iron Meadow (2020) [imdbid-tt0000100]", Wrong = "Vasrét tt0000100", Bad = "Iron.Meadow.2020.HDCAM.x264.HUN-A";
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(10);

    private readonly TestServer server = new();

    public MovieFixTests()
    {
        server.Services.AddMovie(Id, "Vasrét");
        server.Services.Library.Add(Id);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await server.DisposeAsync();

    [Fact]
    public async Task A_wrong_folder_is_reported_and_gets_its_name()
    {
        server.Folders.AddToLibrary($"{Wrong}/Iron.Meadow.2020.720p.BluRay.mkv");
        server.Folders.AddToLibrary($"{Wrong}/poster.jpg");
        var report = Assert.Single(await server.ScanAsync());
        Assert.Equal((ReportProblem.Folder, InLibrary(Name)), (report.Report.Problem, report.Finding!.Folder));
        Assert.Equal([InLibrary(Wrong)], report.Finding.Files);

        var preview = await Fixer.PreviewAsync(report.Report.Id, default);
        Assert.Equal(new FileMove(InLibrary($"{Wrong}/Iron.Meadow.2020.720p.BluRay.mkv"), InLibrary($"{Name}/{Name} - BluRay-720p.mkv")), preview.Moves[0]);
        Assert.Equal(2, server.Folders.LibraryFiles().Count(f => f.StartsWith(Wrong)));

        Assert.Equal(FixStatus.Running, (await server.FixAsync(OldVersions.Keep, report)).Single().Fix);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv", $"{Name}/poster.jpg"], server.Folders.LibraryFiles());
        Assert.Equal(["/Items/movies/Refresh"], server.Services.Scans);

        await server.PassAsync(Step);
        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
        Assert.Empty(await server.ScanAsync());
    }

    [Fact]
    public async Task Two_folders_are_one_problem_although_Jellyfin_has_two_movies()
    {
        server.Services.Library.Clear();
        var items = new[] { "A", "B" }
            .Select(folder => new LibraryItem(Guid.NewGuid(), "Vasrét", folder == "A" ? FakeServices.ImdbId(Id) : null, $"{Id}", server.Folders.AddToLibrary($"{folder}/Iron.Meadow.2020.720p.BluRay.mkv")))
            .ToList();
        server.Services.Items.AddRange(items);

        var report = Assert.Single(await server.ScanAsync());
        Assert.Equal([InLibrary("A"), InLibrary("B")], report.Finding!.Files);

        await server.FixAsync(OldVersions.Keep, report);
        await server.PassAsync(Step);
        Assert.Equal(FixStatus.Running, server.Find(report).Fix); // Jellyfin still has the old paths.
        server.Services.Items.Clear();
        server.Services.Library.Add(Id);
        await server.PassAsync(Step);

        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
        Assert.Equal(2, server.Folders.LibraryFiles().Count(f => f.StartsWith(Name)));
    }

    [Fact]
    public async Task A_renamed_movie_can_have_another_ID_in_Jellyfin()
    {
        server.Services.Library.Clear();
        var old = new LibraryItem(Guid.NewGuid(), "Vasrét", FakeServices.ImdbId(Id), $"{Id}", server.Folders.AddToLibrary($"{Wrong}/Iron.Meadow.2020.720p.BluRay.mkv"));
        server.Services.Items.Add(old);
        var report = Assert.Single(await server.ScanAsync());

        await server.FixAsync(OldVersions.Keep, report);
        server.Services.Items.Clear();
        server.Services.Items.Add(old with { Id = Guid.NewGuid(), Paths = [InLibrary($"{Name}/{Name} - BluRay-720p.mkv")] });
        await server.PassAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(FixStatus.Running, server.Find(report).Fix); // Hopparr still has the list with the old ID.
        await server.PassAsync(Step);

        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
    }

    [Fact]
    public async Task What_was_ignored_about_a_file_stays_ignored_when_its_folder_gets_another_name()
    {
        server.Folders.AddToLibrary($"{Wrong}/{Bad}.mkv");
        var reports = await server.ScanAsync();
        Assert.Equal(2, reports.Count);
        server.Get<ReportStore>().TryClose(reports.Single(r => r.Report.Problem == ReportProblem.Quality).Report.Id, ReportStatus.Ignored);

        await server.FixAsync(OldVersions.Keep, reports.Single(r => r.Report.Problem == ReportProblem.Folder));
        await server.PassAsync(Step);

        Assert.Empty(await server.ScanAsync());
    }

    [Fact]
    public async Task A_bad_version_in_a_wrong_folder_goes_although_it_was_renamed()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        server.Folders.AddToLibrary($"{Wrong}/{Bad}.mkv"); // A real file, which is reported by its path.
        await server.FixAsync(OldVersions.KeepTorrents, [.. await server.ScanAsync()]);
        await server.PassAsync(Step);
        server.Finish(server.Services.Torrents.Single());
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);

        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv"], server.Folders.LibraryFiles());
        Assert.All(AllReports(), r => Assert.Equal(ReportStatus.Resolved, r.Report.Status));
    }

    [Fact]
    public async Task A_folder_that_cannot_be_renamed_stays_a_problem()
    {
        server.Folders.AddToLibrary($"{Wrong}/film.mkv");
        var report = Assert.Single(await server.ScanAsync());
        await File.WriteAllTextAsync(InLibrary(Name), "not a folder");
        Assert.Equal(FixStatus.Failed, (await server.FixAsync(OldVersions.Keep, report)).Single().Fix);
        File.Delete(InLibrary(Name));

        await server.FixAsync(OldVersions.Keep, report);
        await server.PassAsync(Step);
        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
    }

    [Theory]
    [InlineData(OldVersions.DeleteTorrents, false, false)]
    [InlineData(OldVersions.KeepTorrents, false, true)]
    [InlineData(OldVersions.Keep, true, true)]
    public async Task A_better_version_takes_the_place_of_a_bad_one(OldVersions old, bool staysInLibrary, bool torrentStays)
    {
        server.Site.RequiredSeedSecondsPerByte = 20; // About three hours for the fake torrents.
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        var bad = AddBadVersion();
        var report = Assert.Single(await server.ScanAsync());

        Assert.Equal(FixStatus.Running, (await server.FixAsync(old, report)).Single().Fix);
        var request = server.Store.GetAll().Single();
        Assert.Equal((true, "good", RequestStatus.Downloading, Admin.UserId), (request.IsExtra, request.TorrentId, request.Status, request.Requesters.Single().UserId));

        // The scan does not look at what is requested. The report stays all the same.
        Assert.Equal(report.Report.Id, Assert.Single(await server.ScanAsync()).Report.Id);
        Assert.Single(server.Folders.LibraryFiles());

        server.Finish(server.Services.Torrents[1]);
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);
        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
        Assert.Equal(RequestStatus.Ready, server.Store.Find(request.Id)!.Status);
        Assert.Equal(
            staysInLibrary ? [$"{Name}/{Name} - BluRay-720p.mkv", $"{Name}/{Name} - Cam.mkv"] : [$"{Name}/{Name} - BluRay-720p.mkv"], server.Folders.LibraryFiles());
        Assert.Contains(bad, server.Services.Torrents); // Not before it has seeded for long enough.

        bad.SeedingSeconds = 100_000;
        await server.PassAsync(TimeSpan.FromHours(1.1));
        Assert.Equal(torrentStays, server.Services.Torrents.Contains(bad));
        Assert.Null(server.Store.Find(request.Id)!.NextStepAt);
        Assert.Empty(await server.ScanAsync());
    }

    [Fact]
    public async Task A_torrent_that_the_library_still_needs_is_not_deleted()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        var pack = AddBadVersion();
        server.AddFile(pack, "other.mkv");
        server.Folders.LinkInLibrary("Other/Other.mkv", Path.Combine(server.Folders.Downloads, "other.mkv"));

        await server.FixAsync(OldVersions.DeleteTorrents, Assert.Single(await server.ScanAsync()));
        server.Finish(server.Services.Torrents[1]);
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);

        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv", "Other/Other.mkv"], server.Folders.LibraryFiles());
        Assert.Contains(pack, server.Services.Torrents);
        Assert.Null(server.Store.GetAll().Single().NextStepAt);
    }

    [Fact]
    public async Task No_torrent_is_deleted_while_the_other_library_is_not_mounted()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        var pack = AddBadVersion();
        var episode = Path.Combine(server.Folders.Series, "Show", "S01E01.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(episode)!);
        File.CreateSymbolicLink(episode, server.AddFile(pack, "episode.mkv"));
        var report = Assert.Single(await server.ScanAsync());
        server.Services.Series.Add(new SeriesItem(Guid.NewGuid(), "Show", null, "42", Path.GetDirectoryName(episode)!));
        var unmounted = server.Folders.Series + "-unmounted";
        Directory.Move(server.Folders.Series, unmounted);

        await server.FixAsync(OldVersions.DeleteTorrents, report);
        server.Finish(server.Services.Torrents[1]);
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);
        Directory.CreateDirectory(server.Folders.Series);
        await server.PassAsync(TimeSpan.FromHours(1.1));
        Assert.Contains(pack, server.Services.Torrents);
        Assert.NotNull(server.Store.GetAll().Single().NextStepAt);

        Directory.Delete(server.Folders.Series);
        Directory.Move(unmounted, server.Folders.Series);
        await server.PassAsync(TimeSpan.FromHours(1.1));
        Assert.Contains(pack, server.Services.Torrents); // The episode needs it.
        Assert.Null(server.Store.GetAll().Single().NextStepAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_version_at_the_path_of_an_old_one_stays(bool isLink)
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        AddBadVersion();
        await server.FixAsync(OldVersions.KeepTorrents, Assert.Single(await server.ScanAsync()));
        var path = InLibrary($"{Name}/{Name} - Cam.mkv");
        File.Delete(path);
        if (isLink) File.CreateSymbolicLink(path, server.Folders.AddDownload("new.mkv", 100));
        else server.Folders.AddToLibrary($"{Name}/{Name} - Cam.mkv", 100);

        server.Finish(server.Services.Torrents[1]);
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);

        Assert.Equal(RequestStatus.Ready, server.Store.GetAll().Single().Status);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv", $"{Name}/{Name} - Cam.mkv"], server.Folders.LibraryFiles());
    }

    [Fact]
    public async Task Without_a_release_that_fits_the_problem_says_so_and_nothing_is_requested()
    {
        server.Site.AddBadRelease(FakeServices.ImdbId(Id));
        AddBadVersion();
        var report = Assert.Single(await server.ScanAsync());

        Assert.Equal(FixStatus.NothingFound, (await server.FixAsync(OldVersions.DeleteTorrents, report)).Single().Fix);
        Assert.Empty(server.Store.GetAll());
        Assert.Equal((report.Report.Id, FixStatus.NothingFound), (Assert.Single(await server.ScanAsync()).Report.Id, server.Find(report).Fix));

        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        Assert.Equal(FixStatus.Running, (await server.FixAsync(OldVersions.DeleteTorrents, report)).Single().Fix);
    }

    [Fact]
    public async Task The_release_that_the_library_has_is_not_downloaded_again()
    {
        // Its name promises what Jellyfin does not find in it.
        server.Site.Add(FakeServices.ImdbId(Id), "same", "Iron.Meadow.2020.720p.BluRay.HUN.ENG-A");
        server.Folders.LinkInLibrary($"{Name}/{Name}.mkv", server.Folders.AddDownload("Iron.Meadow.2020.720p.BluRay.HUN.ENG-A.mkv"));
        server.Settings.Update(s => s with { Profile = s.Profile with { LanguageTiers = [new(["hu", "en"], [])] } });
        var report = Assert.Single(await server.ScanAsync());

        Assert.Equal(FixStatus.NothingFound, (await server.FixAsync(OldVersions.DeleteTorrents, report)).Single().Fix);
    }

    [Fact]
    public async Task A_download_that_does_not_solve_it_says_so()
    {
        server.Site.Add(FakeServices.ImdbId(Id), "better", "Iron.Meadow.2020.720p.BluRay.HUN.ENG-B");
        server.Folders.LinkInLibrary($"{Name}/{Name}.mkv", server.Folders.AddDownload("Iron.Meadow.2020.720p.BluRay.HUN.ENG-A.mkv"));
        server.Settings.Update(s => s with { Profile = s.Profile with { LanguageTiers = [new(["hu", "en"], [])] } });
        var report = Assert.Single(await server.ScanAsync());

        await server.FixAsync(OldVersions.Keep, report);
        server.Finish(server.Services.Torrents.Single());
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);
        Assert.Equal(FixStatus.Running, server.Find(report).Fix); // Jellyfin may still be reading the file.
        await server.PassAsync(TimeSpan.FromMinutes(2));

        Assert.Equal((ReportStatus.Open, FixStatus.NotSolved), (server.Find(report).Report.Status, server.Find(report).Fix));
    }

    [Fact]
    public async Task When_the_download_fails_the_old_version_stays()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        AddBadVersion();
        var report = Assert.Single(await server.ScanAsync());
        await server.FixAsync(OldVersions.DeleteTorrents, report);

        server.Services.Torrents.RemoveAt(1);
        for (var i = 0; i < 3; i++) await server.PassAsync(Step);

        Assert.Equal(FixStatus.Failed, server.Find(report).Fix);
        Assert.Equal([$"{Name}/{Name} - Cam.mkv"], server.Folders.LibraryFiles());

        // Again, with the same request.
        await server.FixAsync(OldVersions.DeleteTorrents, report);
        Assert.Equal(RequestStatus.Downloading, server.Store.GetAll().Single().Status);
        server.Finish(server.Services.Torrents[1]);
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv"], server.Folders.LibraryFiles());
    }

    [Fact]
    public async Task A_movie_without_a_playable_file_is_downloaded_again()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        server.Folders.LinkInLibrary($"{Name}/{Name} - WebDl-720p.mkv", "/downloads/gone.mkv");
        var report = Assert.Single(await server.ScanAsync());
        Assert.Equal(ReportProblem.NoMedia, report.Report.Problem);

        await server.FixAsync(OldVersions.DeleteTorrents, report);
        server.Finish(server.Services.Torrents.Single());
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);

        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv"], server.Folders.LibraryFiles());
    }

    [Fact]
    public async Task A_fix_waits_until_an_admin_has_logged_in_and_survives_a_restart()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        AddBadVersion();
        var report = Assert.Single(await server.ScanAsync());
        server.Site.Failure = new SiteLoginRequiredException("ncore");

        Assert.Equal(FixStatus.Waiting, (await server.FixAsync(OldVersions.DeleteTorrents, report)).Single().Fix);
        await server.RestartAsync();
        server.Accounts.SaveSite("ncore", new SiteCredentials("user", "password"));
        await server.Get<SiteMonitor>().LoginAsync(null, default);
        await server.PassAsync(Step);

        Assert.Equal(FixStatus.Running, server.Find(report).Fix);
    }

    [Fact]
    public async Task The_preview_names_real_files()
    {
        var file = server.Folders.AddToLibrary($"{Name}/{Bad}.mkv");
        var preview = await Fixer.PreviewAsync(Assert.Single(await server.ScanAsync()).Report.Id, default);
        Assert.Equal([file], preview.RealFiles);
        Assert.Empty(preview.Staying);
    }

    [Fact]
    public async Task What_only_an_admin_can_solve_cannot_be_fixed()
    {
        server.Folders.LinkInLibrary($"{Name}/{Name}.mkv", server.Folders.AddDownload("Copper.Lane.2020.720p.BluRay.HUN-A.mkv"));
        var report = Assert.Single(await server.ScanAsync());
        Assert.Equal(ReportProblem.WrongTitle, report.Report.Problem);

        Assert.Equal(ErrorCode.InvalidInput, (await Assert.ThrowsAsync<ApiException>(() => server.FixAsync(OldVersions.Keep, report))).Code);
        Assert.Equal(ErrorCode.InvalidInput, (await Assert.ThrowsAsync<ApiException>(() => server.FixAsync(OldVersions.Keep))).Code);
    }

    [Fact]
    public async Task A_good_version_that_an_admin_has_added_meanwhile_stays_and_solves_it()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        AddBadVersion();
        var report = Assert.Single(await server.ScanAsync());
        server.Site.Failure = new SiteLoginRequiredException("ncore");
        Assert.Equal(FixStatus.Waiting, (await server.FixAsync(OldVersions.DeleteTorrents, report)).Single().Fix);

        var good = server.Folders.AddToLibrary($"{Name}/Iron.Meadow.2020.720p.BluRay.HUN-B.mkv");
        server.Site.Failure = null;
        await server.PassAsync(Step);

        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
        Assert.Empty(server.Store.GetAll());
        Assert.True(File.Exists(good));
        Assert.Equal(2, server.Folders.LibraryFiles().Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_the_versions_that_were_reported_go(bool isAddedDuringDownload)
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        AddBadVersion();
        var report = Assert.Single(await server.ScanAsync());
        const string Own = $"{Name}/{Name} - Iron.Meadow.2020.HDTS.x264.HUN-B.mkv";

        if (!isAddedDuringDownload) server.Folders.AddToLibrary(Own);
        server.Clock.Advance(Step);
        await server.FixAsync(OldVersions.DeleteTorrents, report);
        if (isAddedDuringDownload) server.Folders.AddToLibrary(Own);
        server.Finish(server.Services.Torrents[1]);
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);

        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv", Own], server.Folders.LibraryFiles());
        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
    }

    [Fact]
    public async Task A_movie_that_can_be_played_again_is_not_downloaded()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        server.Folders.AddDownload("other.mkv");
        server.Folders.LinkInLibrary($"{Name}/{Name} - WebDl-720p.mkv", Path.Combine(server.Folders.Downloads, "film.mkv"));
        var report = Assert.Single(await server.ScanAsync());

        server.Folders.AddDownload("film.mkv");
        await server.FixAsync(OldVersions.DeleteTorrents, report);

        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
        Assert.Empty(server.Store.GetAll());
    }

    [Fact]
    public async Task A_restart_before_Jellyfin_has_noticed_the_new_name_reports_nothing_wrong()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        var old = AddItem($"{Wrong}/{Bad}.mkv");
        var reports = await server.ScanAsync();
        var (folder, quality) = (reports.Single(r => r.Report.Problem == ReportProblem.Folder), reports.Single(r => r.Report.Problem == ReportProblem.Quality));
        await server.FixAsync(OldVersions.DeleteTorrents, folder, quality);
        await server.RestartAsync();
        server.Services.Scans.Clear();

        for (var i = 0; i < 20; i++) await server.PassAsync(Step);
        Assert.Equal((FixStatus.Running, FixStatus.Waiting), (server.Find(folder).Fix, server.Find(quality).Fix));
        Assert.Equal(2, AllReports().Count);
        Assert.Empty(server.Store.GetAll());
        Assert.Equal(["/Items/movies/Refresh"], server.Services.Scans); // Once more, because the first one can be lost.
        Assert.Equal(2, (await server.ScanAsync()).Count);
        Assert.Equal(2, AllReports().Count);

        server.Services.Items[0] = old with { Id = Guid.NewGuid(), Paths = [InLibrary($"{Name}/{Name} - Cam.mkv")] };
        await server.PassAsync(Step);
        Assert.Equal((ReportStatus.Resolved, FixStatus.Running), (server.Find(folder).Report.Status, server.Find(quality).Fix));
        Assert.Equal([InLibrary($"{Name}/{Name} - Cam.mkv")], server.Store.GetAll().Single().Replaces!.Videos);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_movie_whose_file_is_really_gone_is_downloaded_again(bool isForgottenByJellyfin)
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        server.Folders.AddToLibrary("Other/Other.mkv");
        var item = AddItem($"{Name}/{Name}.mkv");
        File.Delete(item.Paths[0]);
        var report = Assert.Single(await server.ScanAsync());
        if (isForgottenByJellyfin) server.Services.Items.Clear();
        server.Clock.Advance(Step);

        Assert.Equal(FixStatus.Waiting, (await server.FixAsync(OldVersions.DeleteTorrents, report)).Single().Fix); // It may only have been moved.
        await server.PassAsync(isForgottenByJellyfin ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(30));
        Assert.Equal(FixStatus.Running, server.Find(report).Fix);
        server.Finish(server.Services.Torrents.Single());
        server.Services.Items.Clear();
        server.Services.Library.Add(Id);
        for (var i = 0; i < 4; i++) await server.PassAsync(Step);

        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_the_disk_a_fix_waits(bool isStarted)
    {
        var old = AddItem($"{Wrong}/{Bad}.mkv");
        var report = (await server.ScanAsync()).Single(r => r.Report.Problem == ReportProblem.Folder);
        if (isStarted) await server.FixAsync(OldVersions.Keep, report);
        Directory.Move(server.Folders.Library, server.Folders.Library + "-unmounted");
        Directory.CreateDirectory(server.Folders.Library);

        if (!isStarted) await server.FixAsync(OldVersions.Keep, report);
        for (var i = 0; i < 20; i++) await Record.ExceptionAsync(() => server.PassAsync(Step));
        Assert.Equal((ReportStatus.Open, isStarted ? FixStatus.Running : FixStatus.Waiting), (server.Find(report).Report.Status, server.Find(report).Fix));
        Assert.Equal(2, AllReports().Count);

        Directory.Delete(server.Folders.Library);
        Directory.Move(server.Folders.Library + "-unmounted", server.Folders.Library);
        await server.PassAsync(Step);
        server.Services.Items[0] = old with { Paths = [InLibrary($"{Name}/{Name} - Cam.mkv")] };
        await server.PassAsync(Step);
        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
    }

    [Fact]
    public async Task Without_the_disk_of_the_series_movies_are_fixed_all_the_same()
    {
        server.Folders.AddToLibrary($"{Wrong}/film.mkv");
        var report = Assert.Single(await server.ScanAsync());
        Directory.Delete(server.Folders.Series);

        await server.FixAsync(OldVersions.Keep, report);
        await server.PassAsync(Step);

        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
    }

    [Fact]
    public async Task After_a_download_that_failed_the_scan_still_finds_the_problem()
    {
        server.Site.AddGoodRelease(FakeServices.ImdbId(Id));
        AddBadVersion();
        var report = Assert.Single(await server.ScanAsync());
        await server.FixAsync(OldVersions.DeleteTorrents, report);
        server.Services.Torrents.RemoveAt(1);
        for (var i = 0; i < 3; i++) await server.PassAsync(Step);
        Assert.Equal(RequestStatus.Failed, server.Store.GetAll().Single().Status);

        Assert.Equal((report.Report.Id, FixStatus.Failed), (Assert.Single(await server.ScanAsync()).Report.Id, server.Find(report).Fix));

        // It is gone in another way, although the request is still there.
        server.Folders.AddToLibrary($"{Name}/Iron.Meadow.2020.720p.BluRay.HUN-B.mkv");
        Assert.Empty(await server.ScanAsync());
    }

    [Fact]
    public async Task Another_request_for_the_movie_does_not_make_it_solved()
    {
        server.Site.Add(FakeServices.ImdbId(Id), "better", "Iron.Meadow.2020.720p.BluRay.HUN.ENG-B");
        server.Folders.LinkInLibrary($"{Name}/{Name}.mkv", server.Folders.AddDownload("Iron.Meadow.2020.720p.BluRay.HUN.ENG-A.mkv"));
        server.Settings.Update(s => s with { Profile = s.Profile with { LanguageTiers = [new(["hu", "en"], [])] } });
        var report = Assert.Single(await server.ScanAsync());
        await server.FixAsync(OldVersions.Keep, report);
        server.Finish(server.Services.Torrents.Single());
        var other = await server.Requests.DownloadAsync(Id, new DownloadRelease("other", "Iron.Meadow.2020.1080p.BluRay.HUN-C"), Admin, default);
        await server.Requests.StopAsync(other.Id, deleteFiles: true);

        for (var i = 0; i < 4; i++) await server.PassAsync(Step);
        await server.PassAsync(TimeSpan.FromMinutes(2));

        Assert.Equal((ReportStatus.Open, FixStatus.NotSolved), (server.Find(report).Report.Status, server.Find(report).Fix));
    }

    [Fact]
    public async Task What_Jellyfin_does_not_have_any_more_is_not_solved()
    {
        AddItem($"{Wrong}/{Bad}.mkv");
        var reports = await server.ScanAsync();
        await server.FixAsync(OldVersions.Keep, reports.Single(r => r.Report.Problem == ReportProblem.Folder));
        server.Services.Items.Clear();

        await server.PassAsync(Step);
        await server.PassAsync(TimeSpan.FromHours(1));

        Assert.All(reports, r => Assert.Equal(ReportStatus.Open, server.Find(r).Report.Status));
        Assert.Contains(reports, r => server.Find(r).Fix == FixStatus.NotSolved);
    }

    [Fact]
    public async Task Jellyfin_is_told_about_renamed_folders_when_the_next_one_has_to_wait()
    {
        server.Folders.AddToLibrary($"{Wrong}/film.mkv");
        server.Services.AddMovie(Id + 1, "Másik", "Copper Lane");
        server.Services.Library.Add(Id + 1);
        server.Folders.AddToLibrary($"Másik {FakeServices.ImdbId(Id + 1)}/film.mkv");
        var reports = (await server.ScanAsync()).ToArray(); // In the order in which they are fixed.
        await server.RestartAsync();
        await server.Requests.GetMovieAsync(reports[0].Report.Item.TmdbId!.Value, default);
        server.Services.Down.Add("api.themoviedb.org"); // It was not asked about the second one yet.

        await server.FixAsync(OldVersions.Keep, reports);

        Assert.Equal(1, reports.Count(r => server.Find(r).Fix == FixStatus.Running));
        Assert.Equal(["/Items/movies/Refresh"], server.Services.Scans);
    }

    [Fact]
    public async Task Jellyfin_is_asked_again_when_it_did_not_answer()
    {
        var old = AddItem($"{Wrong}/Iron.Meadow.2020.720p.BluRay.mkv");
        var report = Assert.Single(await server.ScanAsync());
        server.Services.RefusesScans = true;
        await server.FixAsync(OldVersions.Keep, report);
        server.Services.RefusesScans = false;

        for (var i = 0; i < 70; i++) await server.PassAsync(Step);
        Assert.Equal(["/Items/movies/Refresh"], server.Services.Scans); // Not at every step.
        Assert.Equal(FixStatus.Running, server.Find(report).Fix);

        server.Services.Items[0] = old with { Paths = [InLibrary($"{Name}/{Name} - BluRay-720p.mkv")] };
        await server.PassAsync(Step);
        Assert.Equal(ReportStatus.Resolved, server.Find(report).Report.Status);
    }

    private ProblemFixer Fixer => server.Get<ProblemFixer>();

    /// <summary>Links a video of a quality that the profile does not allow, with its torrent.</summary>
    private FakeTorrent AddBadVersion()
    {
        var torrent = new FakeTorrent("old", server.Folders.Downloads) { State = "uploading" };
        server.Services.Torrents.Add(torrent);
        server.Folders.LinkInLibrary($"{Name}/{Name} - Cam.mkv", server.AddFile(torrent, $"{Bad}.mkv"));
        return torrent;
    }

    /// <summary>Puts a file into the library that Jellyfin goes on listing at this path, whatever becomes of it.</summary>
    private LibraryItem AddItem(string path)
    {
        server.Services.Library.Clear();
        var item = new LibraryItem(Guid.NewGuid(), "Vasrét", FakeServices.ImdbId(Id), $"{Id}", server.Folders.AddToLibrary(path));
        server.Services.Items.Add(item);
        return item;
    }

    private IReadOnlyList<AdminReportView> AllReports() => server.Get<ReportStore>().GetNewest(closed: 100).Reports;

    private string InLibrary(string name) => Path.Combine(server.Folders.Library, name);
}
