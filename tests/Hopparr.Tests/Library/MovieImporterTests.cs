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

        var imported = importer.Import(Download("Film"), Movie);

        Assert.Equal(Path.Combine(folders.Library, Name, Name + ".mkv"), imported.VideoPath);
        Assert.Equal(video, new FileInfo(imported.VideoPath).LinkTarget);
        Assert.Equal(subtitle, new FileInfo(Assert.Single(imported.SubtitlePaths)).LinkTarget);

        Assert.Equal(imported.VideoPath, importer.Import(Download("Film"), Movie).VideoPath);
        Assert.Equal([$"{Name}/{Name}.hu.srt", $"{Name}/{Name}.mkv"], folders.LibraryFiles());
    }

    [Theory]
    [InlineData("Amélie: a/b", 2001, "tt0211915", "Amélie ab (2001) [imdbid-tt0211915]")]
    [InlineData("../../etc/passwd", 2000, null, "....etcpasswd (2000) [tmdbid-42]")]
    [InlineData("???", 2000, null, "(2000) [tmdbid-42]")]
    [InlineData("Face / Off", 1997, "tt0119094", "Face Off (1997) [imdbid-tt0119094]")]
    public void Names_are_legal_and_prefer_the_IMDb_id(string title, int year, string? imdbId, string expected) =>
        Assert.Equal(expected, MovieImporter.BaseName(new LibraryMovie(title, year, imdbId, 42)));

    [Theory]
    [InlineData("old.avi")]
    [InlineData(Name + ".mkv")]
    public void Import_never_touches_another_file_of_the_movie(string existing)
    {
        var video = folders.AddDownload("film.mkv", 100);
        folders.AddToLibrary($"{Name}/{existing}", 90);

        var error = Assert.Throws<ImportException>(() => importer.Import(video, Movie));

        Assert.Equal(ImportFailure.AlreadyInLibrary, error.Reason);
        Assert.Equal([$"{Name}/{existing}"], folders.LibraryFiles());
    }

    [Fact]
    public void Import_replaces_broken_links()
    {
        var video = folders.AddDownload("film.mkv", 100);
        folders.LinkInLibrary($"{Name}/{Name}.mkv", Download("gone.mkv"));
        folders.LinkInLibrary($"{Name}/{Name}.hu.srt", Download("gone.srt"));
        folders.LinkInLibrary($"{Name}/old name.avi", Download("gone.avi"));

        var imported = importer.Import(video, Movie);

        Assert.Equal(video, new FileInfo(imported.VideoPath).LinkTarget);
        Assert.Equal([$"{Name}/{Name}.mkv"], folders.LibraryFiles());
    }

    [Theory]
    [InlineData(Name, true)]
    [InlineData(Name, false)]
    [InlineData("Old folder", true)]
    [InlineData("Old folder", false)]
    public void Replace_deletes_only_the_library_entries_of_the_old_movie(string oldFolder, bool isLink)
    {
        var video = folders.AddDownload("film.mkv", 100);
        var oldDownloads = new[] { folders.AddDownload("Old/old.mkv", 90), folders.AddDownload("Old/old.hu.srt") };
        if (isLink)
        {
            folders.LinkInLibrary($"{oldFolder}/{Name}.mkv", oldDownloads[0]);
            folders.LinkInLibrary($"{oldFolder}/{Name}.hu.srt", oldDownloads[1]);
        }
        else
        {
            folders.AddToLibrary($"{oldFolder}/{Name}.mkv", 90);
            folders.AddToLibrary($"{oldFolder}/{Name}.hu.srt");
        }
        folders.AddToLibrary($"{oldFolder}/poster.jpg");

        var imported = importer.Replace(video, Movie, Path.Combine(folders.Library, oldFolder, Name + ".mkv"));

        Assert.Equal(video, new FileInfo(imported.VideoPath).LinkTarget);
        Assert.Equal(new[] { $"{Name}/{Name}.mkv", $"{oldFolder}/poster.jpg" }.Order(StringComparer.Ordinal), folders.LibraryFiles());
        Assert.All(oldDownloads, f => Assert.True(File.Exists(f)));
        Assert.Equal(90_000_000, new FileInfo(oldDownloads[0]).Length);
    }

    [Fact]
    public void A_linked_movie_folder_is_refused_because_its_files_are_the_download()
    {
        var video = folders.AddDownload("film.mkv", 100);
        var old = folders.AddDownload("Old/old.mkv", 90);
        folders.LinkInLibrary("Old folder", Download("Old"));
        folders.LinkInLibrary(Name, Download("Old"));

        var replace = Assert.Throws<ImportException>(() => importer.Replace(video, Movie with { TmdbId = 1, ImdbId = null }, Path.Combine(folders.Library, "Old folder/old.mkv")));
        var import = Assert.Throws<ImportException>(() => importer.Import(video, Movie));

        Assert.Equal(ImportFailure.LinkedFolder, replace.Reason);
        Assert.Equal(ImportFailure.LinkedFolder, import.Reason);
        Assert.Equal([old], Directory.EnumerateFiles(Download("Old")));
    }

    [Fact]
    public void Replace_removes_the_old_folder_when_nothing_is_left_in_it()
    {
        var video = folders.AddDownload("film.mkv", 100);
        folders.LinkInLibrary("Old folder/old.mkv", folders.AddDownload("old.mkv", 90));

        importer.Replace(video, Movie, Path.Combine(folders.Library, "Old folder/old.mkv"));

        Assert.Equal([Path.Combine(folders.Library, Name)], Directory.EnumerateFileSystemEntries(folders.Library));
    }

    [Fact]
    public void Replace_keeps_the_other_versions_of_the_movie()
    {
        var video = folders.AddDownload("film.mkv", 100);
        folders.AddToLibrary($"{Name}/{Name} - 720p.mkv", 90);
        folders.AddToLibrary($"{Name}/{Name} - 1080p.mkv", 90);

        importer.Replace(video, Movie, Path.Combine(folders.Library, $"{Name}/{Name} - 720p.mkv"));

        Assert.Equal([$"{Name}/{Name} - 1080p.mkv", $"{Name}/{Name}.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void Replacing_a_movie_with_itself_keeps_it()
    {
        var download = folders.AddDownload("film.mkv", 100);
        var video = importer.Import(download, Movie).VideoPath;

        importer.Replace(download, Movie, video.Replace("/library/", "/library//"));

        Assert.Equal(download, new FileInfo(video).LinkTarget);
    }

    [Fact]
    public void Replace_refuses_to_delete_outside_the_library()
    {
        var download = folders.AddDownload("film.mkv", 100);

        Assert.Throws<ArgumentException>(() => importer.Replace(download, Movie, download));
        Assert.True(File.Exists(download));
    }

    [Fact]
    public void A_failure_part_way_leaves_nothing_behind()
    {
        folders.AddDownload("Film/film.mkv", 100);
        folders.AddDownload("Film/film.en.srt");
        folders.AddDownload("Film/film.hu.forced.srt"); // Its library name is just too long, after the first link succeeded.
        var title = new string('x', 255 - "(1985) [tmdbid-42].en.srt.hopparr".Length - 1);

        var error = Assert.Throws<ImportException>(() => importer.Import(Download("Film"), new LibraryMovie(title, 1985, null, 42)));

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

    private string Download(string name) => Path.Combine(folders.Downloads, name);
}
