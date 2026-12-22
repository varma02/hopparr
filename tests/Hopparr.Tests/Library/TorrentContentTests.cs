using Hopparr.Server.Library;
using Xunit;

namespace Hopparr.Tests.Library;

public sealed class TorrentContentTests : IDisposable
{
    private readonly TempFolders folders = new();

    public void Dispose() => folders.Dispose();

    [Fact]
    public void Picks_the_movie_among_samples_and_extras()
    {
        var movie = folders.AddDownload("Film/film.mkv", 3000);
        folders.AddDownload("Film/Sample/film.mkv", 4000);
        folders.AddDownload("Film/film-sample.mkv", 4000);
        folders.AddDownload("Film/Mintavideó.mkv", 4000);
        folders.AddDownload("Film/Extras/Making of.mkv", 4000);
        folders.AddDownload("Film/unlabelled.mkv", 40);

        Assert.Equal(movie, Read("Film").Video.Path);
    }

    [Fact]
    public void A_movie_with_sample_in_its_title_is_not_a_sample()
    {
        var movie = folders.AddDownload("Free.Sample.2012.1080p.mkv", 3000);

        Assert.Equal(movie, Read("Free.Sample.2012.1080p.mkv").Video.Path);
    }

    [Theory]
    [InlineData("Film/BDMV/STREAM/00001.m2ts", ImportFailure.DiscFolder)]
    [InlineData("Film/VIDEO_TS/VTS_01_1.VOB", ImportFailure.DiscFolder)]
    [InlineData("Film/film.iso", ImportFailure.DiscImage)]
    [InlineData("Film/film.r00", ImportFailure.RarArchive)]
    [InlineData("Film/film.exe", ImportFailure.NoVideo)]
    public void Unsupported_content_is_a_typed_failure(string file, ImportFailure expected)
    {
        folders.AddDownload(file, 3000);
        folders.AddDownload("Film/f-s.mkv", 60); // A sample that only its size gives away.
        if (expected == ImportFailure.NoVideo)
            File.Delete(Path.Combine(folders.Downloads, "Film/f-s.mkv"));

        Assert.Equal(expected, Assert.Throws<ImportException>(() => Read("Film")).Reason);
    }

    [Fact]
    public void A_movie_in_parts_is_a_typed_failure()
    {
        folders.AddDownload("Film/film.cd1.avi", 700);
        folders.AddDownload("Film/film.cd2.avi", 690);

        Assert.Equal(ImportFailure.SeveralVideos, Assert.Throws<ImportException>(() => Read("Film")).Reason);
    }

    [Fact]
    public void A_file_that_the_admin_chose_needs_no_checks_and_takes_its_own_subtitles()
    {
        foreach (var file in new[] { "Pack/First.mkv", "Pack/Second/film.mkv", "Pack/Third.mkv" }) folders.AddDownload(file, 700);
        folders.AddDownload("Pack/Extras/Fourth.mkv", 10);
        foreach (var file in new[] { "Pack/First.hu.srt", "Pack/Second/Subs/magyar.srt", "Pack/readme.srt" }) folders.AddDownload(file);

        AssertChosen("Pack/First.mkv", "Pack/First.hu.srt");
        AssertChosen("Pack/Second/film.mkv", "Pack/Second/Subs/magyar.srt");
        AssertChosen("Pack/Third.mkv");
        AssertChosen("Pack/Extras/Fourth.mkv");
        Assert.Equal(ImportFailure.NoVideo, Assert.Throws<ImportException>(() => folders.ReadTorrent("Pack", "Pack/Fifth.mkv")).Reason);

        void AssertChosen(string video, params string[] subtitles)
        {
            var content = folders.ReadTorrent("Pack", video);
            Assert.Equal(video, content.Video.Name);
            Assert.Equal(subtitles.Select(s => Path.Combine(folders.Downloads, s)), content.Subtitles.Select(s => s.Path));
        }
    }

    [Fact]
    public void All_subtitles_belong_to_the_only_video()
    {
        folders.AddDownload("Film/CD/film.mkv", 700);
        folders.AddDownload("Film/Subs/angol.srt");

        Assert.Single(folders.ReadTorrent("Film", "Film/CD/film.mkv").Subtitles);
    }

    [Fact]
    public void An_incomplete_subtitle_is_left_out_and_does_not_rename_the_others()
    {
        folders.AddDownload("Film/film.mkv", 700);
        folders.AddDownload("Film/a.hu.srt");
        folders.AddDownload("Film/b.hu.srt");
        var files = folders.FilesOf("Film").Select(f => f.Name == "Film/a.hu.srt" ? f with { Progress = 0.5 } : f).ToList();

        Assert.Equal(".hu.2.srt", Assert.Single(TorrentContent.Read(files, null).Subtitles).Suffix);
    }

    [Theory]
    [InlineData("It.2017.srt", ".srt")]
    [InlineData("It.2017.hu.srt", ".hu.srt")]
    [InlineData("It.2017.hun.forced.SRT", ".hu.forced.srt")]
    [InlineData("It.2017.eng.sdh.ass", ".en.sdh.ass")]
    [InlineData("Subs/2_Hungarian.srt", ".hu.srt")]
    [InlineData("Subs/magyar (forced).srt", ".hu.forced.srt")]
    [InlineData("Subs/angol.srt", ".en.srt")]
    [InlineData("Subs/something.srt", ".srt")]
    public void Names_subtitles_for_Jellyfin(string file, string expected)
    {
        folders.AddDownload("It.2017/It.2017.mkv", 3000);
        folders.AddDownload("It.2017/" + file);

        Assert.Equal(expected, Assert.Single(Read("It.2017").Subtitles).Suffix);
    }

    [Fact]
    public void Subtitles_with_the_same_language_get_numbers_and_idx_stays_with_sub()
    {
        folders.AddDownload("Film/film.mkv", 3000);
        folders.AddDownload("Film/film.hu.srt");
        folders.AddDownload("Film/Subs/hungarian.idx");
        folders.AddDownload("Film/Subs/hungarian.sub");

        Assert.Equal([".hu.2.srt", ".hu.idx", ".hu.sub"], Read("Film").Subtitles.Select(s => s.Suffix).Order());
    }

    private TorrentContent Read(string name) => folders.ReadTorrent(name);
}
