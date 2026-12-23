using Hopparr.Server.Api;
using Hopparr.Server.Library;
using Hopparr.Server.Shows;
using Xunit;

namespace Hopparr.Tests.Library;

public sealed class SeriesLibraryTests : IAsyncLifetime
{
    private const string Folder = "The Show (2020) [imdbid-tt0000200]";

    private static readonly Series Show = new(42, "tt0000200", "A sorozat", "The Show", "The Show", "en", 2020, null);

    private readonly TestServer server = new();

    private SeriesLibrary Library => server.Get<SeriesLibrary>();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await server.DisposeAsync();

    [Fact]
    public async Task Lists_series_and_their_episodes_by_season()
    {
        var link = Link("Season 01/The Show S01E01.mkv", "Pack/s01e01.mkv");
        Link("Season 02/The Show S02E01-E02.mkv", "Pack/s02e01-e02.mkv");
        server.Services.ScanSeries();
        var special = new EpisodeItem(Guid.NewGuid(), 0, 1, null, "Behind the scenes", InLibrary("Specials/x.mkv"));
        var unknown = new EpisodeItem(Guid.NewGuid(), null, null, null, "y", InLibrary("y.mkv"));
        var item = server.Services.Series[0] = server.Services.Series[0] with { Tvdb = "42", Episodes = [.. server.Services.Series[0].Episodes, special, unknown] };
        server.Services.Series.Add(new SeriesItem(Guid.NewGuid(), "Other", "", "", InLibrary("../Other")));

        var page = await Library.GetPageAsync("s&h", LibrarySort.Added, 50, default);
        Assert.Contains("&sortBy=DateCreated,SortName&sortOrder=Descending,Ascending&searchTerm=s%26h&startIndex=50&limit=50", server.Services.LastItemsQuery);
        Assert.Equal([new LibrarySeriesView(item.Id, Folder, 2020, "tt0000200", 42, 2, 4, 20_000_000_000), new(page.Series[1].ItemId, "Other", 2020, null, null, 0, 0, 0)], page.Series);
        Assert.Equal(item.Id, Assert.Single((await Library.GetPageAsync("tt0000200", LibrarySort.Title, 0, default)).Series).ItemId);

        var seasons = await Library.GetSeasonsAsync(item.Id, default);
        Assert.Equal(
            ["0: 1 Behind the scenes,  ", "1: 1 ", "2: 1+2 "],
            seasons.Select(s => $"{s.Number}: {string.Join(", ", s.Episodes.Select(e => $"{string.Join('+', e.Numbers)} {e.Title}"))}"));
        var file = seasons[1].Episodes[0].File;
        Assert.Equal((link, LibraryFileKind.Link, 720), (file.Path, file.Kind, file.Resolution));
        Assert.Equal(["hu", "tlh"], file.AudioLanguages);

        Assert.Equal(ErrorCode.SeriesNotFound, await FailsAsync(() => Library.GetSeasonsAsync(Guid.NewGuid(), default)));
    }

    [Fact]
    public async Task Only_episodes_with_a_file_count()
    {
        Assert.Empty(await Library.GetEpisodesAsync(Show, default));

        Link("Season 01/The Show S01E01.mkv", "Pack/s01e01.mkv");
        Link("Season 01/The Show S01E02-E03.mkv", "Pack/s01e02-e03.mkv");
        var broken = Link("Season 01/The Show S01E04.mkv", "Pack/s01e04.mkv");
        var deleted = Link("Season 01/The Show S01E05.mkv", "Pack/s01e05.mkv");
        server.Services.ScanSeries();
        File.Delete(Path.Combine(server.Folders.Downloads, "Pack/s01e04.mkv"));
        File.Delete(deleted);

        Assert.Empty(await Library.GetEpisodesAsync(Show, default)); // Jellyfin was asked a moment ago.
        server.Clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal([(1, "1"), (1, "2,3")], (await Library.GetEpisodesAsync(Show, default)).Select(e => (e.Season, string.Join(',', e.Numbers))));
        Assert.Equal([InLibrary("")], await Library.GetFoldersAsync(Show, default));

        // By its TVDB ID, too, but not because both have no IMDb ID.
        server.Services.Series[0] = server.Services.Series[0] with { Imdb = null, Tvdb = "42" };
        server.Clock.Advance(TimeSpan.FromSeconds(6));
        Assert.NotEmpty(await Library.GetEpisodesAsync(Show, default));
        Assert.Empty(await Library.GetEpisodesAsync(Show with { TvdbId = 43, ImdbId = null }, default));
    }

    [Fact]
    public async Task A_season_goes_with_its_torrent_only_when_the_admin_accepts_what_else_is_in_it()
    {
        var first = Link("Season 01/The Show S01E01.mkv", "Pack/s01e01.mkv");
        var subtitle = Link("Season 01/The Show S01E01.hu.srt", "Pack/s01e01.srt");
        var second = Link("Season 01/The Show S01E02.mkv", "Pack/s01e02.mkv");
        var third = Link("Season 01/The Show S01E03.mkv", "Single/s01e03.mkv");
        var next = Link("Season 02/The Show S02E01.mkv", "Pack/s02e01.mkv");
        server.Folders.LinkInLibrary("Film/film.mkv", server.Folders.AddDownload("Pack/film.mkv"));
        var movie = Path.Combine(server.Folders.Library, "Film/film.mkv");
        AddTorrent("a", "Pack/s01e01.mkv", "Pack/s01e01.srt", "Pack/s01e02.mkv", "Pack/s02e01.mkv", "Pack/film.mkv");
        AddTorrent("b", "Single/s01e03.mkv");
        AddTorrent("c", "Other/x.mkv");
        server.Services.ScanSeries();
        var item = server.Services.Series[0];
        var season = item.Episodes.Where(e => e.Season == 1).Select(e => e.Id).ToList();

        var preview = await Library.PreviewDeletionAsync(item.Id, new EpisodeFiles(season), default);

        Assert.Null(preview.LinkTarget);
        Assert.Equal([subtitle, first, second, third], preview.Files.Order(StringComparer.Ordinal));
        Assert.Equal(["a", "b"], preview.Torrents.Select(t => t.Hash));
        Assert.Equal([movie, next], preview.OtherLinks);

        foreach (var wrong in new DeleteEpisodeFiles[]
        {
            new(season, preview.Files, ["a", "b"], [movie]), new(season, preview.Files, ["a", "b"], []), new(season, preview.Files, ["a"], preview.OtherLinks),
            new(season, [first], [], []),
        })
        {
            Assert.Equal(ErrorCode.LibraryChanged, await FailsAsync(() => Library.DeleteAsync(item.Id, wrong, default)));
        }
        Assert.Equal((3, 5), (server.Services.Torrents.Count, SeriesFiles().Length));

        var result = await Library.DeleteAsync(item.Id, new DeleteEpisodeFiles(season, preview.Files, ["a", "b"], preview.OtherLinks), default);

        Assert.Equal(6, result.Deleted.Count);
        Assert.Equal("c", Assert.Single(server.Services.Torrents).Hash);
        Assert.Empty(Directory.GetFileSystemEntries(server.Folders.Series)); // The folder of the series is gone, too.
        Assert.Empty(server.Folders.LibraryFiles());
        Assert.Equal(["/Items/movies/Refresh", "/Items/series/Refresh"], server.Services.Scans);
    }

    [Fact]
    public async Task Episodes_are_deleted_without_their_torrent()
    {
        var first = Link("Season 01/The Show S01E01.mkv", "Pack/s01e01.mkv");
        var second = Link("Season 01/The Show S01E02.mkv", "Pack/s01e02.mkv");
        AddTorrent("a", "Pack/s01e01.mkv", "Pack/s01e02.mkv");
        server.Services.ScanSeries();
        var item = server.Services.Series[0];

        var result = await Library.DeleteAsync(item.Id, new DeleteEpisodeFiles([item.Episodes[0].Id], [first], [], []), default);

        Assert.Equal([first], result.Deleted);
        Assert.Equal([second], result.LeftBehind);
        Assert.Single(server.Services.Torrents);
        Assert.Equal(ErrorCode.LibraryFileUntouchable, await FailsAsync(() => PreviewAsync(item.Episodes[0].Id)));
        Assert.Equal(ErrorCode.SeriesNotFound, await FailsAsync(() => PreviewAsync(Guid.NewGuid())));
        Assert.Equal(ErrorCode.InvalidInput, await FailsAsync(() => PreviewAsync()));

        Task<DeletionPreview> PreviewAsync(params Guid[] files) => Library.PreviewDeletionAsync(item.Id, new EpisodeFiles(files), default);
    }

    [Fact]
    public async Task A_movies_torrent_is_not_deleted_without_a_word_about_its_episodes()
    {
        server.Folders.LinkInLibrary("Film/film.mkv", server.Folders.AddDownload("Pack/film.mkv"));
        var episode = Link("Season 01/The Show S01E01.mkv", "Pack/s01e01.mkv");
        AddTorrent("a", "Pack/film.mkv", "Pack/s01e01.mkv");
        var movie = new LibraryItem(Guid.NewGuid(), "Film", "tt0000100", "100", Path.Combine(server.Folders.Library, "Film/film.mkv"));
        server.Services.Items.Add(movie);

        var movies = server.Get<LibraryService>();
        Assert.Equal([episode], (await movies.PreviewDeletionAsync(movie.Id, movie.Id, default)).OtherLinks);

        Directory.Delete(server.Folders.Series, recursive: true); // Not used yet.
        Assert.Empty((await movies.PreviewDeletionAsync(movie.Id, movie.Id, default)).OtherLinks);
    }

    private static async Task<ErrorCode> FailsAsync(Func<Task> action) => (await Assert.ThrowsAsync<ApiException>(action)).Code;

    private string Link(string libraryName, string downloadName)
    {
        var target = server.Folders.AddDownload(downloadName);
        Directory.CreateDirectory(Path.GetDirectoryName(InLibrary(libraryName))!);
        File.CreateSymbolicLink(InLibrary(libraryName), target);
        return InLibrary(libraryName);
    }

    private void AddTorrent(string hash, params string[] files)
    {
        var torrent = new FakeTorrent(hash, server.Folders.Downloads) { State = "stalledUP" };
        torrent.Files.AddRange(files.Select(name => (name, 0L, 1.0)));
        server.Services.Torrents.Add(torrent);
    }

    private string[] SeriesFiles() => Directory.GetFiles(server.Folders.Series, "*", SearchOption.AllDirectories);

    private string InLibrary(string name) => Path.Combine(server.Folders.Series, Folder, name);
}
