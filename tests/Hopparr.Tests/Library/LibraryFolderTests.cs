using Hopparr.Server.Library;
using Xunit;

namespace Hopparr.Tests.Library;

public sealed class LibraryFolderTests : IDisposable
{
    private readonly TempFolders folders = new();
    private readonly LibraryFolder library;

    public LibraryFolderTests() => library = new LibraryFolder(folders.Library);

    public void Dispose() => folders.Dispose();

    [Fact]
    public void Tells_what_a_path_is()
    {
        folders.LinkInLibrary("Link/film.mkv", folders.AddDownload("film.mkv"));
        folders.LinkInLibrary("Relative/film.mkv", "../../downloads/film.mkv");
        folders.LinkInLibrary("Broken/film.mkv", Download("gone.mkv"));
        folders.AddToLibrary("Real/film.mkv");
        folders.AddDownload("Folder/film.mkv");
        folders.LinkInLibrary("Linked", Download("Folder"));
        folders.LinkInLibrary("Disc/Film", Download("Folder"));
        folders.AddToLibrary("Library outside/film.mkv");

        Assert.Equal(LibraryFileKind.Link, Kind("Link/film.mkv"));
        Assert.Equal(LibraryFileKind.Link, Kind("Relative/film.mkv"));
        Assert.Equal(LibraryFileKind.BrokenLink, Kind("Broken/film.mkv"));
        Assert.Equal(LibraryFileKind.RealFile, Kind("Real/film.mkv"));
        Assert.Equal(LibraryFileKind.Missing, Kind("Real/other.mkv"));
        Assert.Equal(LibraryFileKind.Folder, Kind("Real"));
        Assert.Equal(LibraryFileKind.Folder, Kind("Disc/Film"));
        Assert.Equal(LibraryFileKind.InLinkedFolder, Kind("Linked/film.mkv"));
        Assert.Equal(LibraryFileKind.OutsideLibrary, Kind("../downloads/film.mkv"));
        Assert.Equal(LibraryFileKind.OutsideLibrary, Kind("Link/../../downloads/film.mkv"));
        Assert.Equal(LibraryFileKind.OutsideLibrary, library.KindOf(Download("film.mkv")));
        Assert.Equal(LibraryFileKind.OutsideLibrary, library.KindOf(folders.Library + " outside/film.mkv"));
        Assert.Equal(LibraryFileKind.OutsideLibrary, library.KindOf(folders.Library));
        Assert.Equal(LibraryFileKind.OutsideLibrary, library.KindOf("http://stream.example/film.mkv"));
    }

    [Fact]
    public void Nothing_is_deleted_when_one_path_is_not_a_file_of_the_library()
    {
        var download = folders.AddDownload("Folder/film.mkv");
        folders.AddToLibrary("Real/film.mkv");
        folders.LinkInLibrary("Linked", Download("Folder"));

        foreach (var path in new[] { "../downloads/Folder/film.mkv", "Real/../../downloads/Folder/film.mkv", "Linked/film.mkv", "Real", "" })
            Assert.Throws<ArgumentException>(() => library.Delete([InLibrary("Real/film.mkv"), InLibrary(path)]));

        Assert.True(File.Exists(download));
        Assert.True(File.Exists(InLibrary("Real/film.mkv")));
    }

    [Fact]
    public void Deleting_a_link_keeps_its_target_and_removes_only_an_empty_folder()
    {
        var download = folders.AddDownload("Folder/film.mkv");
        folders.LinkInLibrary("Film/film.mkv", download);
        folders.LinkInLibrary("Broken/film.mkv", Download("gone.mkv"));
        folders.LinkInLibrary("Linked", Download("Folder"));
        folders.LinkInLibrary("With picture/film.mkv", download);
        folders.AddToLibrary("With picture/poster.jpg");
        folders.AddToLibrary("With picture/Extras/trailer.mkv");
        folders.LinkInLibrary("film without folder.mkv", download);

        var left = library.Delete(
            [.. new[] { "Film/film.mkv", "Broken/film.mkv", "Linked", "With picture/film.mkv", "film without folder.mkv" }.Select(InLibrary)]);

        Assert.True(File.Exists(download));
        Assert.Equal([InLibrary("With picture/Extras"), InLibrary("With picture/poster.jpg")], left.Order(StringComparer.Ordinal));
        Assert.Equal([InLibrary("With picture")], Directory.EnumerateFileSystemEntries(folders.Library));
    }

    [Fact]
    public void The_last_movie_does_not_take_the_library_with_it()
    {
        folders.AddToLibrary("film.mkv");

        Assert.Empty(library.Delete([InLibrary("film.mkv")]));

        Assert.True(Directory.Exists(folders.Library));
    }

    [Fact]
    public void Subtitles_belong_to_the_video_with_the_longest_matching_name()
    {
        foreach (var name in new[] { "film.mkv", "film.hu.srt", "film.srt", "film.extended.mkv", "film.extended.hu.srt", "film 2.srt", "film.nfo" })
            folders.AddToLibrary($"Film/{name}");

        Assert.Equal(["film.hu.srt", "film.mkv", "film.srt"], WithSubtitles("Film/film.mkv"));
        Assert.Equal(["film.extended.hu.srt", "film.extended.mkv"], WithSubtitles("Film/film.extended.mkv"));
    }

    [Fact]
    public void Finds_the_links_to_the_files_and_folders_of_a_torrent()
    {
        var video = folders.AddDownload("Film/film.mkv");
        folders.LinkInLibrary("Film/film.mkv", video);
        folders.LinkInLibrary("linked folder", Download("Film") + "/");
        folders.LinkInLibrary("by hand/film.mkv", "../../downloads/Film/film.mkv");
        folders.LinkInLibrary("another/film.mkv", Download("Film 2/film.mkv"));
        folders.LinkInLibrary("same folder/other.mkv", Download("Film/other.mkv"));
        folders.AddToLibrary("real/film.mkv");

        Assert.Equal(
            [InLibrary("Film/film.mkv"), InLibrary("by hand/film.mkv"), InLibrary("linked folder")],
            library.LinksTo(new HashSet<string> { video, Download("Film") }).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task What_was_moved_there_and_back_and_is_gone_now_is_not_searched_forever()
    {
        folders.AddToLibrary("A/film.mkv");
        foreach (var (from, to) in new[] { ("A", "B"), ("B", "A") })
        {
            library.Apply(new FolderPlan(
                InLibrary(to), [InLibrary(from)], new Dictionary<string, string> { [InLibrary($"{from}/film.mkv")] = InLibrary($"{to}/film.mkv") }, []));
        }
        Assert.Equal((InLibrary("A"), InLibrary("A/film.mkv")), (library.Current(InLibrary("B")), library.Current(InLibrary("B/film.mkv"))));

        Directory.Delete(InLibrary("A"), recursive: true);

        var search = Task.Run(() => new[] { "A", "B", "A/film.mkv", "B/film.mkv" }.Select(p => library.Current(InLibrary(p))).ToList());
        Assert.Equal([InLibrary("A"), InLibrary("A"), InLibrary("A/film.mkv"), InLibrary("A/film.mkv")], await search.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void What_was_moved_before_a_failure_is_known()
    {
        var (first, second) = (folders.AddToLibrary("A/film.mkv"), folders.AddToLibrary("B/film.mkv"));
        folders.AddToLibrary("B/other.mkv");
        var plan = new FolderPlan(
            InLibrary("Film"), [InLibrary("A"), InLibrary("B")],
            new Dictionary<string, string> { [first] = InLibrary("Film/1.mkv"), [InLibrary("B/gone.mkv")] = InLibrary("Film/2.mkv"), [second] = InLibrary("Film/3.mkv") }, []);

        Assert.ThrowsAny<IOException>(() => library.Apply(plan));

        Assert.Equal((InLibrary("Film/1.mkv"), InLibrary("Film"), second), (library.Current(first), library.Current(InLibrary("A")), library.Current(second)));
    }

    private LibraryFileKind Kind(string name) => library.KindOf(InLibrary(name));

    private IEnumerable<string?> WithSubtitles(string video) =>
        library.WithSubtitles(InLibrary(video)).Select(Path.GetFileName).Order(StringComparer.Ordinal);

    private string InLibrary(string name) => Path.Combine(folders.Library, name);

    private string Download(string name) => Path.Combine(folders.Downloads, name);
}
