using System.Net;
using System.Net.Http.Json;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Api;

public sealed class LibraryEndpointTests : IAsyncLifetime
{
    private const int MovieId = 100;
    private const string NewName = "Iron Meadow (2020) [imdbid-tt0000100]";

    private readonly TestServer server = new();
    private readonly HttpClient client = new();

    public async Task InitializeAsync()
    {
        server.Services.AddMovie(MovieId, "Vasrét");
        await server.App.StartAsync();
        client.BaseAddress = new Uri(server.App.Urls.Single());
        client.DefaultRequestHeaders.Add(HopparrHeaders.Secret, "secret");
        client.DefaultRequestHeaders.Add(HopparrHeaders.UserId, Admin.UserId.ToString());
        client.DefaultRequestHeaders.Add(HopparrHeaders.IsAdmin, "true");
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task Lists_movies_with_each_version()
    {
        var link = LinkMovie("Film/film.mkv", "film.mkv");
        var real = server.Folders.AddToLibrary("Film/film - 1080p.mkv");
        var item = AddItem(link, real);

        var page = await client.GetFromJsonAsync<LibraryPage>("/api/admin/library/movies?q=v%26s&start=50&lang=hu");

        Assert.Contains("&sortBy=SortName&sortOrder=Ascending&searchTerm=v%26s&startIndex=50&limit=50", server.Services.LastItemsQuery);
        Assert.Equal(1, page!.Total);
        var movie = Assert.Single(page.Movies);
        Assert.Equal((item.Id, "Vasrét", 2020, "tt0000100", MovieId), (movie.ItemId, movie.Title, movie.Year, movie.ImdbId, movie.TmdbId));
        Assert.Equal([(link, LibraryFileKind.Link), (real, LibraryFileKind.RealFile)], movie.Versions.Select(v => (v.Path, v.Kind)));
        Assert.Equal((5_000_000_000, 720), (movie.Versions[0].SizeBytes, movie.Versions[0].Height));
        Assert.Equal(["hu", "tlh"], movie.Versions[0].AudioLanguages);
        Assert.Equal(["en"], movie.Versions[0].SubtitleLanguages);
    }

    [Fact]
    public async Task Sorts_movies_and_finds_them_by_IMDb_ID()
    {
        AddItem(LinkMovie("Film/film.mkv", "film.mkv"));
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Másik", "tt0000200", "200", LinkMovie("Other/other.mkv", "other.mkv")));

        await client.GetStringAsync("/api/admin/library/movies?sort=Added");
        Assert.Contains("&sortBy=DateCreated,SortName&sortOrder=Descending,Ascending&", server.Services.LastItemsQuery);
        await IsRefusedAsync(ErrorCode.InvalidInput, HttpStatusCode.BadRequest, await client.GetAsync("/api/admin/library/movies?sort=Size"));

        var found = await client.GetFromJsonAsync<LibraryPage>("/api/admin/library/movies?q=tt0000200");
        Assert.Equal((1, "Másik"), (found!.Total, Assert.Single(found.Movies).Title));
        Assert.Equal(0, (await client.GetFromJsonAsync<LibraryPage>("/api/admin/library/movies?q=tt0000300"))!.Total);
    }

    [Theory]
    [InlineData("Some.Movie.2020.720p.BluRay.x264.HUN.ENG-A/movie.mkv", true)]
    [InlineData("movies/some.movie.2020.720p.bluray.x264.hun.eng-a.mkv", true)]
    [InlineData("Some.Movie.2020.720p/movie.mkv", false)]
    public async Task Marks_the_release_that_the_library_has(string download, bool expected)
    {
        var item = AddItem(LinkMovie("Film/film.mkv", download));
        server.Site.AddBadRelease(FakeServices.ImdbId(MovieId));
        server.Site.AddGoodRelease(FakeServices.ImdbId(MovieId));
        var path = $"/api/admin/library/movies/{item.Id}/releases";

        var releases = await client.GetFromJsonAsync<ReleaseView[]>(path);
        Assert.Equal([("good", expected), ("bad", false)], releases!.Select(r => (r.TorrentId, r.IsInLibrary)));

        File.Delete(Download(download)); // The link is broken now, and downloading the release again would repair it.
        Assert.DoesNotContain((await client.GetFromJsonAsync<ReleaseView[]>(path))!, r => r.IsInLibrary);
    }

    [Theory]
    [InlineData("tt0000100", "100")]
    [InlineData("tt0000100", null)]
    [InlineData(null, "100")]
    public async Task A_movie_is_replaced_and_the_old_one_stays_until_then(string? imdbId, string? tmdbId)
    {
        var old = LinkMovie("Old/old.mkv", "old.mkv");
        var item = new LibraryItem(Guid.NewGuid(), "Vasrét", imdbId, tmdbId, old);
        server.Services.Items.Add(item);
        server.Site.AddBadRelease(FakeServices.ImdbId(MovieId));

        var release = Assert.Single((await client.GetFromJsonAsync<ReleaseView[]>($"/api/admin/library/movies/{item.Id}/releases"))!);
        var response = await client.PostAsJsonAsync(
            $"/api/admin/library/movies/{item.Id}/versions/{item.Id}/replace?lang=hu", new DownloadRelease(release.TorrentId, release.Name));
        var view = await response.Content.ReadFromJsonAsync<AdminRequestView>();

        Assert.Equal((RequestStatus.Downloading, old), (view!.Request.Status, view.Replaces));
        await server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.True(File.Exists(old));

        await server.RestartAsync(); // What is replaced must survive that.
        server.Services.TorrentState = "uploading";
        server.Services.ContentPath = server.Folders.AddDownload("new.mkv", 100);
        await server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal([$"{NewName}/{NewName}.mkv"], server.Folders.LibraryFiles());
        Assert.False(Directory.Exists(Path.GetDirectoryName(old)));
        Assert.True(File.Exists(Download("old.mkv")));

        // Jellyfin still lists the old file under the same IDs, so the request is not ready yet.
        Assert.Equal(RequestStatus.Importing, server.Store.Find(view.Request.Id)!.Status);
        server.Services.Items.Clear();
        server.Services.Library.Add(MovieId);
        await server.PassAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(RequestStatus.Ready, server.Store.Find(view.Request.Id)!.Status);
        Assert.Empty(await server.AlertsAsync());
    }

    [Theory]
    [InlineData(null, ErrorCode.MovieNotIdentified, HttpStatusCode.Conflict)]
    [InlineData("tt0009999", ErrorCode.MovieNotFound, HttpStatusCode.NotFound)]
    public async Task A_movie_without_a_usable_ID_cannot_be_replaced(string? imdbId, ErrorCode code, HttpStatusCode status)
    {
        var item = new LibraryItem(Guid.NewGuid(), "Vasrét", imdbId, null, LinkMovie("Old/old.mkv", "old.mkv"));
        server.Services.Items.Add(item);

        await IsRefusedAsync(code, status, await client.GetAsync($"/api/admin/library/movies/{item.Id}/releases"));
        await IsRefusedAsync(code, status, await client.PostAsJsonAsync(
            $"/api/admin/library/movies/{item.Id}/versions/{item.Id}/replace", new DownloadRelease("bad", "x")));
        Assert.Empty(server.Store.GetAll());
    }

    [Fact]
    public async Task Only_the_library_entry_is_deleted_and_the_movie_can_be_requested_again()
    {
        var video = LinkMovie("Film/film.mkv", "film.mkv");
        server.Folders.LinkInLibrary("Film/film.hu.srt", server.Folders.AddDownload("film.srt"));
        server.Folders.AddToLibrary("Film/poster.jpg");
        var torrent = AddTorrent("a", "film.mkv", "film.mkv");
        var item = AddItem(video);

        var preview = await PreviewAsync(item);
        Assert.Equal((video, Download("film.mkv")), (preview.Path, preview.LinkTarget));
        Assert.Equal([InLibrary("Film/film.hu.srt"), video], preview.Files.Order(StringComparer.Ordinal));
        Assert.Equal([new LibraryTorrent("a", "Torrent a", RequiredSeedSeconds: 0)], preview.Torrents);
        Assert.Empty(preview.OtherLinks);

        var response = await DeleteAsync(item, new DeleteLibraryFile(preview.LinkTarget, [], []));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<DeletionResult>();
        Assert.Equal([InLibrary("Film/poster.jpg")], result!.LeftBehind);
        Assert.Equal(preview.Files, result.Deleted);
        Assert.Equal(["Film/poster.jpg"], server.Folders.LibraryFiles());
        Assert.True(File.Exists(Download("film.mkv")));
        Assert.Equal([torrent], server.Services.OtherTorrents);
        Assert.Equal(["/Items/movies/Refresh"], server.Services.Scans);

        server.Services.Items.Clear();
        server.Clock.Advance(TimeSpan.FromSeconds(10));
        var request = await client.PostAsJsonAsync("/api/requests", new CreateRequest(MovieId));
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
    }

    [Fact]
    public async Task Two_movies_linked_to_one_torrent_go_together_only_when_the_admin_accepts_both()
    {
        var first = LinkMovie("First/first.mkv", "Pack/first.mkv");
        var second = LinkMovie("Second/second.mkv", "Pack/second.mkv");
        var other = LinkMovie("Other/other.mkv", "other.mkv");
        AddTorrent("a", "Pack", "Pack/first.mkv", "Pack/second.mkv");
        var otherTorrent = AddTorrent("b", "other.mkv", "other.mkv");
        // No folder of its own, so its content path is the whole downloads folder.
        var looseTorrent = AddTorrent("c", "", "loose.mkv", "loose.srt");
        var item = AddItem(first);

        var preview = await PreviewAsync(item);
        Assert.Equal("a", Assert.Single(preview.Torrents).Hash);
        Assert.Equal([second], preview.OtherLinks);

        await IsRefusedAsync(ErrorCode.LibraryChanged, HttpStatusCode.Conflict, await DeleteAsync(item, new DeleteLibraryFile(preview.LinkTarget, ["a"], [])));
        await IsRefusedAsync(ErrorCode.LibraryChanged, HttpStatusCode.Conflict, await DeleteAsync(item, new DeleteLibraryFile(preview.LinkTarget, ["b"], [second])));
        Assert.Equal(3, server.Services.OtherTorrents.Count);
        Assert.Equal(3, server.Folders.LibraryFiles().Length);

        var response = await DeleteAsync(item, new DeleteLibraryFile(preview.LinkTarget, ["a"], [second]));

        Assert.Equal([first, second], (await response.Content.ReadFromJsonAsync<DeletionResult>())!.Deleted);
        Assert.Equal([otherTorrent, looseTorrent], server.Services.OtherTorrents);
        Assert.Equal([other], Directory.GetFiles(server.Folders.Library, "*", SearchOption.AllDirectories));
        Assert.Equal([InLibrary("Other")], Directory.GetFileSystemEntries(server.Folders.Library));
        Assert.True(File.Exists(Download("other.mkv")));
    }

    [Fact]
    public async Task Tells_how_long_the_torrent_still_has_to_seed()
    {
        var item = AddItem(LinkMovie("Film/film.mkv", "film.mkv"));
        AddTorrent("a", "film.mkv", "film.mkv");
        server.Site.RequiredSeedSecondsPerByte = 10;

        // 1000 bytes at ratio 0.5 need 5000 seconds, and 3600 are done.
        Assert.Equal(1400, Assert.Single((await PreviewAsync(item)).Torrents).RequiredSeedSeconds);
    }

    [Fact]
    public async Task A_link_that_changed_since_the_preview_is_not_deleted()
    {
        var video = LinkMovie("Film/film.mkv", "film.mkv");
        var item = AddItem(video);
        var accepted = new DeleteLibraryFile((await PreviewAsync(item)).LinkTarget, [], []);

        File.Delete(video);
        LinkMovie("Film/film.mkv", "another.mkv");
        await IsRefusedAsync(ErrorCode.LibraryChanged, HttpStatusCode.Conflict, await DeleteAsync(item, accepted));

        File.Delete(video);
        server.Folders.AddToLibrary("Film/film.mkv");
        await IsRefusedAsync(ErrorCode.LibraryChanged, HttpStatusCode.Conflict, await DeleteAsync(item, accepted));
        Assert.True(File.Exists(video));
    }

    [Fact]
    public async Task A_folder_that_became_a_link_since_the_preview_is_not_touched()
    {
        var video = server.Folders.AddToLibrary("Film/film.mkv");
        var item = AddItem(video);
        var accepted = new DeleteLibraryFile((await PreviewAsync(item)).LinkTarget, [], []);

        Directory.Delete(InLibrary("Film"), recursive: true);
        var download = server.Folders.AddDownload("Film/film.mkv");
        server.Folders.LinkInLibrary("Film", Download("Film"));

        await IsRefusedAsync(ErrorCode.LibraryFileUntouchable, HttpStatusCode.Conflict, await DeleteAsync(item, accepted));
        Assert.True(File.Exists(download));
    }

    [Fact]
    public async Task A_real_file_and_a_broken_link_can_be_deleted()
    {
        var real = AddItem(server.Folders.AddToLibrary("Real/film.mkv"));
        server.Folders.LinkInLibrary("Broken/film.mkv", Download("gone.mkv"));
        var broken = AddItem(InLibrary("Broken/film.mkv"));

        Assert.Null((await PreviewAsync(real)).LinkTarget);
        Assert.Equal(Download("gone.mkv"), (await PreviewAsync(broken)).LinkTarget);
        Assert.Equal(HttpStatusCode.OK, (await DeleteAsync(real, new DeleteLibraryFile(null, [], []))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DeleteAsync(broken, new DeleteLibraryFile(Download("gone.mkv"), [], []))).StatusCode);

        Assert.Empty(Directory.GetFileSystemEntries(server.Folders.Library));
    }

    [Theory]
    [InlineData("../downloads/film.mkv")]
    [InlineData("Film/../../downloads/film.mkv")]
    [InlineData("Linked/film.mkv")]
    [InlineData("Film/gone.mkv")]
    [InlineData("Film")]
    public async Task Paths_that_are_not_library_files_are_never_touched(string path)
    {
        var download = server.Folders.AddDownload("film.mkv");
        var kept = LinkMovie("Film/kept.mkv", "film.mkv");
        server.Folders.LinkInLibrary("Linked", server.Folders.Downloads);
        AddTorrent("a", "film.mkv", "film.mkv");
        var item = AddItem(server.Folders.Library + "/" + path);

        const ErrorCode code = ErrorCode.LibraryFileUntouchable;
        await IsRefusedAsync(code, HttpStatusCode.Conflict, await client.GetAsync(DeletionPath(item)));
        await IsRefusedAsync(code, HttpStatusCode.Conflict, await DeleteAsync(item, new DeleteLibraryFile(null, ["a"], [])));
        await IsRefusedAsync(code, HttpStatusCode.Conflict, await client.PostAsJsonAsync(
            $"/api/admin/library/movies/{item.Id}/versions/{item.Id}/replace", new DownloadRelease("bad", "x")));

        Assert.True(File.Exists(download) && File.Exists(kept));
        Assert.Single(server.Services.OtherTorrents);
        Assert.Empty(server.Store.GetAll());
    }

    [Fact]
    public async Task Nothing_is_deleted_while_qBittorrent_does_not_answer()
    {
        var video = LinkMovie("Film/film.mkv", "film.mkv");
        var item = AddItem(video);
        server.Services.Down.Add("qbittorrent");

        await IsRefusedAsync(ErrorCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, await DeleteAsync(item, new DeleteLibraryFile(Download("film.mkv"), [], [])));
        Assert.True(File.Exists(video));
    }

    [Fact]
    public async Task An_unknown_movie_or_version_is_not_found()
    {
        var item = AddItem(LinkMovie("Film/film.mkv", "film.mkv"));

        foreach (var (movie, version) in new[] { (item.Id, Guid.NewGuid()), (Guid.NewGuid(), item.Id) })
        {
            await IsRefusedAsync(ErrorCode.MovieNotFound, HttpStatusCode.NotFound,
                await client.GetAsync($"/api/admin/library/movies/{movie}/versions/{version}/deletion"));
        }
    }

    private string LinkMovie(string libraryName, string downloadName)
    {
        server.Folders.LinkInLibrary(libraryName, server.Folders.AddDownload(downloadName));
        return InLibrary(libraryName);
    }

    private LibraryItem AddItem(params string[] paths)
    {
        var item = new LibraryItem(Guid.NewGuid(), "Vasrét", FakeServices.ImdbId(MovieId), $"{MovieId}", paths);
        server.Services.Items.Add(item);
        return item;
    }

    private OtherTorrent AddTorrent(string hash, string content, params string[] files)
    {
        var torrent = new OtherTorrent(hash, server.Folders.Downloads, Download(content).TrimEnd('/'), files);
        server.Services.OtherTorrents.Add(torrent);
        return torrent;
    }

    private async Task<DeletionPreview> PreviewAsync(LibraryItem item) =>
        (await client.GetFromJsonAsync<DeletionPreview>(DeletionPath(item)))!;

    private Task<HttpResponseMessage> DeleteAsync(LibraryItem item, DeleteLibraryFile accepted) =>
        client.PostAsJsonAsync(DeletionPath(item), accepted);

    private static string DeletionPath(LibraryItem item) => $"/api/admin/library/movies/{item.Id}/versions/{item.Id}/deletion";

    private static async Task IsRefusedAsync(ErrorCode code, HttpStatusCode status, HttpResponseMessage response) =>
        Assert.Equal((status, code), (response.StatusCode, (await response.Content.ReadFromJsonAsync<ApiError>())!.Code));

    private string InLibrary(string name) => Path.Combine(server.Folders.Library, name);

    private string Download(string name) => Path.Combine(server.Folders.Downloads, name);
}
