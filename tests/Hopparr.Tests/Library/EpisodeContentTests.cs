using Hopparr.Server.Downloads;
using Hopparr.Server.Library;
using Hopparr.Server.Shows;
using Xunit;

namespace Hopparr.Tests.Library;

public sealed class EpisodeContentTests
{
    private const long Episode = 1_000_000_000;

    /// <summary>Like a real pack: an NFO for everything, and a folder for each season.</summary>
    private static readonly string[] Pack =
    [
        "Show.S01-S02.COMPLETE.720p-A/Show.S01-S02.COMPLETE.720p-A.nfo",
        "Show.S01-S02.COMPLETE.720p-A/Show.S01.720p-A/Show.S01E01.720p-A.mkv",
        "Show.S01-S02.COMPLETE.720p-A/Show.S01.720p-A/Show.S01E02.720p-A.mkv",
        "Show.S01-S02.COMPLETE.720p-A/Show.S01.720p-A/show.s01.nfo",
        "Show.S01-S02.COMPLETE.720p-A/Show.S01.720p-A/Sample/show-sample.mkv",
        "Show.S01-S02.COMPLETE.720p-A/Show.S01.720p-A/Subs/Show.S01E01.720p-A.hun.srt",
        "Show.S01-S02.COMPLETE.720p-A/Show.S01.720p-A/Subs/Show.S01E02.720p-A.hun.srt",
        "Show.S01-S02.COMPLETE.720p-A/Show.S02.720p-A/Show.S02E01.720p-A.mkv",
        "Show.S01-S02.COMPLETE.720p-A/Show.S02.720p-A/Show.S02E01.720p-A.srt",
        "Show.S01-S02.COMPLETE.720p-A/Show.S02.720p-A/show.s02.nfo",
        "Show.S01-S02.COMPLETE.720p-A/Show.S02.720p-A/cover.jpg",
        "Show.S01-S02.COMPLETE.720p-A/Extras/Making of S01.mkv",
        "Show.S01-S02.COMPLETE.720p-A/Specials/Show.S00E01.720p-A.mkv",
    ];

    [Fact]
    public void Finds_the_episodes_of_a_pack_with_their_subtitles()
    {
        var episodes = Read("Show.S01-S02.COMPLETE.720p-A", Pack);

        Assert.Equal(
            [
                "S1E1 Show.S01E01.720p-A.mkv: Show.S01E01.720p-A.hun.srt.hu", "S1E2 Show.S01E02.720p-A.mkv: Show.S01E02.720p-A.hun.srt.hu",
                "S2E1 Show.S02E01.720p-A.mkv: Show.S02E01.720p-A.srt",
            ],
            episodes.Select(Describe));
    }

    [Fact]
    public void Only_the_files_of_the_wanted_seasons_are_downloaded_with_their_info_and_samples()
    {
        var files = Files(Pack);

        Assert.Equal(Pack[..7].Order(StringComparer.Ordinal), Wanted(e => e.Season == 1));
        Assert.Equal([Pack[0], Pack[7], Pack[8], Pack[9]], Wanted(e => e.Season == 2));
        Assert.Equal([Pack[0], Pack[4], Pack[1], Pack[5], Pack[3]], Wanted(e => e is { Season: 1, Episodes: [1] }));
        Assert.Empty(Wanted(e => e.Season == 3));

        IEnumerable<string> Wanted(Func<EpisodeVideo, bool> isWanted) =>
            EpisodeContent.WantedFiles(files, "Show.S01-S02.COMPLETE.720p-A", isWanted).Order(StringComparer.Ordinal);
    }

    [Fact]
    public void Samples_and_info_of_another_episode_are_not_downloaded()
    {
        string[] names = ["Pack/s.s02e01.mkv", "Pack/s.s02e02.mkv", "Pack/s.s02e02.nfo", "Pack/Sample/s.s02e01-sample.mkv", "Pack/Sample/s.s02e02-sample.mkv", "Pack/s.sfv"];

        Assert.Equal(
            ["Pack/Sample/s.s02e01-sample.mkv", "Pack/s.s02e01.mkv"],
            EpisodeContent.WantedFiles(Files(names), "Pack", e => e.Episodes.Contains(1)).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Show S03", "E05.mkv", "S3E5")] // The season from the torrent
    [InlineData("Show S01-S03", "Show/2. évad/7. rész.mkv", "S2E7")] // or the nearest folder,
    [InlineData("Gyilkos a házban S06E02", "oitb602.mkv", "S6E2")] // and everything when it is the only video.
    [InlineData("Show S01", "Show.S01E03.720p-A/a-show103.mkv", "S1E3")]
    [InlineData("Show S01", "Show.S02E03.mkv", "S2E3")]
    [InlineData("Show S01", "Show.S01E03E04.mkv", "S1E3,4")]
    public void What_the_file_does_not_say_comes_from_its_folders_and_the_torrent(string torrent, string file, string expected) =>
        Assert.StartsWith(expected + " ", Describe(Assert.Single(Read(torrent, file))));

    [Fact]
    public void A_name_around_several_videos_does_not_make_them_all_the_same_episode()
    {
        Assert.Equal(ImportFailure.NoVideo, Fails("Show S06E02", "a.mkv", "b.mkv"));
        Assert.Equal(["S1E1 a1.mkv: ", "S1E2 a2.mkv: "], Read("Show S01", "Show.S01E01/a1.mkv", "Show.S01E02/a2.mkv").Select(Describe));
    }

    [Fact]
    public void Of_two_videos_of_an_episode_the_smaller_one_is_a_sample()
    {
        var files = Files("a.s01e01.mkv", "show.s01e01.mkv");
        files[0] = files[0] with { SizeBytes = 60_000_000 };

        Assert.Equal("show.s01e01.mkv", Assert.Single(EpisodeContent.Read(files, "Show S01")).Video.Name);
    }

    [Fact]
    public void Subtitles_in_a_folder_of_their_episode_belong_to_it()
    {
        var episodes = Read(
            "Show S01", "P/Show.S01E01.mkv", "P/Show.S01E02.mkv", "P/Subs/Show.S01E01/2_Hungarian.srt", "P/Subs/Show.S01E02/2_Hungarian.srt", "P/readme.srt");

        Assert.Equal(["S1E1 Show.S01E01.mkv: 2_Hungarian.srt.hu", "S1E2 Show.S01E02.mkv: 2_Hungarian.srt.hu"], episodes.Select(Describe));
        Assert.Contains("Show.S01E01/", Assert.Single(episodes[0].Subtitles).Path);
    }

    [Fact]
    public void Unsupported_content_is_a_typed_failure()
    {
        Assert.Equal(ImportFailure.DiscFolder, Fails("Show S05", "Show/Disc 1/BDMV/STREAM/00001.m2ts"));
        Assert.Equal(ImportFailure.DiscImage, Fails("Show S05", "Show/Show.S05E01.iso"));
        Assert.Equal(ImportFailure.RarArchive, Fails("Show S05", "Show.S05E01/a.rar", "Show.S05E01/a.r00", "Show.S05E01/Sample/a-sample.mkv"));
        Assert.Equal(ImportFailure.NoVideo, Fails("Barátok közt 2009.11.12.", "bk.mkv"));
        Assert.Equal(ImportFailure.NoVideo, Fails("Show S03", "Show.S03E00.mkv"));
    }

    [Fact]
    public void Names_in_another_order_are_translated_with_all_that_belongs_to_the_episode()
    {
        // The second season of the names follows the two episodes of the first one.
        var order = new EpisodeOrder("dvd", null, [new(1, 1, 1, 1), new(1, 2, 1, 2), new(2, 1, 1, 3), new(2, 2, 1, 4), new(2, 3, 2, 1), new(2, 4, 2, 2)]);
        string[] names =
        [
            "P/s.s01e02.mkv", "P/s.s02e01.mkv", "P/Subs/s.s02e01.hun.srt", "P/s.s02e01.nfo", "P/s.s02e02e03.mkv", "P/s.s02e04.mkv", "P/s.s02e05.mkv",
        ];

        Assert.Equal(
            ["S1E2 s.s01e02.mkv: ", "S1E3 s.s02e01.mkv: s.s02e01.hun.srt.hu", "S2E2 s.s02e04.mkv: "], // A file with episodes of two seasons is left out.
            EpisodeContent.Read(Files(names), "Show", order).Select(Describe));
        Assert.Equal(["P/Subs/s.s02e01.hun.srt", "P/s.s02e01.mkv", "P/s.s02e01.nfo"],
            EpisodeContent.WantedFiles(Files(names), "Show", e => e is { Season: 1, Episodes: [3] }, order).Order(StringComparer.Ordinal));
        Assert.Equal("S1E3,4 s.s02e01e02.mkv: ", Describe(Assert.Single(EpisodeContent.Read(Files("s.s02e01e02.mkv"), "Show", order))));
    }

    [Fact]
    public void An_admin_can_assign_any_video()
    {
        var files = Files("P/oitb.101.mkv", "P/oitb.102.mkv", "P/oitb.101.hun.srt", "P/Sample/x-sample.mkv");

        Assert.Equal(
            [("P/Sample/x-sample.mkv", 1, null), ("P/oitb.101.mkv", 1, null), ("P/oitb.102.mkv", 1, null)],
            EpisodeContent.ListVideos(files, "Show S01").Select(v => (v.Path, v.Season, v.Episode)).OrderBy(v => v.Path, StringComparer.Ordinal));
        Assert.Equal(
            ["S1E1 oitb.101.mkv: oitb.101.hun.srt.hu", "S1E2,3 oitb.102.mkv: "],
            EpisodeContent.ReadChosen(files, 1, [new("P/oitb.101.mkv", 1), new("P/oitb.102.mkv", 3), new("P/oitb.102.mkv", 2)]).Select(Describe));
        Assert.Throws<ImportException>(() => EpisodeContent.ReadChosen(files, 1, [new("P/other.mkv", 1)]));
    }

    private static string Describe(EpisodeVideo episode) =>
        $"S{episode.Season}E{string.Join(',', episode.Episodes)} {Path.GetFileName(episode.Video.Name)}: "
            + string.Join(' ', episode.Subtitles.Select(s => Path.GetFileName(s.Path) + (s.Suffix.StartsWith(".hu.") ? ".hu" : "")));

    private static ImportFailure Fails(string torrent, params string[] names) =>
        Assert.Throws<ImportException>(() => Read(torrent, names)).Reason;

    private static IReadOnlyList<EpisodeVideo> Read(string torrent, params string[] names) => EpisodeContent.Read(Files(names), torrent);

    private static List<TorrentFile> Files(params string[] names) =>
        names.Select(n => new TorrentFile(n, "/downloads/" + n, TorrentContent.IsSample(n) || n.EndsWith("srt") ? 1000 : Episode, 1, FilePriority.Normal)).ToList();
}
