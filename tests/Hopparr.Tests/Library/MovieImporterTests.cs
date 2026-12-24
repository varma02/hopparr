using Hopparr.Server.Downloads;
using Hopparr.Server.Library;
using Xunit;

namespace Hopparr.Tests.Library;

public sealed class MovieImporterTests : IDisposable
{
    private const string Name = "Szerelem első vérig (1985) [imdbid-tt0090111]";

    private static readonly LibraryMovie Movie = new("Szerelem első vérig", 1985, "tt0090111", 42);

    private readonly TempFolders folders = new();
    private readonly MovieImporter importer;

    public MovieImporterTests() => importer = new MovieImporter(new LibraryFolder(folders.Library));

    public void Dispose() => folders.Dispose();

    [Fact]
    public void Links_the_movie_and_its_subtitles_to_the_download_and_can_be_repeated()
    {
        var video = folders.AddDownload("Film/film.MKV", 100);
        var subtitle = folders.AddDownload("Film/film.hu.srt");

        var imported = Import("Film");

        Assert.Equal(Path.Combine(folders.Library, Name, Name + ".mkv"), imported.VideoPath);
        Assert.Equal(video, new FileInfo(imported.VideoPath).LinkTarget);
        Assert.Equal(subtitle, new FileInfo(Assert.Single(imported.SubtitlePaths)).LinkTarget);

        Assert.Equal(imported.VideoPath, Import("Film").VideoPath);
        Assert.Equal([$"{Name}/{Name}.hu.srt", $"{Name}/{Name}.mkv"], folders.LibraryFiles());
    }

    [Theory]
    [InlineData("Amélie: a/b", 2001, "tt0211915", "Amélie ab (2001) [imdbid-tt0211915]")]
    [InlineData("../../etc/passwd", 2000, null, "....etcpasswd (2000) [tmdbid-42]")]
    [InlineData("???", 2000, null, "(2000) [tmdbid-42]")]
    [InlineData("Face / Off", 1997, "tt0119094", "Face Off (1997) [imdbid-tt0119094]")]
    public void Names_are_legal_and_prefer_the_IMDb_id(string title, int year, string? imdbId, string expected) =>
        Assert.Equal(expected, MovieImporter.BaseName(new LibraryMovie(title, year, imdbId, 42)));

    [Fact]
    public void Every_further_video_becomes_a_version_with_its_own_subtitles()
    {
        folders.AddToLibrary($"{Name}/{Name}.mkv", 90);
        var first = folders.AddDownload("First/film.mp4", 100);
        folders.AddDownload("First/film.hu.srt");
        folders.AddDownload("Second/film.mkv", 100);
        folders.AddDownload("Third/film.mkv", 100);

        Assert.Equal(InLibrary($"{Name}/{Name} - BluRay-1080p.mp4"), Import("First", "BluRay-1080p").VideoPath);
        Assert.Equal(InLibrary($"{Name}/{Name} - BluRay-1080p 2.mkv"), Import("Second", "BluRay-1080p").VideoPath);
        Assert.Equal(InLibrary($"{Name}/{Name} - WebDl-720p.mkv"), Import("Third", "WebDl-720p").VideoPath);

        folders.AddDownload("First/film.en.srt"); // Again, with a subtitle that was not complete before.
        Import("First", "WebDl-720p");
        Assert.Equal(first, new FileInfo(InLibrary($"{Name}/{Name} - BluRay-1080p.mp4")).LinkTarget);
        Assert.Equal(
            [
                $"{Name}/{Name} - BluRay-1080p 2.mkv", $"{Name}/{Name} - BluRay-1080p.en.srt", $"{Name}/{Name} - BluRay-1080p.hu.srt",
                $"{Name}/{Name} - BluRay-1080p.mp4", $"{Name}/{Name} - WebDl-720p.mkv", $"{Name}/{Name}.mkv",
            ],
            folders.LibraryFiles());
    }

    [Theory]
    [InlineData("Szerelem (1985)", "Szerelem (1985).mkv", true)]
    [InlineData("Szerelem (1985)", "Szerelem (1985) - 720p.mkv", true)]
    [InlineData("Dráma/Szerelem (1985)", "szerelem (1985) [BluRay].mkv", true)]
    [InlineData("Szerelem (1985)", "Szerelem.1985.720p.mkv", false)] // Jellyfin would not group these.
    [InlineData("Szerelem (1985)", "Szerelem (1985) 720p.mkv", false)]
    [InlineData("Dráma", "Szerelem (1985).mkv", false)]
    [InlineData("", "Szerelem (1985).mkv", false)]
    [InlineData("Linked", "Linked.mkv", false)]
    public void A_new_version_joins_the_folder_that_the_movie_has(string folder, string file, bool joins)
    {
        folders.AddDownload("Own/Linked.mkv", 90);
        folders.LinkInLibrary("Linked", Download("Own"));
        var known = InLibrary(Path.Combine(folder, file));
        if (folder != "Linked") folders.AddToLibrary(Path.Combine(folder, file), 90);
        folders.AddDownload("film.mkv", 100);

        var imported = Import("film.mkv", "BluRay-1080p", known);

        Assert.Equal(InLibrary(joins ? $"{folder}/{Path.GetFileName(folder)} - BluRay-1080p.mkv" : $"{Name}/{Name}.mkv"), imported.VideoPath);
        // Also when Jellyfin has not noticed it yet.
        Assert.Equal(imported.VideoPath, Import("film.mkv", "x", known).VideoPath);
        Assert.Equal(imported.VideoPath, Import("film.mkv", "x", imported.VideoPath, known).VideoPath);
    }

    [Fact]
    public void A_link_that_someone_made_by_hand_is_not_doubled()
    {
        folders.AddDownload("film.mkv", 100);
        folders.LinkInLibrary("Filmek/kedvenc.mkv", "../../downloads/film.mkv");

        Assert.Equal(InLibrary("Filmek/kedvenc.mkv"), Import("film.mkv", "x", InLibrary("Filmek/kedvenc.mkv")).VideoPath);
        Assert.Equal(["Filmek/kedvenc.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void Import_replaces_broken_links_and_keeps_other_files()
    {
        var video = folders.AddDownload("Film/film.mkv", 100);
        folders.AddDownload("Film/film.hu.srt");
        folders.LinkInLibrary($"{Name}/{Name}.mkv", Download("gone.mkv"));
        folders.LinkInLibrary($"{Name}/{Name}.en.srt", Download("gone.srt"));
        folders.LinkInLibrary($"{Name}/old name.avi", Download("gone.avi"));
        var ownSubtitle = folders.AddToLibrary($"{Name}/{Name}.hu.srt");

        var imported = Import("Film");

        Assert.Equal(video, new FileInfo(imported.VideoPath).LinkTarget);
        Assert.Null(new FileInfo(ownSubtitle).LinkTarget);
        Assert.Equal([$"{Name}/{Name}.hu.srt", $"{Name}/{Name}.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void A_linked_movie_folder_is_refused_because_its_files_are_the_download()
    {
        folders.AddDownload("film.mkv", 100);
        var old = folders.AddDownload("Old/old.mkv", 90);
        folders.LinkInLibrary(Name, Download("Old"));

        Assert.Equal(ImportFailure.LinkedFolder, Assert.Throws<ImportException>(() => Import("film.mkv")).Reason);
        Assert.Equal([old], Directory.EnumerateFiles(Download("Old")));
    }

    [Fact]
    public void A_video_that_is_not_there_is_a_wrong_mount()
    {
        var content = new TorrentContent(new TorrentFile("film.mkv", Download("film.mkv"), 100_000_000, 1, FilePriority.Normal), []);
        Assert.Equal(ImportFailure.ContentMissing, Assert.Throws<ImportException>(() => importer.Import(content, Movie, "x", [])).Reason);

        File.CreateSymbolicLink(Download("film.mkv"), folders.AddToLibrary("private.mkv", 100)); // From the torrent.
        Assert.Equal(ImportFailure.ContentMissing, Assert.Throws<ImportException>(() => importer.Import(content, Movie, "x", [])).Reason);
        Assert.Equal(["private.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void A_failure_part_way_leaves_nothing_behind()
    {
        folders.AddDownload("Film/film.mkv", 100);
        folders.AddDownload("Film/film.en.srt");
        folders.AddDownload("Film/film.hu.forced.srt"); // Its library name is just too long, after the first link succeeded.
        var title = new string('x', 255 - "(1985) [tmdbid-42].en.srt.hopparr".Length - 1);

        var error = Assert.Throws<ImportException>(() => importer.Import(folders.ReadTorrent("Film"), new LibraryMovie(title, 1985, null, 42), "x", []));

        Assert.Equal(ImportFailure.FileSystem, error.Reason);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folders.Library));
    }

    [Fact]
    public void Startup_check_reports_each_problem_and_cleans_up()
    {
        var download = folders.AddDownload("film.mkv");

        Assert.Equal(LibraryCheckStatus.Ok, LibraryCheck.Run(folders.Downloads, folders.Library).Status);
        Assert.Equal(LibraryCheckStatus.Missing, LibraryCheck.Run(folders.Downloads, folders.Library + "/gone").Status);
        Assert.Equal(LibraryCheckStatus.CannotLink, LibraryCheck.Run(folders.Downloads, "/sys").Status);
        Assert.True(File.Exists(download));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folders.Library));
    }

    private ImportedMovie Import(string download, string label = "Version", params string[] knownVideos) =>
        importer.Import(folders.ReadTorrent(download), Movie, label, knownVideos);

    private string InLibrary(string name) => Path.Combine(folders.Library, name);

    private string Download(string name) => Path.Combine(folders.Downloads, name);
}
