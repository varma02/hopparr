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

    private ProblemFixer Fixer => server.Get<ProblemFixer>();

    /// <summary>Links a video of a quality that the profile does not allow, with its torrent.</summary>
    private FakeTorrent AddBadVersion()
    {
        var torrent = new FakeTorrent("old", server.Folders.Downloads) { State = "uploading" };
        server.Services.Torrents.Add(torrent);
        server.Folders.LinkInLibrary($"{Name}/{Name} - Cam.mkv", server.AddFile(torrent, $"{Bad}.mkv"));
        return torrent;
    }

    private string InLibrary(string name) => Path.Combine(server.Folders.Library, name);
}
