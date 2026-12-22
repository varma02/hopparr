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

        Assert.Equal(movie, Read("Film").Video);
    }

    [Fact]
    public void A_movie_with_sample_in_its_title_is_not_a_sample()
    {
        var movie = folders.AddDownload("Free.Sample.2012.1080p.mkv", 3000);

        Assert.Equal(movie, Read("Free.Sample.2012.1080p.mkv").Video);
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
    public void Movies_in_parts_and_missing_content_are_typed_failures()
    {
        folders.AddDownload("Film/film.cd1.avi", 700);
        folders.AddDownload("Film/film.cd2.avi", 690);

        Assert.Equal(ImportFailure.SeveralVideos, Assert.Throws<ImportException>(() => Read("Film")).Reason);
        Assert.Equal(ImportFailure.ContentMissing, Assert.Throws<ImportException>(() => Read("Gone")).Reason);
    }

    [Fact]
    public void Symbolic_links_in_a_torrent_are_ignored()
    {
        var movie = folders.AddDownload("Film/film.mkv", 100);
        var outside = folders.AddDownload("other.mkv", 3000);
        File.CreateSymbolicLink(Path.Combine(folders.Downloads, "Film/link.mkv"), outside);

        Assert.Equal(movie, Read("Film").Video);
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

    private TorrentContent Read(string name) => TorrentContent.Read(Path.Combine(folders.Downloads, name));
}
