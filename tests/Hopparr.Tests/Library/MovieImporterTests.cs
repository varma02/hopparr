using Hopparr.Server.Downloads;
using Hopparr.Server.Library;
using Xunit;

namespace Hopparr.Tests.Library;

public sealed class MovieImporterTests : IDisposable
{
    private const string Name = "Szerelem első vérig (1985) [imdbid-tt0090111]";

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
        Assert.Equal(expected, MovieImporter.FolderName(new LibraryMovie(title, year, imdbId, 42)));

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

    [Fact]
    public void The_first_video_has_its_quality_in_its_name_too()
    {
        folders.AddDownload("film.mkv", 100);
        folders.AddDownload("other.mkv", 100);
        folders.AddDownload("third.mkv", 100);

        Assert.Equal(InLibrary($"{Name}/{Name} - BluRay-1080p.mkv"), Import("film.mkv", "BluRay-1080p").VideoPath);
        Assert.Equal(InLibrary($"{Name}/{Name}.mkv"), Import("other.mkv").VideoPath);
        Assert.Equal(InLibrary($"{Name}/{Name} - 2.mkv"), Import("third.mkv").VideoPath);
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

    [Theory]
    [InlineData("Dráma/")]
    [InlineData("")]
    public void Broken_links_in_a_folder_that_is_not_only_this_movies_stay(string folder)
    {
        folders.AddDownload("Film/film.mkv", 100);
        folders.AddDownload("Film/film.hu.srt");
        folders.LinkInLibrary($"{folder}Film.mkv", Download("Film/film.mkv"));
        folders.LinkInLibrary($"{folder}Más.mkv", Download("gone.mkv"));
        folders.LinkInLibrary($"{folder}Más.hu.srt", Download("gone.srt"));

        Import("Film", null, InLibrary($"{folder}Film.mkv"));

        Assert.Equal([$"{folder}Film.hu.srt", $"{folder}Film.mkv", $"{folder}Más.hu.srt", $"{folder}Más.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void Broken_links_stay_when_another_movie_is_in_the_folder_of_this_one()
    {
        folders.AddDownload("film.mkv", 100);
        folders.LinkInLibrary($"{Name}/Más.mkv", Download("gone.mkv"));

        importer.Import(folders.ReadTorrent("film.mkv"), InLibrary(Name), null, [], isShared: true);

        Assert.Equal([$"{Name}/Más.mkv", $"{Name}/{Name}.mkv"], folders.LibraryFiles().Order(StringComparer.OrdinalIgnoreCase));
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
        Assert.Equal(ImportFailure.ContentMissing, Assert.Throws<ImportException>(() => importer.Import(content, InLibrary(Name), "x", [], isShared: false)).Reason);

        File.CreateSymbolicLink(Download("film.mkv"), folders.AddToLibrary("private.mkv", 100)); // From the torrent.
        Assert.Equal(ImportFailure.ContentMissing, Assert.Throws<ImportException>(() => importer.Import(content, InLibrary(Name), "x", [], isShared: false)).Reason);
        Assert.Equal(["private.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void A_failure_part_way_leaves_nothing_behind()
    {
        folders.AddDownload("Film/film.mkv", 100);
        folders.AddDownload("Film/film.en.srt");
        folders.AddDownload("Film/film.hu.forced.srt"); // Its library name is just too long, after the first link succeeded.
        var title = new string('x', 255 - ".en.srt.hopparr".Length);

        var error = Assert.Throws<ImportException>(() => importer.Import(folders.ReadTorrent("Film"), InLibrary(title), null, [], isShared: false));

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

    private ImportedMovie Import(string download, string? label = null, params string[] knownVideos) =>
        importer.Import(folders.ReadTorrent(download), InLibrary(Name), label, knownVideos, isShared: false);

    private string InLibrary(string name) => Path.Combine(folders.Library, name);

    private string Download(string name) => Path.Combine(folders.Downloads, name);
}
