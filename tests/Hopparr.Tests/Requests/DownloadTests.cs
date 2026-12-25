using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Requests;

/// <summary>What happens to a download on its way: an admin controls it, someone removes it, and the movie is watched already.</summary>
public sealed class DownloadTests : IAsyncLifetime
{
    private const int MovieId = 100;
    private const string Name = "Iron Meadow (2020) [imdbid-tt0000100]";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(10);

    private readonly TestServer server = new();

    public DownloadTests()
    {
        server.Services.AddMovie(MovieId, "Vasrét"); // Runs for 100 minutes.
        server.Site.AddGoodRelease(FakeServices.ImdbId(MovieId));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => server.DisposeAsync().AsTask();

    [Fact]
    public async Task A_movie_is_watchable_once_enough_of_it_is_there_and_Jellyfin_lists_it()
    {
        var request = await CreateAsync();
        var torrent = Torrent;
        var video = server.AddFile(torrent, "Movie/movie.mkv", progress: 0.29);
        server.AddFile(torrent, "Movie/movie.hu.srt", progress: 1, megabytes: 0);
        server.AddFile(torrent, "Movie/movie.en.srt", progress: 0.5, megabytes: 0);
        await server.PassAsync(CheckInterval);
        Assert.Empty(server.Folders.LibraryFiles());

        server.AddFile(torrent, "Movie/movie.mkv", progress: 0.3);
        await server.PassAsync(CheckInterval);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.hu.srt", $"{Name}/{Name} - BluRay-720p.mkv"], server.Folders.LibraryFiles());
        Assert.Equal(["/Items/movies/Refresh"], server.Services.Scans);
        await server.PassAsync(CheckInterval);
        Assert.False((await ViewAsync(request)).IsWatchable);

        server.Services.Library.Add(MovieId);
        await server.PassAsync(CheckInterval);
        await server.RestartAsync();
        var view = await ViewAsync(request);
        Assert.Equal((RequestStatus.Downloading, true, 0L), (view.Status, view.IsWatchable, view.WaitSeconds));

        server.Finish(torrent);
        await server.PassAsync(CheckInterval);
        view = await ViewAsync(request);
        Assert.Equal((RequestStatus.Importing, false, null), (view.Status, view.IsWatchable, view.WaitSeconds));
        Assert.Equal(2, server.Services.Scans.Count);
        await server.PassAsync(CheckInterval);
        Assert.Equal(RequestStatus.Ready, Find(request).Status);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.en.srt", $"{Name}/{Name} - BluRay-720p.hu.srt", $"{Name}/{Name} - BluRay-720p.mkv"], server.Folders.LibraryFiles());
        Assert.Equal(video, new FileInfo(Path.Combine(server.Folders.Library, Name, $"{Name} - BluRay-720p.mkv")).LinkTarget);
        Assert.Empty(await server.AlertsAsync());
    }

    [Fact]
    public async Task Everything_is_scanned_when_the_library_scan_misses_a_movie_that_could_be_watched()
    {
        await CreateAsync();
        server.AddFile(Torrent, "movie.mkv", progress: 0.5);

        for (var i = 0; i < 40; i++) await server.PassAsync(CheckInterval);

        Assert.Equal(["/Items/movies/Refresh", "/Library/Refresh"], server.Services.Scans);
    }

    [Fact]
    public async Task A_movie_is_only_watched_early_when_the_setting_allows_it()
    {
        server.Settings.Update(_ => ServerSettings.Default with { WatchablePercent = null });
        await CreateAsync();
        Assert.DoesNotContain("sequentialDownload", server.Services.AddedTorrents.Single());
        server.Settings.Update(_ => ServerSettings.Default); // Its beginning is not downloaded first, so that does not help this one.

        await StaysOutOfTheLibraryAsync("movie.mkv");
    }

    [Theory]
    [InlineData("movie.cd1.avi", "movie.cd2.avi")]
    [InlineData("movie.r00")]
    public async Task What_cannot_be_imported_fails_only_once_it_is_complete(params string[] files)
    {
        var request = await CreateAsync();
        await StaysOutOfTheLibraryAsync(files);
        Assert.Equal(RequestStatus.Downloading, Find(request).Status);

        server.Finish(Torrent);
        await server.PassAsync(CheckInterval);
        Assert.Equal(FailureReason.ImportFailed, Find(request).Failure);
    }

    [Fact]
    public async Task A_video_that_is_not_at_its_final_place_yet_is_linked_after_the_download()
    {
        var request = await CreateAsync();
        Torrent.Files.Add(("movie.mkv", 100_000_000, 0.9)); // On disk it is "movie.mkv.!qB".
        await server.PassAsync(CheckInterval);
        Assert.Equal((RequestStatus.Downloading, null), (Find(request).Status, Find(request).VideoPath));

        server.Finish(Torrent);
        await server.PassAsync(CheckInterval);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv"], server.Folders.LibraryFiles());
    }

    [Theory]
    [InlineData(0.30, 30, 100, true)]
    [InlineData(0.29, 30, 100, false)]
    [InlineData(0.04, 1, 100, false)] // Jellyfin reads 4 minutes ahead.
    [InlineData(0.05, 1, 100, true)]
    [InlineData(0.04, 1, null, false)]
    [InlineData(0.05, 1, null, true)]
    [InlineData(0.99, 30, 4, false)]
    public void Enough_means_the_set_part_and_more_than_Jellyfin_reads_ahead(double progress, int percent, int? minutes, bool expected) =>
        Assert.Equal(expected, EarlyWatching.IsEnough(progress, percent, MovieOf(minutes)));

    [Theory]
    [InlineData(95, 100, 0)]
    [InlineData(97, 100, 1)]
    [InlineData(200, 100, 104)]
    [InlineData(86, null, 0)]
    [InlineData(90, null, 4)]
    public void A_viewer_waits_until_the_rest_downloads_faster_than_it_plays(int etaMinutes, int? minutes, int expectedMinutes) =>
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), WaitFor("in the library", 0.5, etaMinutes, minutes));

    [Theory]
    [InlineData(0.25, 75, 30, 5)]   // Until 30 % is there.
    [InlineData(0.25, 300, 30, 204)] // By then it would still be too slow.
    [InlineData(0.31, 69, 30, 0)]   // It is about to be linked.
    [InlineData(0.40, 60, 30, 60)]  // It should have been linked by now, so that is not possible.
    [InlineData(0, 50, 1, 2)]       // Jellyfin reads 4 minutes ahead.
    [InlineData(0.25, 75, null, 75)]
    [InlineData(0.25, 75, 30, 75, 4)]
    [InlineData(0.25, 75, 30, 75, 100, false)]
    public void Before_that_one_waits_for_the_part_that_is_enough(
        double progress, int etaMinutes, int? percent, int expectedMinutes, int minutes = 100, bool isInOrder = true) =>
        Assert.Equal(expectedMinutes, WaitFor(null, progress, etaMinutes, minutes, percent, isInOrder)!.Value.TotalMinutes, 0.001);

    private static TimeSpan? WaitFor(
        string? videoPath, double progress, int etaMinutes, int? minutes, int? percent = 30, bool isInOrder = true) => EarlyWatching.WaitFor(
        new MovieRequest(Guid.NewGuid(), MovieOf(minutes), [], default, RequestStatus.Downloading, default) { VideoPath = videoPath },
        new TorrentStatus("", "", "", TorrentState.Downloading, progress, TimeSpan.FromMinutes(etaMinutes), 1, "", 0, default, 0, 0, default, isInOrder),
        percent);

    [Fact]
    public async Task The_wait_is_known_before_the_movie_can_be_watched()
    {
        var request = await CreateAsync();
        Torrent.Eta = 75 * 60;
        Assert.Equal((false, 5 * 60L), ((await ViewAsync(request)).IsWatchable, (await ViewAsync(request)).WaitSeconds));

        await server.Requests.SetPausedAsync(request.Id, isPaused: true, default);
        Assert.Null((await ViewAsync(request)).WaitSeconds);
    }

    [Fact]
    public async Task Nobody_can_tell_how_long_to_wait_for_a_paused_or_stalled_download()
    {
        var request = await CreateWatchableAsync();
        Torrent.Eta = 200 * 60;
        Assert.Equal((false, 104 * 60L), ((await ViewAsync(request)).IsPaused, (await ViewAsync(request)).WaitSeconds));

        await server.Requests.SetPausedAsync(request.Id, isPaused: true, default);
        Assert.Equal((true, true, null), ((await ViewAsync(request)).IsPaused, (await ViewAsync(request)).IsWatchable, (await ViewAsync(request)).WaitSeconds));
        await server.Requests.SetPausedAsync(request.Id, isPaused: false, default);
        Assert.False((await ViewAsync(request)).IsPaused);

        Torrent.Eta = 8640000;
        Assert.Null((await ViewAsync(request)).WaitSeconds);
    }

    [Theory]
    [InlineData(null, FailureReason.TorrentMissing)]
    [InlineData("error", FailureReason.TorrentBroken)]
    public async Task Half_a_movie_leaves_the_library_when_its_download_fails(string? state, FailureReason reason)
    {
        var request = await CreateWatchableAsync();
        var scans = server.Services.Scans.Count;
        if (state is null) server.Services.Torrents.Clear(); // Without its files.
        else Torrent.State = state;

        for (var i = 0; i < 5; i++) await server.PassAsync(TimeSpan.FromMinutes(1));

        var failed = Find(request);
        Assert.Equal((RequestStatus.Failed, reason, null, false), (failed.Status, failed.Failure, failed.VideoPath, failed.IsWatchable));
        Assert.Empty(Directory.GetFileSystemEntries(server.Folders.Library));
        Assert.Equal(scans + 1, server.Services.Scans.Count);
        Assert.Single(await server.AlertsAsync());
    }

    [Fact]
    public async Task Stopping_deletes_the_torrent_its_files_and_the_link()
    {
        var request = await CreateWatchableAsync();
        var scans = server.Services.Scans.Count;

        var stopped = await server.Requests.StopAsync(request.Id, deleteFiles: true);

        Assert.Equal((RequestStatus.Stopped, null, null, null, false), (stopped.Status, stopped.NextStepAt, stopped.TorrentHash, stopped.VideoPath, stopped.IsWatchable));
        Assert.Empty(server.Services.Torrents);
        Assert.Empty(Directory.GetFiles(server.Folders.Downloads));
        Assert.Empty(Directory.GetFileSystemEntries(server.Folders.Library));
        Assert.Equal(scans + 1, server.Services.Scans.Count);
        await server.PassAsync(TimeSpan.FromDays(1));
        Assert.Equal(RequestStatus.Stopped, Find(request).Status);
        Assert.Empty(await server.AlertsAsync());

        Assert.Equal(request.Id, (await server.Requests.CreateAsync(MovieId, OtherUser, default)).Id); // Others join it.
        await WrongStatusAsync(() => server.Requests.StopAsync(request.Id, deleteFiles: true));
        await WrongStatusAsync(() => server.Requests.SetPausedAsync(request.Id, isPaused: true, default));

        // Jellyfin may still list the movie, but its video is gone.
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Vasrét", FakeServices.ImdbId(MovieId), null, Path.Combine(server.Folders.Library, "gone.mkv")));
        Assert.Equal((RequestStatus.Downloading, FakeServices.HashOf("good")), await ApproveAsync(request));
    }

    [Fact]
    public async Task Stopping_can_leave_the_files_but_never_half_a_movie_in_the_library()
    {
        var request = await CreateWatchableAsync();

        var stopped = await server.Requests.StopAsync(request.Id, deleteFiles: false);

        Assert.Equal((RequestStatus.Stopped, null), (stopped.Status, stopped.TorrentHash));
        Assert.Empty(server.Services.Torrents);
        Assert.Single(Directory.GetFiles(server.Folders.Downloads));
        Assert.Empty(Directory.GetFileSystemEntries(server.Folders.Library));
    }

    [Fact]
    public async Task Stopping_while_the_torrent_is_being_added_leaves_no_torrent()
    {
        var qBittorrentAnswers = new TaskCompletionSource();
        server.Services.AddDelay = qBittorrentAnswers.Task;
        var creating = CreateAsync();
        await WaitUntilAsync(() => server.Store.GetAll() is [{ Status: RequestStatus.Downloading }]);
        await WaitUntilAsync(() => server.Services.Calls.Contains("qbittorrent"));
        server.Clock.Advance(TimeSpan.FromSeconds(5));
        var request = await creating;
        Assert.Null(request.TorrentHash);

        var stopping = server.Requests.StopAsync(request.Id, deleteFiles: true);
        await Task.Delay(50);
        Assert.False(stopping.IsCompleted);
        qBittorrentAnswers.SetResult();

        Assert.Equal(RequestStatus.Stopped, (await stopping).Status);
        Assert.Single(server.Services.AddedTorrents);
        Assert.Empty(server.Services.Torrents);
        await server.PassAsync(TimeSpan.FromDays(1));
        Assert.Empty(server.Services.Torrents);
    }

    [Fact]
    public async Task A_download_that_could_not_be_added_yet_can_be_stopped()
    {
        server.Services.Down.Add("qbittorrent");
        var request = await CreateAsync();

        Assert.Equal(RequestStatus.Stopped, (await server.Requests.StopAsync(request.Id, deleteFiles: true)).Status);
    }

    [Fact]
    public async Task Nothing_changes_when_qBittorrent_does_not_answer_a_stop()
    {
        var request = await CreateWatchableAsync();
        server.Services.Down.Add("qbittorrent");

        await Assert.ThrowsAsync<QBittorrentUnreachableException>(() => server.Requests.StopAsync(request.Id, deleteFiles: true));

        Assert.Equal((RequestStatus.Downloading, true), (Find(request).Status, Find(request).IsWatchable));
        Assert.Single(server.Folders.LibraryFiles());
    }

    [Fact]
    public async Task A_failed_request_starts_over_when_an_admin_approves_it()
    {
        var request = await CreateAsync();
        server.AddFile(Torrent, "readme.txt");
        server.Finish(Torrent);
        await server.PassAsync(CheckInterval);
        Assert.Equal(ImportFailure.NoVideo, Find(request).ImportFailure);

        await ApproveAsync(request);

        var restarted = Find(request);
        Assert.Equal((null, null, null), (restarted.Failure, restarted.ImportFailure, restarted.FailureDetail));
        Assert.Equal((RequestStatus.Downloading, User.UserId), (restarted.Status, restarted.Requesters.Single().UserId));
        await WrongStatusAsync(() => server.Requests.ApproveAsync(request.Id, default));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(null)]
    public async Task An_admin_can_allow_a_denied_movie_again(int? denialDays)
    {
        server.Settings.Update(_ => ServerSettings.Default with { DenialDays = denialDays });
        var request = await CreateAsync();
        Assert.Throws<ApiException>(() => server.Requests.Allow(request.Id));
        await server.Requests.StopAsync(request.Id, deleteFiles: true);
        server.Requests.Deny(request.Id, "Nem jó");
        await Assert.ThrowsAsync<RequestRefusedException>(CreateAsync);

        server.Requests.Allow(request.Id);

        var view = await ViewAsync(request);
        Assert.Equal((RequestStatus.Denied, "Nem jó", null), (view.Status, view.DenialReason, view.Block));
        Assert.NotEqual(request.Id, (await CreateAsync()).Id);
    }

    private FakeTorrent Torrent => server.Services.Torrents.Single();

    private Task<MovieRequest> CreateAsync() => server.Requests.CreateAsync(MovieId, User, default);

    private async Task<MovieRequest> CreateWatchableAsync()
    {
        var request = await CreateAsync();
        server.AddFile(Torrent, "movie.mkv", progress: 0.5);
        await server.PassAsync(CheckInterval);
        server.Services.Library.Add(MovieId);
        await server.PassAsync(CheckInterval);
        Assert.True(Find(request).IsWatchable);
        server.Services.Library.Clear();
        return request;
    }

    private async Task StaysOutOfTheLibraryAsync(params string[] files)
    {
        foreach (var file in files) server.AddFile(Torrent, file, progress: 0.9);
        await server.PassAsync(CheckInterval);
        Assert.Empty(server.Folders.LibraryFiles());
    }

    private async Task<(RequestStatus, string?)> ApproveAsync(MovieRequest request)
    {
        var approved = await server.Requests.ApproveAsync(request.Id, default);
        return (approved.Status, approved.TorrentHash);
    }

    private MovieRequest Find(MovieRequest request) => server.Store.Find(request.Id)!;

    private Task<RequestView> ViewAsync(MovieRequest request) =>
        server.Get<RequestViews>().ShowAsync(Find(request), Language.English, User, default);

    private static Movie MovieOf(int? minutes) => new(1, null, "a", "b", "c", "en", 2020, minutes, null);

    private static async Task WrongStatusAsync(Func<Task> action) =>
        Assert.Equal(ErrorCode.WrongStatus, (await Assert.ThrowsAsync<ApiException>(action)).Code);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
