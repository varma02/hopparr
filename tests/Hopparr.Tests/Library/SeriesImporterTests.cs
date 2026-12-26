using Hopparr.Server.Library;
using Hopparr.Server.Shows;
using Xunit;

namespace Hopparr.Tests.Library;

public sealed class SeriesImporterTests : IDisposable
{
    private const string Folder = "The Show (2021) [imdbid-tt1234567]";
    private const string First = $"{Folder}/Season 01/The Show S01E01";

    private static readonly Series Show = new(42, "tt1234567", "A sorozat", "The Show", "The Show", "en", 2021, null);

    private readonly TempFolders folders = new();
    private readonly SeriesImporter importer;

    public SeriesImporterTests() => importer = new SeriesImporter(new LibraryFolder(folders.Series, foldersPerItem: 2));

    public void Dispose() => folders.Dispose();

    [Fact]
    public void Links_an_episode_and_its_subtitles_and_can_be_repeated()
    {
        var video = folders.AddDownload("Pack/show.s01e01.MKV");
        folders.AddDownload("Pack/show.s01e01.hun.srt");

        var imported = Import("Pack");

        Assert.Equal(new ImportedEpisode(InLibrary($"{First}.mkv"), IsSkipped: false), imported);
        Assert.Equal(video, Target($"{First}.mkv"));
        Assert.Equal([$"{First}.hu.srt", $"{First}.mkv"], LibraryFiles());

        folders.AddDownload("Pack/show.s01e01.eng.srt"); // Was not complete before.
        Assert.Equal(imported, Import("Pack"));
        Assert.Equal([$"{First}.en.srt", $"{First}.hu.srt", $"{First}.mkv"], LibraryFiles());
    }

    [Fact]
    public void Names_come_from_what_is_known()
    {
        folders.AddDownload("show.s10e01-e02.mkv");

        Assert.Equal(InLibrary("Mi - ez (2021) [tvdbid-42]/Season 10/Mi - ez S10E01-E02.mkv"),
            Import("show.s10e01-e02.mkv", Show with { ImdbId = null, EnglishTitle = "Mi - ez?" }).VideoPath);
        Assert.Equal("The Show [imdbid-tt1234567]", SeriesImporter.FolderName(Show with { Year = null }));
    }

    [Fact]
    public void The_pack_takes_the_place_of_a_single_episode()
    {
        folders.AddDownload("Single/show.s01e01.mkv");
        folders.AddDownload("Single/show.s01e01.hun.srt");
        folders.AddDownload("Single/show.s01e01.eng.srt");
        Import("Single");
        var own = Add($"{First}.de.srt");
        var video = folders.AddDownload("Pack/show.s01e01.720p.mkv");
        var subtitle = folders.AddDownload("Pack/show.s01e01.720p.hun.srt");
        folders.AddDownload("Pack/show.s01e01.720p.deu.srt");

        Assert.Equal(InLibrary($"{First}.mkv"), Import("Pack").VideoPath);

        // Nothing points to the single episode any more, whose torrent will be deleted.
        Assert.Equal([$"{First}.de.srt", $"{First}.hu.srt", $"{First}.mkv"], LibraryFiles());
        Assert.Equal((video, subtitle), (Target($"{First}.mkv"), Target($"{First}.hu.srt")));
        Assert.Null(LibraryFolder.TargetOf(own));
    }

    [Fact]
    public void Another_file_type_leaves_only_the_new_link()
    {
        folders.AddDownload("show.s01e01.mp4");
        Import("show.s01e01.mp4");
        folders.AddDownload("Pack/show.s01e01.mkv");

        Import("Pack");

        Assert.Equal([$"{First}.mkv"], LibraryFiles());
    }

    [Theory]
    [InlineData("The Show/Season 1", "The Show - S01E01 - Pilot HDTV-720p.mkv")]
    [InlineData("The Show (2021)/S01", "the.show.s01e01.mkv")]
    [InlineData("Drama/The Show/1. évad", "1x01.mkv")]
    public void The_names_of_Sonarr_are_understood_and_its_link_replaced(string season, string file)
    {
        LinkInLibrary($"{season}/{file}", folders.AddDownload("old.mkv"));
        LinkInLibrary($"{season}/{Path.ChangeExtension(file, ".hu.srt")}", folders.AddDownload("old.srt"));
        LinkInLibrary($"{season}/The Show - S01E02.mkv", folders.AddDownload("old2.mkv"));
        folders.AddDownload("show.s01e01.mkv");

        var imported = Import("show.s01e01.mkv", folder: Path.GetDirectoryName(season)!);

        Assert.Equal(InLibrary($"{season}/The Show S01E01.mkv"), imported.VideoPath);
        Assert.Equal([$"{season}/The Show - S01E02.mkv", $"{season}/The Show S01E01.mkv"], LibraryFiles());
    }

    [Fact]
    public void Links_in_another_folder_that_could_not_be_merged_are_replaced()
    {
        folders.AddDownload("show.s01e01.mkv");
        Import("show.s01e01.mkv");
        LinkInLibrary("The Show/Season 01/x.s01e02.mkv", folders.AddDownload("old.mkv"));
        folders.AddDownload("show.s01e02.mkv");

        Import("show.s01e02.mkv", otherFolder: "The Show");

        Assert.Equal([$"{First}.mkv", $"{Folder}/Season 01/The Show S01E02.mkv"], LibraryFiles());
        Assert.False(Directory.Exists(InLibrary("The Show")));
    }

    [Fact]
    public void Real_files_are_never_touched()
    {
        var real = Add("The Show/Season 01/The Show - S01E01.avi");
        folders.AddDownload("show.s01e01.mkv");
        folders.AddDownload("Double/show.s01e01-e02.mkv");

        Assert.Equal(new ImportedEpisode(real, IsSkipped: true), Import("show.s01e01.mkv", folder: "The Show"));
        Assert.Equal(["The Show/Season 01/The Show - S01E01.avi"], LibraryFiles());

        // It brings an episode that is missing.
        Assert.False(Import("Double", folder: "The Show").IsSkipped);
        Assert.Equal(["The Show/Season 01/The Show - S01E01.avi", "The Show/Season 01/The Show S01E01-E02.mkv"], LibraryFiles());
    }

    [Fact]
    public void A_double_episode_and_two_single_ones_replace_each_other_without_a_gap()
    {
        foreach (var name in new[] { "show.s01e01.mkv", "show.s01e02.mkv", "Double/show.s01e01-e02.mkv" }) folders.AddDownload(name);
        const string season = $"{Folder}/Season 01";

        Import("Double");
        Import("show.s01e01.mkv");
        Assert.Equal([$"{season}/The Show S01E01-E02.mkv", $"{season}/The Show S01E01.mkv"], LibraryFiles());
        Import("show.s01e02.mkv");
        Assert.Equal([$"{season}/The Show S01E01.mkv", $"{season}/The Show S01E02.mkv"], LibraryFiles());
        Import("Double");
        Assert.Equal([$"{season}/The Show S01E01-E02.mkv"], LibraryFiles());
    }

    [Fact]
    public void A_broken_link_holds_no_episode()
    {
        folders.AddDownload("Double/show.s01e01-e02.mkv");
        LinkInLibrary($"{First}.avi", "/downloads/gone.avi");
        LinkInLibrary($"{First}.hu.srt", "/downloads/gone.srt");

        Import("Double");

        Assert.Equal([$"{First}-E02.mkv"], LibraryFiles());
    }

    [Fact]
    public void A_linked_season_folder_is_refused_because_its_files_are_the_download()
    {
        folders.AddDownload("show.s01e01.mkv");
        var old = folders.AddDownload("Old/show.s01e01.mkv");
        LinkInLibrary("The Show/Season 01", Path.GetDirectoryName(old)!);

        Assert.Equal(ImportFailure.LinkedFolder, Assert.Throws<ImportException>(() => Import("show.s01e01.mkv", folder: "The Show")).Reason);
        Assert.Equal([old], Directory.EnumerateFiles(Path.GetDirectoryName(old)!));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Another_series_in_the_same_folder_is_left_alone(bool isLink)
    {
        const string another = "Drama/Another/S01E01.mkv";
        if (isLink) LinkInLibrary(another, folders.AddDownload("another.mkv"));
        else Add(another);
        LinkInLibrary("Drama/Season 1/S01E01.mkv", folders.AddDownload("old.mkv"));
        folders.AddDownload("show.s01e01.mkv");

        Assert.False(Import("show.s01e01.mkv", otherFolder: "Drama").IsSkipped);

        Assert.Equal([another, $"{First}.mkv"], LibraryFiles());
    }

    [Fact]
    public void A_season_folder_that_is_no_link_is_preferred()
    {
        LinkInLibrary($"{Folder}/Season 01", Path.GetDirectoryName(folders.AddDownload("Old/show.s01e01.mkv"))!);
        Add($"{Folder}/Season 01 (2)/The Show S01E02.mkv");
        folders.AddDownload("show.s01e03.mkv");

        Assert.Equal(InLibrary($"{Folder}/Season 01 (2)/The Show S01E03.mkv"), Import("show.s01e03.mkv").VideoPath);
    }

    [Fact]
    public void Failures_leave_nothing_behind()
    {
        folders.AddDownload("Pack/show.s01e01.mkv");
        folders.AddDownload("Pack/show.s01e01.en.srt");
        folders.AddDownload("Pack/show.s01e01.hu.forced.srt"); // Its library name is just too long, after the first link succeeded.
        Directory.CreateDirectory(InLibrary("Short"));
        var title = new string('x', 255 - " S01E01.en.srt.hopparr".Length);

        var error = Assert.Throws<ImportException>(() => Import("Pack", Show with { EnglishTitle = title, ImdbId = null, Year = null }, "Short"));
        Assert.Equal(ImportFailure.FileSystem, error.Reason);

        var episode = Assert.Single(EpisodeContent.Read(folders.FilesOf("Pack"), "Pack"));
        File.Delete(episode.Video.Path);
        Assert.Equal(ImportFailure.ContentMissing, Assert.Throws<ImportException>(() => importer.Import(episode, Show, InLibrary(Folder), [])).Reason);
        Assert.Equal([InLibrary("Short")], Directory.EnumerateFileSystemEntries(folders.Series, "*", SearchOption.AllDirectories));
    }

    private ImportedEpisode Import(string download, Series? series = null, string? folder = null, string? otherFolder = null) => importer.Import(
        Assert.Single(EpisodeContent.Read(folders.FilesOf(download), "x")), series ?? Show,
        InLibrary(folder ?? SeriesImporter.FolderName(series ?? Show)), otherFolder is null ? [] : [InLibrary(otherFolder)]);

    private string Add(string relativePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(InLibrary(relativePath))!);
        File.Create(InLibrary(relativePath)).Dispose();
        return InLibrary(relativePath);
    }

    private void LinkInLibrary(string relativePath, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(InLibrary(relativePath))!);
        File.CreateSymbolicLink(InLibrary(relativePath), target);
    }

    private string? Target(string relativePath) => LibraryFolder.TargetOf(InLibrary(relativePath));

    private string[] LibraryFiles() => Directory.EnumerateFiles(folders.Series, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(folders.Series, f)).Order(StringComparer.Ordinal).ToArray();

    private string InLibrary(string name) => Path.Combine(folders.Series, name);
}
