using System.Net;
using System.Net.Http.Json;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Api;

public sealed class MediaEndpointTests : IAsyncLifetime
{
    private const int MovieId = 100, SeriesId = 42;
    private const string Imdb = "tt0000200", Folder = "The Show (2021) [imdbid-tt0000200]";

    private readonly TestServer server = new();
    private readonly HttpClient client = new();

    public async Task InitializeAsync()
    {
        server.Services.AddMovie(MovieId, "Vasrét", genres: """{"id": 18, "name": "Dráma"}, {"id": 99999, "name": "?"}""");
        server.Services.Tvdb.Add(new FakeSeries(SeriesId, "The Show", Imdb)
        {
            Titles = { ["hun"] = "A sorozat", ["eng"] = "The Show" }, Overviews = { ["hun"] = "Magyarul." }, Genres = ["Drama", "Mini-Series"],
        }.With(1, 1, "2021-08-01").With(1, 2, "2021-08-08"));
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
    public async Task Says_what_a_movie_is_that_the_library_lacks()
    {
        var page = await PageAsync("movies", $"id={MovieId}&lang=hu");

        Assert.Equal((MovieId, "tt0000100", "Vasrét", "Eredeti cím", 2020, null, 100), (page.Info.Id, page.Info.ImdbId, page.Info.Title, page.Info.OriginalTitle, page.Info.Year, page.Info.Overview, page.Info.RuntimeMinutes));
        Assert.Equal(["Dráma"], page.Info.Genres);
        Assert.Empty(page.Items);
        Assert.Empty(page.Folders);
        Assert.Empty(page.Files);

        var english = (await PageAsync("movies", $"id={MovieId}&lang=en")).Info;
        Assert.Equal(("Iron Meadow", "In English.", "Drama"), (english.Title, english.Overview, english.Genres.Single()));
    }

    [Fact]
    public async Task Shows_everything_in_the_folder_of_a_movie()
    {
        var video = LinkMovie("Film/film.mkv", "film.mkv", 100);
        server.Folders.AddToLibrary("Film/poster.jpg", 1);
        server.Folders.LinkInLibrary("Film/broken.srt", "/nowhere.srt");
        server.Folders.AddToLibrary("Film/extras/making of.mkv", 2);
        var item = AddMovie(video);

        foreach (var key in new[] { $"id={MovieId}", $"itemId={item.Id}", $"id={MovieId}&itemId={Guid.NewGuid()}" })
        {
            var page = await PageAsync("movies", key);
            Assert.Equal([item.Id], page.Items);
            Assert.Equal([new MediaFolder(InLibrary("Film"), null)], page.Folders);
            Assert.Equal(
                [
                    ("Film/broken.srt", LibraryFileKind.BrokenLink, null, false), ("Film/extras/making of.mkv", LibraryFileKind.RealFile, 2_000_000, false),
                    ("Film/film.mkv", LibraryFileKind.Link, 100_000_000, true), ("Film/poster.jpg", LibraryFileKind.RealFile, 1_000_000, false),
                ],
                page.Files.Select(f => (Path.GetRelativePath(server.Folders.Library, f.Path), f.Kind, f.SizeBytes, f.Video is not null)));
        }
    }

    [Fact]
    public async Task Removes_a_movie_with_its_folder_and_keeps_the_download()
    {
        var item = AddMovie(LinkMovie("Film/film.mkv", "film.mkv"));
        server.Folders.AddToLibrary("Film/poster.jpg");
        server.Folders.AddToLibrary("Film/extras/deep/making of.mkv");
        Directory.CreateDirectory(InLibrary("Film/empty"));
        AddTorrent("a", "film.mkv");
        var media = new MediaKey(MovieId, item.Id);

        var preview = await PreviewAsync("movies", new MediaFiles(media, null));
        Assert.Equal(3, preview.Files.Count);
        Assert.Equal([InLibrary("Film/extras/deep/making of.mkv")], preview.RealVideos);
        Assert.Equal("a", Assert.Single(preview.Torrents).Hash);
        var result = await DeletedAsync("movies", new DeleteMediaFiles(media, null, preview.Files, preview.RealVideos, [], []));

        Assert.Empty(result.LeftBehind);
        Assert.False(Directory.Exists(InLibrary("Film")));
        Assert.True(Directory.Exists(server.Folders.Library));
        Assert.True(File.Exists(Download("film.mkv")));
        Assert.Single(server.Services.Torrents);
    }

    [Fact]
    public async Task Nothing_goes_when_the_folder_has_changed()
    {
        var item = AddMovie(LinkMovie("Film/film.mkv", "film.mkv"));
        var media = new MediaKey(MovieId, item.Id);
        var preview = await PreviewAsync("movies", new MediaFiles(media, null));
        server.Folders.AddToLibrary("Film/new.nfo");

        await IsRefusedAsync(ErrorCode.LibraryChanged, HttpStatusCode.Conflict, await client.PostAsJsonAsync("/api/admin/media/movies/deletion", new DeleteMediaFiles(media, null, preview.Files, preview.RealVideos, [], [])));
        Assert.Equal(["Film/film.mkv", "Film/new.nfo"], server.Folders.LibraryFiles());
    }

    [Fact]
    public async Task Nothing_goes_when_a_link_has_become_a_real_file()
    {
        AddMovie(LinkMovie("Film/film.mkv", "film.mkv"));
        var media = new MediaKey(MovieId, null);
        var preview = await PreviewAsync("movies", new MediaFiles(media, null));
        Assert.Empty(preview.RealVideos);
        File.Delete(InLibrary("Film/film.mkv"));
        await File.WriteAllTextAsync(InLibrary("Film/film.mkv"), "real");

        await IsRefusedAsync(ErrorCode.LibraryChanged, HttpStatusCode.Conflict,
            await client.PostAsJsonAsync("/api/admin/media/movies/deletion", new DeleteMediaFiles(media, null, preview.Files, preview.RealVideos, [], [])));
        Assert.True(File.Exists(InLibrary("Film/film.mkv")));
    }

    [Fact]
    public async Task Only_the_movie_goes_from_a_folder_with_others()
    {
        var item = AddMovie(LinkMovie("Mixed/film.mkv", "film.mkv"));
        server.Folders.AddToLibrary("Mixed/film.hu.srt");
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Másik", "tt0000300", "300", LinkMovie("Mixed/other.mkv", "other.mkv")));
        var media = new MediaKey(MovieId, item.Id);

        var page = await PageAsync("movies", $"id={MovieId}");
        Assert.Equal([new MediaFolder(InLibrary("Mixed"), FolderObstacle.SeveralMedia)], page.Folders);
        Assert.Equal([InLibrary("Mixed/film.hu.srt"), InLibrary("Mixed/film.mkv")], page.Files.Select(f => f.Path));
        var preview = await PreviewAsync("movies", new MediaFiles(media, null));
        await DeletedAsync("movies", new DeleteMediaFiles(media, null, preview.Files, preview.RealVideos, [], []));

        Assert.Equal(["Mixed/other.mkv"], server.Folders.LibraryFiles());
    }

    [Fact]
    public async Task A_single_file_takes_only_what_belongs_to_it()
    {
        var item = AddMovie(LinkMovie("Film/film.mkv", "film.mkv"));
        server.Folders.LinkInLibrary("Film/film.hu.srt", server.Folders.AddDownload("film.srt"));
        server.Folders.AddToLibrary("Film/film.jpg");
        AddTorrent("a", "film.mkv", "film.srt");
        var media = new MediaKey(null, item.Id);

        // Neither a picture nor a subtitle says anything about the video and its torrent.
        foreach (var file in new[] { "Film/film.jpg", "Film/film.hu.srt" })
        {
            var one = await PreviewAsync("movies", new MediaFiles(media, [InLibrary(file)]));
            Assert.Equal([InLibrary(file)], one.Files);
            Assert.Empty(one.Torrents);
        }
        var preview = await PreviewAsync("movies", new MediaFiles(media, [InLibrary("Film/film.mkv")]));
        Assert.Equal([InLibrary("Film/film.hu.srt"), InLibrary("Film/film.mkv")], preview.Files.Order(StringComparer.Ordinal));
        await DeletedAsync("movies", new DeleteMediaFiles(media, [InLibrary("Film/film.mkv")], preview.Files, preview.RealVideos, ["a"], []));

        Assert.Equal(["Film/film.jpg"], server.Folders.LibraryFiles());
        Assert.Empty(server.Services.Torrents);
    }

    [Theory]
    [InlineData("Other/other.mkv")]
    [InlineData("Film")]
    [InlineData("../downloads/film.mkv")]
    public async Task Refuses_what_is_not_a_file_of_the_movie(string path)
    {
        var item = AddMovie(LinkMovie("Film/film.mkv", "film.mkv"));
        server.Folders.AddToLibrary("Other/other.mkv");

        await IsRefusedAsync(ErrorCode.LibraryChanged, HttpStatusCode.Conflict,
            await client.PostAsJsonAsync("/api/admin/media/movies/deletion-preview", new MediaFiles(new MediaKey(MovieId, item.Id), [InLibrary(path)])));
    }

    [Fact]
    public async Task Shows_the_files_of_a_series_by_season_and_removes_it()
    {
        AddSeriesFile($"{Folder}/Season 1/The Show S01E01.mkv");
        AddSeriesFile($"{Folder}/Season 1/The Show S01E01.hu.srt");
        AddSeriesFile($"{Folder}/Season 2/folder.jpg");
        AddSeriesFile($"{Folder}/tvshow.nfo");
        AddSeriesFile("Other/Season 1/Other S01E01.mkv");
        server.Services.ScanSeries();

        var page = await PageAsync("series", $"id={SeriesId}&lang=hu");

        Assert.Equal(("A sorozat", "Magyarul.", 2021), (page.Info.Title, page.Info.Overview, page.Info.Year));
        Assert.Equal(["Drama", "Mini-Series"], page.Info.Genres);
        Assert.Equal(
            [("The Show S01E01.hu.srt", 1, ""), ("The Show S01E01.mkv", 1, "1"), ("folder.jpg", 2, ""), ("tvshow.nfo", null, "")],
            page.Files.Select(f => (Path.GetFileName(f.Path), f.Season, string.Join(',', f.Episodes))));

        var media = new MediaKey(SeriesId, null);
        var preview = await PreviewAsync("series", new MediaFiles(media, null));
        await DeletedAsync("series", new DeleteMediaFiles(media, null, preview.Files, preview.RealVideos, [], []));
        Assert.Equal(["Other"], Directory.GetDirectories(server.Folders.Series).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Works_without_TMDB_for_what_Jellyfin_has()
    {
        var item = AddMovie(LinkMovie("Film/film.mkv", "film.mkv"));
        server.Services.Down.Add("api.themoviedb.org");

        var page = await PageAsync("movies", $"id={MovieId}&itemId={item.Id}");
        Assert.Equal((MovieId, "Vasrét", null), (page.Info.Id, page.Info.Title, page.Info.PosterUrl));
        Assert.Single(page.Files);
        // A request knows only the ID.
        Assert.Equal(item.Id, Assert.Single((await PageAsync("movies", $"id={MovieId}")).Items));
        // Not that there is no such movie, because nobody knows.
        await IsRefusedAsync(ErrorCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, await client.GetAsync("/api/admin/media/movies?id=7"));
    }

    [Fact]
    public async Task Says_when_there_is_no_such_thing()
    {
        await IsRefusedAsync(ErrorCode.InvalidInput, HttpStatusCode.BadRequest, await client.GetAsync("/api/admin/media/movies"));
        await IsRefusedAsync(ErrorCode.MovieNotFound, HttpStatusCode.NotFound, await client.GetAsync("/api/admin/media/movies?id=7"));
        await IsRefusedAsync(ErrorCode.SeriesNotFound, HttpStatusCode.NotFound, await client.GetAsync($"/api/admin/media/series?itemId={Guid.NewGuid()}"));
        await IsRefusedAsync(ErrorCode.LibraryFileUntouchable, HttpStatusCode.Conflict,
            await client.PostAsJsonAsync("/api/admin/media/movies/deletion-preview", new MediaFiles(new MediaKey(MovieId, null), null)));

        client.DefaultRequestHeaders.Remove(HopparrHeaders.IsAdmin);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/admin/media/movies?id={MovieId}")).StatusCode);
    }

    private async Task<MediaPage> PageAsync(string kind, string query)
    {
        server.Clock.Advance(TimeSpan.FromSeconds(6));
        return (await client.GetFromJsonAsync<MediaPage>($"/api/admin/media/{kind}?{query}"))!;
    }

    private async Task<MediaDeletionPreview> PreviewAsync(string kind, MediaFiles files)
    {
        var response = await client.PostAsJsonAsync($"/api/admin/media/{kind}/deletion-preview", files);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MediaDeletionPreview>())!;
    }

    private async Task<DeletionResult> DeletedAsync(string kind, DeleteMediaFiles accepted)
    {
        var response = await client.PostAsJsonAsync($"/api/admin/media/{kind}/deletion", accepted);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DeletionResult>())!;
    }

    private static async Task IsRefusedAsync(ErrorCode code, HttpStatusCode status, HttpResponseMessage response) =>
        Assert.Equal((status, code), (response.StatusCode, (await response.Content.ReadFromJsonAsync<ApiError>())!.Code));

    private string LinkMovie(string libraryName, string downloadName, int megabytes = 0)
    {
        server.Folders.LinkInLibrary(libraryName, server.Folders.AddDownload(downloadName, megabytes));
        return InLibrary(libraryName);
    }

    private LibraryItem AddMovie(params string[] paths)
    {
        var item = new LibraryItem(Guid.NewGuid(), "Vasrét", FakeServices.ImdbId(MovieId), $"{MovieId}", paths);
        server.Services.Items.Add(item);
        return item;
    }

    private void AddTorrent(string hash, params string[] files)
    {
        var torrent = new FakeTorrent(hash, server.Folders.Downloads) { State = "stalledUP" };
        torrent.Files.AddRange(files.Select(name => (name, 0L, 1.0)));
        server.Services.Torrents.Add(torrent);
    }

    private void AddSeriesFile(string name)
    {
        var path = Path.Combine(server.Folders.Series, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
    }

    private string InLibrary(string name) => Path.Combine(server.Folders.Library, name);

    private string Download(string name) => Path.Combine(server.Folders.Downloads, name);
}
