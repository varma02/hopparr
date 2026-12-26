using Hopparr.Server.Api;
using Hopparr.Server.Library;
using Hopparr.Server.Requests;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Requests;

/// <summary>What an admin picks by hand: releases and files, also for a movie that has one already.</summary>
public sealed class VersionTests : IAsyncLifetime
{
    private const int MovieId = 100;
    private const string Name = "Iron Meadow (2020) [imdbid-tt0000100]";
    private static readonly string ImdbId = FakeServices.ImdbId(MovieId);
    private static readonly DownloadRelease Good = new("good", "Some.Movie.2020.720p.BluRay.x264.HUN.ENG-A");
    private static readonly DownloadRelease Other = new("other", "Some.Movie.2020.1080p.WEB-DL.HUN-B");
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(10);

    private readonly TestServer server = new();

    public VersionTests() => server.Services.AddMovie(MovieId, "Vasrét");

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => server.DisposeAsync().AsTask();

    [Fact]
    public async Task A_second_release_is_downloaded_beside_the_first_and_becomes_a_version()
    {
        server.Site.AddGoodRelease(ImdbId);
        var main = await server.Requests.CreateAsync(MovieId, User, default);

        var extra = await DownloadAsync(Other);
        Assert.Equal((true, RequestStatus.Downloading, Admin.UserId), (extra.IsExtra, extra.Status, extra.Requesters.Single().UserId));
        Assert.Equal([main.Id, extra.Id], new[] { (await DownloadAsync(Good)).Id, (await DownloadAsync(Other)).Id }); // They are on their way.
        Assert.Equal(2, server.Store.GetAll().Count);

        // Others only have to do with the first one.
        Assert.Equal(main.Id, (await server.Requests.CreateAsync(MovieId, OtherUser, default)).Id);
        Assert.Equal(main.Id, Assert.Single(server.Requests.GetCurrent(new HashSet<int> { MovieId })).Id);

        foreach (var torrent in server.Services.Torrents) server.Finish(torrent);
        await server.PassAsync(CheckInterval);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv", $"{Name}/{Name} - WebDl-1080p.mkv"], server.Folders.LibraryFiles());

        // Jellyfin lists one path per movie, and the others only as its versions.
        var first = Path.Combine(server.Folders.Library, Name, $"{Name} - BluRay-720p.mkv");
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Vasrét", ImdbId, null, first));
        await server.PassAsync(CheckInterval);
        Assert.Equal((RequestStatus.Ready, RequestStatus.Importing), (Find(main).Status, Find(extra).Status));
        server.Services.Items[0] = server.Services.Items[0] with { Paths = [first, Find(extra).VideoPath!] };
        await server.PassAsync(CheckInterval);
        Assert.Equal(RequestStatus.Ready, Find(extra).Status);
    }

    [Fact]
    public async Task A_version_that_is_still_downloading_does_not_make_the_movie_ready()
    {
        server.Site.AddGoodRelease(ImdbId);
        var main = await server.Requests.CreateAsync(MovieId, User, default);
        var extra = await DownloadAsync(Other);
        await server.Requests.StopAsync(main.Id, deleteFiles: true);
        server.AddFile(server.Services.Torrents.Single(), "movie.mkv", progress: 0.5);
        await server.PassAsync(CheckInterval);
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Vasrét", ImdbId, null, Find(extra).VideoPath!));
        await server.PassAsync(CheckInterval);
        Assert.True(Find(extra).IsWatchable);

        Assert.Equal(RequestStatus.Downloading, (await server.Requests.ApproveAsync(main.Id, default)).Status);
    }

    [Fact]
    public async Task A_release_for_a_movie_of_the_library_gives_its_folder_the_right_name()
    {
        var old = server.Folders.AddToLibrary("Vasrét (2020)/Vasrét.2020.1080p.WEB-DL.mkv", 90);
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Vasrét", null, $"{MovieId}", old));

        var request = await DownloadAsync(Good);
        Assert.Equal(["Vasrét (2020)/Vasrét.2020.1080p.WEB-DL.mkv"], server.Folders.LibraryFiles()); // Not before there is something to link.
        server.Finish(server.Services.Torrents.Single());
        await server.PassAsync(CheckInterval);

        Assert.True(request.IsExtra);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv", $"{Name}/{Name} - WebDl-1080p.mkv"], server.Folders.LibraryFiles());
        Assert.Equal(Path.Combine(server.Folders.Library, Name, $"{Name} - BluRay-720p.mkv"), Find(request).VideoPath);
        Assert.False(Directory.Exists(Path.Combine(server.Folders.Library, "Vasrét (2020)")));
    }

    [Fact]
    public async Task A_folder_that_cannot_be_renamed_stays_and_the_release_gets_its_own()
    {
        var old = server.Folders.AddToLibrary("Dráma/Vasrét.mkv", 90);
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Vasrét", null, $"{MovieId}", old));
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Más", null, "101", server.Folders.AddToLibrary("Dráma/Más.mkv", 90)));

        await DownloadAsync(Good);
        server.Finish(server.Services.Torrents.Single());
        await server.PassAsync(CheckInterval);

        Assert.Equal(["Dráma/Más.mkv", "Dráma/Vasrét.mkv", $"{Name}/{Name} - BluRay-720p.mkv"], server.Folders.LibraryFiles());
    }

    [Fact]
    public async Task Other_requests_for_the_movie_know_where_their_videos_went()
    {
        var (main, linked) = await MoveElsewhereAsync("Vasrét");

        await DownloadAsync(Other);
        server.Finish(server.Services.Torrents[1]);
        await server.PassAsync(CheckInterval);
        Assert.Equal(linked, Find(main).VideoPath);

        // Half a movie does not stay.
        await server.Requests.StopAsync(main.Id, deleteFiles: true);
        Assert.Equal([$"{Name}/{Name} - WebDl-1080p.mkv"], server.Folders.LibraryFiles());
    }

    [Fact]
    public async Task A_request_that_fails_after_a_rename_knows_where_its_video_went()
    {
        var (main, linked) = await MoveElsewhereAsync("Vasrét");

        server.Finish(server.Services.Torrents.Single());
        File.Delete(Find(main).ContentPath!);
        await server.PassAsync(CheckInterval);

        Assert.Equal((RequestStatus.Failed, ImportFailure.ContentMissing, linked), (Find(main).Status, Find(main).ImportFailure, Find(main).VideoPath));
    }

    [Fact]
    public async Task Requests_know_what_was_moved_before_a_rename_failed()
    {
        var (main, _) = await MoveElsewhereAsync("A");
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Vasrét", null, $"{MovieId}", server.Folders.AddToLibrary("B/film.mkv", 90)));
        var renamer = server.Get<LibraryRenamer>();
        var plan = await renamer.PlanAsync(main.Movie, default);
        File.Delete(Path.Combine(server.Folders.Library, "B/film.mkv")); // Someone does that at the same moment.

        Assert.Throws<ImportException>(() => renamer.Apply(plan));

        Assert.Equal(Name, Path.GetFileName(Path.GetDirectoryName(Find(main).VideoPath)));
        Assert.Equal(Find(main).ContentPath, LibraryFolder.TargetOf(Find(main).VideoPath!));
    }

    /// <summary>A movie can be watched while it downloads. Then someone gives its folder another name, and Jellyfin notices.</summary>
    /// <returns>Also where its video was.</returns>
    private async Task<(MovieRequest Request, string Linked)> MoveElsewhereAsync(string folder)
    {
        server.Site.AddGoodRelease(ImdbId);
        var main = await server.Requests.CreateAsync(MovieId, User, default);
        server.AddFile(server.Services.Torrents.Single(), "movie.mkv", progress: 0.5);
        await server.PassAsync(CheckInterval);
        var linked = Find(main).VideoPath!;
        var elsewhere = linked.Replace($"/{Name}/", $"/{folder}/");
        Directory.Move(Path.GetDirectoryName(linked)!, Path.GetDirectoryName(elsewhere)!);
        server.Store.MovePaths(new Dictionary<string, string> { [linked] = elsewhere });
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Vasrét", ImdbId, null, elsewhere));
        server.Clock.Advance(CheckInterval);
        return (main, linked);
    }

    [Theory]
    [InlineData(RequestStatus.WaitingForApproval)]
    [InlineData(RequestStatus.NotFound)]
    [InlineData(RequestStatus.Failed)]
    [InlineData(RequestStatus.Stopped)]
    public async Task A_request_that_waits_takes_the_release(RequestStatus status)
    {
        if (status == RequestStatus.WaitingForApproval) server.LimitMovies(new UserLimit(User.UserId, UserLimitMode.Custom, new RequestLimit(0, 7)));
        if (status is RequestStatus.Failed or RequestStatus.Stopped) server.Site.AddGoodRelease(ImdbId);
        var request = await server.Requests.CreateAsync(MovieId, User, default);
        if (status == RequestStatus.Stopped) await server.Requests.StopAsync(request.Id, deleteFiles: true);
        if (status == RequestStatus.Failed)
        {
            server.Services.Torrents.Clear();
            for (var i = 0; i < 2; i++) await server.PassAsync(CheckInterval);
        }
        Assert.Equal(status, Find(request).Status);

        var picked = await DownloadAsync(Other);

        Assert.Equal((request.Id, false, "other", User.UserId), (picked.Id, picked.IsExtra, picked.TorrentId, picked.Requesters.Single().UserId));
        Assert.Equal((null, RequestStatus.Downloading), (picked.Failure, picked.Status));
        Assert.Single(server.Store.GetAll());
    }

    [Fact]
    public async Task An_extra_that_was_stopped_is_picked_again_or_denied_without_blocking_the_movie()
    {
        server.Site.AddGoodRelease(ImdbId);
        var main = await server.Requests.CreateAsync(MovieId, User, default);
        var extra = await DownloadAsync(Other);
        await server.Requests.StopAsync(extra.Id, deleteFiles: true);

        Assert.Equal((extra.Id, RequestStatus.Downloading), ((await DownloadAsync(Other)).Id, Find(extra).Status));

        await server.Requests.StopAsync(extra.Id, deleteFiles: true);
        await server.Requests.StopAsync(main.Id, deleteFiles: true);
        server.Requests.Allow(server.Requests.Deny(main.Id, null).Id);
        server.Requests.Deny(extra.Id, null);
        Assert.False((await server.Requests.CreateAsync(MovieId, User, default)).IsExtra);
    }

    [Fact]
    public async Task Extras_are_not_taken_from_a_limit()
    {
        server.Services.AddMovie(101, "Második");
        server.Services.Library.Add(MovieId);
        var limited = Admin with { IsAdmin = false }; // An administrator who lost that right later.
        server.LimitMovies(new UserLimit(limited.UserId, UserLimitMode.Custom, new RequestLimit(1, 7)));

        await DownloadAsync(Good);

        Assert.Equal(RequestStatus.NotFound, (await server.Requests.CreateAsync(101, limited, default)).Status);
    }

    [Fact]
    public async Task A_failed_pack_is_solved_by_choosing_its_file()
    {
        server.Site.AddGoodRelease(ImdbId);
        var request = await server.Requests.CreateAsync(MovieId, User, default);
        var torrent = server.Services.Torrents.Single();
        var video = server.AddFile(torrent, "Pack/first.mkv");
        server.AddFile(torrent, "Pack/second.mkv", megabytes: 110);
        server.Finish(torrent);
        await server.PassAsync(CheckInterval);
        Assert.Equal((ImportFailure.SeveralVideos, torrent.Hash), (Find(request).ImportFailure, Find(request).TorrentHash));

        var imported = await ImportAsync(torrent, "Pack/first.mkv");

        Assert.Equal((request.Id, RequestStatus.Importing, false), (imported.Id, imported.Status, imported.IsExtra));
        Assert.Equal(video, new FileInfo(imported.VideoPath!).LinkTarget);
        Assert.Equal(imported.Id, (await ImportAsync(torrent, "Pack/first.mkv")).Id); // Clicked twice.
        server.Services.Library.Add(MovieId);
        await server.PassAsync(CheckInterval);
        Assert.Equal(RequestStatus.Ready, Find(request).Status);

        // The other file of the same torrent is another version.
        Assert.Equal((true, "second.mkv"), (await ImportAsync(torrent, "Pack/second.mkv")) is var second ? (second.IsExtra, Path.GetFileName(second.ContentPath)) : default);
    }

    [Fact]
    public async Task A_torrent_that_someone_else_added_is_imported_once_it_is_complete()
    {
        var torrent = AddTorrent("radarr");
        server.AddFile(torrent, "movie.mkv", progress: 0.9);
        server.AddFile(torrent, "disc.iso", megabytes: 500);

        var request = await ImportAsync(torrent, "movie.mkv");
        await server.PassAsync(CheckInterval);
        Assert.Equal((RequestStatus.Downloading, "Torrent radarr", false), (Find(request).Status, request.TorrentName, request.IsExtra));
        Assert.Empty(server.Folders.LibraryFiles()); // It does not download its beginning first, so it cannot be watched yet.

        server.Finish(torrent);
        await server.PassAsync(CheckInterval);
        Assert.Equal([$"{Name}/{Name}.mkv"], server.Folders.LibraryFiles());
        Assert.Empty(server.Services.AddedTorrents);
    }

    [Fact]
    public async Task A_running_download_takes_the_choice_of_its_own_file()
    {
        server.Site.AddGoodRelease(ImdbId);
        var request = await server.Requests.CreateAsync(MovieId, User, default);
        var torrent = server.Services.Torrents.Single();
        server.AddFile(torrent, "wrong.mkv", progress: 0.5, megabytes: 300);
        var right = server.AddFile(torrent, "right.mkv", progress: 0.5);
        await server.PassAsync(CheckInterval);
        Assert.EndsWith("wrong.mkv", Find(request).ContentPath);

        var chosen = await ImportAsync(torrent, "right.mkv");

        Assert.Equal((request.Id, "good", RequestStatus.Downloading), (chosen.Id, chosen.TorrentId, chosen.Status));
        Assert.Equal($"{Name}/{Name}.mkv", string.Join(";", server.Folders.LibraryFiles()));
        Assert.Equal(right, new FileInfo(chosen.VideoPath!).LinkTarget);
    }

    [Fact]
    public async Task Stopping_keeps_a_torrent_that_another_movie_needs()
    {
        server.Services.AddMovie(101, "Második", "Second Meadow");
        var torrent = AddTorrent("pack");
        server.AddFile(torrent, "first.mkv", progress: 0.1);
        server.AddFile(torrent, "second.mkv", progress: 0.1);
        var first = await ImportAsync(torrent, "first.mkv");
        var second = await server.Requests.ImportAsync(101, new ImportVideo(torrent.Hash, "second.mkv"), Admin, default);

        await server.Requests.StopAsync(first.Id, deleteFiles: true);
        Assert.Equal((RequestStatus.Downloading, torrent), (Find(second).Status, Assert.Single(server.Services.Torrents)));

        await server.Requests.StopAsync(second.Id, deleteFiles: true);
        Assert.Empty(server.Services.Torrents);
    }

    [Theory]
    [InlineData("pack", "readme.txt")]
    [InlineData("pack", "../first.mkv")]
    [InlineData("other", "first.mkv")]
    [InlineData("all", "first.mkv")]
    public async Task Only_a_video_of_a_torrent_can_be_imported(string hash, string path)
    {
        var torrent = AddTorrent("pack");
        server.AddFile(torrent, "first.mkv");
        server.AddFile(torrent, "readme.txt");

        var error = await Assert.ThrowsAsync<ApiException>(() => server.Requests.ImportAsync(MovieId, new ImportVideo(hash, path), Admin, default));

        Assert.Equal(ErrorCode.InvalidInput, error.Code);
        Assert.Empty(server.Store.GetAll());
    }

    [Fact]
    public async Task A_file_that_qBittorrent_was_told_to_leave_out_is_not_imported()
    {
        var torrent = AddTorrent("pack");
        server.AddFile(torrent, "first.mkv", progress: 0.02);
        torrent.State = "stalledUP";

        var request = await ImportAsync(torrent, "first.mkv");

        Assert.Equal((RequestStatus.Failed, ImportFailure.ContentMissing), (request.Status, request.ImportFailure));
        Assert.Empty(server.Folders.LibraryFiles());
    }

    private FakeTorrent AddTorrent(string hash)
    {
        var torrent = new FakeTorrent(hash, server.Folders.Downloads);
        server.Services.Torrents.Add(torrent);
        return torrent;
    }

    private Task<MovieRequest> DownloadAsync(DownloadRelease release) => server.Requests.DownloadAsync(MovieId, release, Admin, default);

    private Task<MovieRequest> ImportAsync(FakeTorrent torrent, string file) =>
        server.Requests.ImportAsync(MovieId, new ImportVideo(torrent.Hash, file), Admin, default);

    private MovieRequest Find(MovieRequest request) => server.Store.Find(request.Id)!;
}
