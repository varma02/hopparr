using Hopparr.Server.Library;
using Xunit;

namespace Hopparr.Tests.Library;

public sealed class FolderPlannerTests : IDisposable
{
    private const string Name = "The Film (2020) [imdbid-tt0000100]";
    private const string Show = "The Show (2021) [imdbid-tt0000200]";

    private readonly TempFolders folders = new();
    private readonly LibraryFolder library;

    public FolderPlannerTests() => library = new LibraryFolder(folders.Library, foldersPerItem: 2);

    public void Dispose() => folders.Dispose();

    [Theory]
    [InlineData("The Film (2020)/The Film (2020) Bluray-720p.mkv", null, " - BluRay-720p")] // Radarr's name.
    [InlineData("The Film (2020)/The.Film.2020.1080p.WEB-DL.HUN-A.mkv", null, " - WebDl-1080p")]
    [InlineData("The Film (2020)/The Film.mkv", 1080, " - 1080p")] // What Jellyfin knows.
    [InlineData("The Film (2020)/The Film.mkv", null, "")]
    [InlineData("The Film (2020)/The Film (2020) - Director's Cut.mkv", 1080, " - Director's Cut")]
    [InlineData("The Film (2020)/" + Name + ".mkv", 720, " - 720p")]
    [InlineData("The Film/The Film - A Subtitle 720p BluRay.mkv", null, " - BluRay-720p")] // No name of a version.
    public void A_wrong_folder_is_renamed_with_its_video(string file, int? resolution, string suffix)
    {
        folders.AddToLibrary(file);
        var folder = Path.GetDirectoryName(file)!;
        var stem = Path.ChangeExtension(file, null);
        foreach (var beside in new[] { $"{stem}.hu.srt", $"{stem}.nfo", $"{stem}-poster.jpg", $"{stem}.trickplay/320/0.jpg", $"{folder}/poster.jpg", $"{folder}/extras/Making of.mkv" })
            folders.AddToLibrary(beside);

        var plan = Fix(Name, new KnownVideo(InLibrary(file), resolution));

        Assert.Equal((InLibrary(Name), folder), (plan.Folder, Path.GetRelativePath(folders.Library, plan.Wrong.Single())));
        var video = $"{Name}/{Name}{suffix}";
        Assert.Equal(
            new[] { $"{video}.hu.srt", $"{video}.mkv", $"{video}.nfo", $"{video}-poster.jpg", $"{video}.trickplay/320/0.jpg", $"{Name}/poster.jpg", $"{Name}/extras/Making of.mkv" }
                .Order(StringComparer.Ordinal),
            folders.LibraryFiles());
        Assert.False(Directory.Exists(InLibrary(folder)));
        Assert.Equal(InLibrary($"{video}.mkv"), library.Current(InLibrary(file)));

        Assert.Empty(Plan(new KnownVideo(InLibrary($"{video}.mkv"), resolution)).Moves); // Nothing is left to do.
    }

    [Fact]
    public void The_quality_of_a_link_is_that_of_its_download()
    {
        var download = folders.AddDownload("The.Film.2020.1080p.BluRay.HUN-A/film.mkv");
        folders.LinkInLibrary("Film/kedvenc.mkv", download);
        folders.LinkInLibrary("Film/broken.mkv", "/downloads/The.Film.2020.720p.WEB-DL-B.mkv");

        Fix(Name, Known("Film/kedvenc.mkv"));

        Assert.Equal([$"{Name}/{Name} - BluRay-1080p.mkv", $"{Name}/{Name} - WebDl-720p.mkv"], folders.LibraryFiles());
        Assert.Equal(download, LibraryFolder.TargetOf(InLibrary($"{Name}/{Name} - BluRay-1080p.mkv")));
    }

    [Fact]
    public void Several_folders_become_one_and_nothing_is_overwritten()
    {
        folders.AddToLibrary($"{Name}/{Name} - BluRay-1080p.mkv", 1);
        folders.AddToLibrary($"{Name}/{Name} - BluRay-1080p.hu.srt", 1);
        folders.AddToLibrary($"{Name}/poster.jpg", 1);
        folders.AddToLibrary("The Film (2020)/The.Film.1080p.BluRay.mkv", 2);
        folders.AddToLibrary("The Film (2020)/The.Film.1080p.BluRay.hu.srt", 2);
        folders.AddToLibrary("The Film (2020)/poster.jpg", 2);
        folders.AddToLibrary("Old/Film/a.mkv", 3);
        folders.LinkInLibrary("Old/Film/b.mkv", "../../../downloads/The.Film.2020.720p.WEB-DL-B.mkv");

        Fix(Name, Known($"{Name}/{Name} - BluRay-1080p.mkv"), Known("The Film (2020)/The.Film.1080p.BluRay.mkv"), Known("Old/Film/a.mkv"));

        Assert.Equal(
            new[]
            {
                ($"{Name} - BluRay-1080p 2.hu.srt", 2), ($"{Name} - BluRay-1080p 2.mkv", 2), ($"{Name} - BluRay-1080p.hu.srt", 1), ($"{Name} - BluRay-1080p.mkv", 1),
                ($"{Name} - WebDl-720p.mkv", 0), ($"{Name}.mkv", 3), ("poster - 2.jpg", 2), ("poster.jpg", 1),
            }.Select(f => ($"{Name}/{f.Item1}", f.Item2)),
            folders.LibraryFiles().Select(f => (f, LibraryFolder.TargetOf(InLibrary(f)) is null ? (int)(new FileInfo(InLibrary(f)).Length / 1_000_000) : 0)));
        Assert.Equal(Path.Combine(folders.Downloads, "The.Film.2020.720p.WEB-DL-B.mkv"), LibraryFolder.TargetOf(InLibrary($"{Name}/{Name} - WebDl-720p.mkv")));
        Assert.False(Directory.Exists(InLibrary("The Film (2020)")));
        Assert.Empty(Plan([.. folders.LibraryFiles().Where(TorrentContent.IsVideo).Select(Known)]).Moves);
    }

    [Fact]
    public void Two_wrong_folders_become_one()
    {
        folders.AddToLibrary("A/The.Film.720p.BluRay.mkv", 1);
        folders.AddToLibrary("B/The.Film.720p.BluRay.mkv", 2);

        var plan = Fix(Name, Known("A/The.Film.720p.BluRay.mkv"), Known("B/The.Film.720p.BluRay.mkv"));

        Assert.Equal([InLibrary("A"), InLibrary("B")], plan.Wrong);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p 2.mkv", $"{Name}/{Name} - BluRay-720p.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void A_folder_in_the_folder_of_the_movie_is_taken_in()
    {
        folders.AddToLibrary($"{Name}/{Name}.mkv", 1);
        folders.AddToLibrary($"{Name}/720p/film.720p.WEB-DL.mkv", 2);

        Fix(Name, Known($"{Name}/{Name}.mkv"), Known($"{Name}/720p/film.720p.WEB-DL.mkv"));

        Assert.Equal([$"{Name}/{Name} - WebDl-720p.mkv", $"{Name}/{Name}.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void A_right_folder_keeps_its_names_unless_Jellyfin_would_not_group_them()
    {
        folders.AddToLibrary($"{Name}/{Name}.mkv");
        folders.AddToLibrary($"{Name}/{Name}.hu.srt");
        Assert.Empty(Plan(Known($"{Name}/{Name}.mkv")).Moves);

        folders.AddToLibrary($"{Name}/The.Film.720p.BluRay.mkv");
        var plan = Fix(Name, Known($"{Name}/{Name}.mkv"), Known($"{Name}/The.Film.720p.BluRay.mkv"));
        Assert.Empty(plan.Wrong);
        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv", $"{Name}/{Name}.hu.srt", $"{Name}/{Name}.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void A_movie_in_parts_and_a_disc_still_play()
    {
        folders.AddToLibrary("Film/Film-cd1.avi");
        folders.AddToLibrary("Film/Film-cd2.avi");
        folders.AddToLibrary("Film/Film-cd1.hu.srt");
        Fix(Name, Known("Film/Film-cd1.avi"));
        Assert.Equal([$"{Name}/{Name}-cd1.avi", $"{Name}/{Name}-cd1.hu.srt", $"{Name}/{Name}-cd2.avi"], folders.LibraryFiles());

        folders.AddToLibrary("Disc/VIDEO_TS/VTS_01_1.VOB");
        Fix("Disc (1999) [tmdbid-1]", Known("Disc"));
        Assert.Contains("Disc (1999) [tmdbid-1]/VIDEO_TS/VTS_01_1.VOB", folders.LibraryFiles());
    }

    [Fact]
    public void What_is_not_safe_to_rename_stays_and_says_why()
    {
        folders.AddToLibrary("Loose.mkv");
        folders.AddToLibrary("Drama/The Film.mkv");
        folders.AddToLibrary("Drama/Another Film.mkv");
        folders.AddDownload("Pack/film.mkv");
        folders.LinkInLibrary("Linked", Path.Combine(folders.Downloads, "Pack"));
        var before = folders.LibraryFiles();

        var plan = Plan([Known("Loose.mkv"), Known("Drama/The Film.mkv"), Known("Linked/film.mkv"), Known("gone.mkv"), new("/elsewhere/film.mkv", null)], InLibrary("Drama/Another Film.mkv"));

        Assert.Equal(
            [
                new(InLibrary("Loose.mkv"), FolderObstacle.NoOwnFolder), new(InLibrary("Drama"), FolderObstacle.SeveralMedia),
                new BlockedFolder(InLibrary("Linked"), FolderObstacle.LinkedFolder),
            ],
            plan.Blocked);
        Assert.Equal((InLibrary(Name), 0, 0), (plan.Folder, plan.Wrong.Count, plan.Moves.Count));
        library.Apply(plan);
        Assert.Equal(before, folders.LibraryFiles());
    }

    [Fact]
    public void A_right_folder_that_is_a_link_takes_nothing_in()
    {
        folders.AddDownload("Pack/film.mkv");
        folders.LinkInLibrary(Name, Path.Combine(folders.Downloads, "Pack"));
        Assert.Equal((0, 0), Plan(Known($"{Name}/film.mkv")) is var only ? (only.Blocked.Count, only.Moves.Count) : default);

        folders.AddToLibrary("Film/film.mkv");
        var plan = Plan(Known($"{Name}/film.mkv"), Known("Film/film.mkv"));
        Assert.Equal((new BlockedFolder(InLibrary("Film"), FolderObstacle.LinkedFolder), 0), (plan.Blocked.Single(), plan.Moves.Count));
    }

    [Fact]
    public void An_interrupted_change_is_finished_by_the_next_one()
    {
        folders.AddToLibrary("Film/a.720p.BluRay.mkv", 1);
        folders.AddToLibrary("Film/b.720p.WEB-DL.mkv", 2);
        var plan = Plan(Known("Film/a.720p.BluRay.mkv"), Known("Film/b.720p.WEB-DL.mkv"));
        File.Move(InLibrary("Film/a.720p.BluRay.mkv"), InLibrary($"Film/{Path.GetFileName(plan.Moves[InLibrary("Film/a.720p.BluRay.mkv")])}"));

        Fix(Name, [.. folders.LibraryFiles().Select(Known)]);

        Assert.Equal([$"{Name}/{Name} - BluRay-720p.mkv", $"{Name}/{Name} - WebDl-720p.mkv"], folders.LibraryFiles());
    }

    [Fact]
    public void A_folder_of_a_series_is_renamed_and_its_files_keep_their_names()
    {
        folders.AddToLibrary("Drama/The Show/Season 1/The Show - S01E01 - Pilot.mkv");
        folders.AddToLibrary("Drama/The Show/tvshow.nfo");
        folders.AddToLibrary("Drama/Another/Season 1/S01E01.mkv");
        Directory.CreateDirectory(InLibrary("Drama/The Show/Season 2"));

        FixSeries("Drama/The Show");

        Assert.Equal(
            ["Drama/Another/Season 1/S01E01.mkv", $"Drama/{Show}/Season 1/The Show - S01E01 - Pilot.mkv", $"Drama/{Show}/tvshow.nfo"], folders.LibraryFiles());
        Assert.True(Directory.Exists(InLibrary($"Drama/{Show}/Season 2")));
        Assert.Equal(InLibrary($"Drama/{Show}"), library.Current(InLibrary("Drama/The Show")));
    }

    [Fact]
    public void Folders_of_a_series_are_merged_season_by_season()
    {
        folders.AddToLibrary($"{Show}/Season 01/The Show S01E01.mkv", 1);
        folders.AddToLibrary("The Show/Season 1/The Show S01E01.mkv", 2);
        folders.AddToLibrary("The Show/Season 1/The Show S01E02.mkv", 2);
        folders.AddToLibrary("The Show/Season 2/The Show S02E01.mkv", 2);

        FixSeries(Show, "The Show");

        Assert.Equal(
            [
                $"{Show}/Season 01/The Show S01E01 - 2.mkv", $"{Show}/Season 01/The Show S01E01.mkv", $"{Show}/Season 01/The Show S01E02.mkv",
                $"{Show}/Season 2/The Show S02E01.mkv",
            ],
            folders.LibraryFiles());
        Assert.False(Directory.Exists(InLibrary("The Show")));
    }

    [Fact]
    public void The_library_itself_and_the_folder_of_another_series_are_not_renamed()
    {
        folders.AddToLibrary("S01E01.mkv");
        folders.AddToLibrary("Drama/S01E01.mkv");
        folders.AddToLibrary("Drama/Another/S01E01.mkv");

        var plan = new FolderPlanner(library, folders.Downloads).PlanSeries(Show, [folders.Library, InLibrary("Drama")], [InLibrary("Drama/Another")]);

        Assert.Equal([new(folders.Library, FolderObstacle.NoOwnFolder), new BlockedFolder(InLibrary("Drama"), FolderObstacle.SeveralMedia)], plan.Blocked);
        Assert.Empty(plan.Moves);
    }

    [Theory]
    [InlineData("Season 1", "Season 1")]
    [InlineData("Season 01", "Season 01 (2)")]
    public void No_episode_goes_into_a_season_that_is_a_link(string season, string expected)
    {
        var download = folders.AddDownload("The.Show.S01/s01e01.mkv");
        folders.LinkInLibrary($"{Show}/Season 01", Path.GetDirectoryName(download)!);
        folders.AddToLibrary($"The Show/{season}/The Show S01E02.mkv");
        folders.AddToLibrary($"The Show/{season}/The Show S01E02.hu.srt");

        FixSeries(Show, "The Show");

        Assert.Equal([download], Directory.GetFiles(folders.Downloads, "*", SearchOption.AllDirectories));
        Assert.Equal(["The Show S01E02.hu.srt", "The Show S01E02.mkv"], Directory.GetFiles(InLibrary($"{Show}/{expected}")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(1, EpisodeName.Parse(expected).Season);
        Assert.False(Directory.Exists(InLibrary("The Show")));
    }

    [Fact]
    public void Nothing_of_a_movie_goes_into_a_folder_that_is_a_link()
    {
        var download = folders.AddDownload("Extras/trailer.mkv");
        folders.AddToLibrary($"{Name}/{Name}.mkv");
        folders.LinkInLibrary($"{Name}/extras", Path.GetDirectoryName(download)!);
        folders.AddToLibrary("Film/extras/deep/Making of.mkv");

        Fix(Name, Known($"{Name}/{Name}.mkv"), Known("Film/film.mkv"), Known("Film"));

        Assert.Equal([download], Directory.GetFiles(folders.Downloads, "*", SearchOption.AllDirectories));
        Assert.True(File.Exists(InLibrary($"{Name}/extras (2)/deep/Making of.mkv")));
    }

    [Fact]
    public void A_plan_that_would_put_a_file_below_a_link_is_refused()
    {
        var download = folders.AddDownload("The.Show.S01/s01e01.mkv");
        folders.LinkInLibrary($"{Show}/Season 01", Path.GetDirectoryName(download)!);
        var (from, to) = (folders.AddToLibrary("The Show/s01e02.mkv"), InLibrary($"{Show}/Season 01/deep/s01e02.mkv"));

        var error = Assert.Throws<ImportException>(() =>
            library.Apply(new FolderPlan(InLibrary(Show), [InLibrary("The Show")], new Dictionary<string, string> { [from] = to }, [])));

        Assert.Equal(ImportFailure.LinkedFolder, error.Reason);
        Assert.True(File.Exists(from));
        Assert.Equal([download], Directory.GetFileSystemEntries(Path.GetDirectoryName(download)!));
    }

    [Fact]
    public void A_link_with_the_name_of_a_folder_gets_another_one()
    {
        var download = Path.GetDirectoryName(folders.AddDownload("The.Show.S01/s01e01.mkv"))!;
        folders.AddToLibrary($"{Show}/Season 01/The Show S01E02.mkv");
        Directory.CreateDirectory(InLibrary($"{Show}/Season 02")); // Also when nothing is in it.
        folders.LinkInLibrary("The Show/Season 01", download);
        folders.LinkInLibrary("The Show/Season 02", download);

        FixSeries(Show, "The Show");

        Assert.Equal((download, download), (LibraryFolder.TargetOf(InLibrary($"{Show}/Season 01 - 2")), LibraryFolder.TargetOf(InLibrary($"{Show}/Season 02 - 2"))));
        Assert.True(File.Exists(InLibrary($"{Show}/Season 01/The Show S01E02.mkv")));
        Assert.False(Directory.Exists(InLibrary("The Show")));
    }

    private FolderPlan Fix(string name, params KnownVideo[] videos)
    {
        var plan = new FolderPlanner(library, folders.Downloads).PlanMovie(name, videos, []);
        library.Apply(plan);
        return plan;
    }

    private void FixSeries(params string[] known) =>
        library.Apply(new FolderPlanner(library, folders.Downloads).PlanSeries(Show, [.. known.Select(InLibrary)], [InLibrary("Drama/Another")]));

    private FolderPlan Plan(params KnownVideo[] videos) => Plan(videos, []);

    private FolderPlan Plan(KnownVideo[] videos, params string[] others) => new FolderPlanner(library, folders.Downloads).PlanMovie(Name, videos, others);

    private KnownVideo Known(string file) => new(InLibrary(file), null);

    private string InLibrary(string name) => Path.Combine(folders.Library, name);
}
