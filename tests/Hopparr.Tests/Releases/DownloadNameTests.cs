using Hopparr.Server.Releases;
using Xunit;

namespace Hopparr.Tests.Releases;

public sealed class DownloadNameTests
{
    [Theory]
    [InlineData("Iron.Meadow.2020.720p.BluRay.x264.HUN-A.mkv", "Iron Meadow", 2020)]
    [InlineData("Vasret.2020.1080p.WEB-DL.HUN.ENG-A/a-vasret.mkv", "Vasrét", 2020)]
    [InlineData("Vasret.Iron.Meadow.2020.720p.BluRay-A.mkv", "Iron Meadow", 2020)] // Both titles.
    [InlineData("Iron.Meadow.2021.720p.BluRay-A.mkv", "Iron Meadow", 2020)] // One year off.
    [InlineData("Star.Wars.1977.1080p.BluRay-A.mkv", "Star Wars: Episode IV - A New Hope", 1977)]
    [InlineData("Lord.of.the.Rings.The.Two.Towers.EXTENDED.2002.720p.BluRay-A.mkv", "The Lord of the Rings: The Two Towers", 2002)]
    [InlineData("Spiderman.2002.720p.BluRay-A.mkv", "Spider-Man", 2002)]
    [InlineData("Oceans.Eleven.720p.BluRay-A.mkv", "Ocean's Eleven", 2001)]
    [InlineData("Blade.Runner.2049.1080p.BluRay-A.mkv", "Blade Runner 2049", 2017)] // The number is no year.
    [InlineData("2012.1080p.BluRay-A.mkv", "2012", 2009)]
    [InlineData("2001.A.Space.Odyssey.1968.1080p.BluRay-A.mkv", "2001: A Space Odyssey", 1968)]
    [InlineData("Open.Season.2.2008.720p.BluRay-A.mkv", "Open Season 2", 2008)]
    [InlineData("Star.Wars.Trilogy.1977-1983.720p.BluRay-A/02.The.Empire.Strikes.Back.mkv", "The Empire Strikes Back", 1980)]
    [InlineData("samples/video1.mkv", "Iron Meadow", 2020)] // Tells nothing.
    [InlineData("Movies/Something else.mkv", "Iron Meadow", 2020)]
    public void Accepts_what_may_be_the_movie(string file, string title, int year) =>
        Assert.False(new DownloadName($"/downloads/{file}", "/downloads").IsOtherMovie([title], year));

    [Theory]
    [InlineData("Copper.Lane.2020.720p.BluRay.x264.HUN-A.mkv", "Iron Meadow", 2020)]
    [InlineData("Blade.Runner.2049.2017.1080p.BluRay-A.mkv", "Blade Runner", 1982)] // The sequel.
    [InlineData("Alien.Covenant.2017.1080p.BluRay-A.mkv", "Alien", 1979)]
    [InlineData("Jaws.2.1978.720p.BluRay-A.mkv", "Rocky 2", 1979)] // Only the number is the same.
    [InlineData("Some.Show.S01E01.720p.WEB-DL-A.mkv", "Iron Meadow", 2020)]
    [InlineData("movies/Copper.Lane.2020.720p.BluRay-A/copper-lane.mkv", "Iron Meadow", 2020)]
    public void Notices_another_movie(string file, string title, int year) =>
        Assert.True(new DownloadName($"/downloads/{file}", "/downloads").IsOtherMovie(["Másik cím", title], year));

    [Theory]
    [InlineData("The.Show.S02.720p.WEB-DL-A/the.show.s02e01.mkv", "The Show", 2)]
    [InlineData("The.Show.S01-S05.720p.WEB-DL-A/Season 2/S02E01.mkv", "The Show", 2)]
    [InlineData("The.Show.S01-S05.COMPLETE.720p.WEB-DL-A/episode.mkv", "The Show", 4)]
    [InlineData("The.Show.2x05.A.Very.Long.Title.Of.An.Episode.720p.HDTV-A.mkv", "The Show", 2)]
    [InlineData("The.Office.S02E01.720p.WEB-DL-A.mkv", "The Office (US)", 2)]
    [InlineData("The.Show.2023.S02E01.720p.WEB-DL-A.mkv", "The Show", 2)] // The year of the season.
    [InlineData("Marvels.Agents.of.S.H.I.E.L.D.S02E01.720p.WEB-DL-A.mkv", "Marvel's Agents of S.H.I.E.L.D.", 2)]
    [InlineData("Old.Series/rip_a.mkv", "The Show", 2)]
    [InlineData("S02E01.720p.mkv", "The Show", 2)]
    public void Accepts_what_may_be_the_season(string file, string title, int season) =>
        Assert.False(new DownloadName($"/downloads/{file}", "/downloads").IsOtherSeason([title], 2021, season));

    [Theory]
    [InlineData("The.Show.S01.720p.WEB-DL-A/the.show.s01e01.mkv", "The Show", 2)]
    [InlineData("The.Show.S01-S05.720p.WEB-DL-A/the.show.s03e01.mkv", "The Show", 2)] // The file decides.
    [InlineData("NCIS.Los.Angeles.S02E01.720p.WEB-DL-A.mkv", "NCIS", 2)]
    [InlineData("Copper.Lane.S02E01.mkv", "The Show", 2)]
    [InlineData("The.Show.1978.S02E01.720p.WEB-DL-A.mkv", "The Show", 2)] // An older one with the same name.
    public void Notices_another_series_or_season(string file, string title, int season) =>
        Assert.True(new DownloadName($"/downloads/{file}", "/downloads").IsOtherSeason(["Másik cím", title], 2021, season));

    [Theory]
    [InlineData("/downloads/radarr/Iron.Meadow.2020.720p.BluRay-A/im.mkv", "Iron.Meadow.2020.720p.BluRay-A", ReleaseSource.BluRay)]
    [InlineData("/downloads/pack/video1.mkv", "video1", ReleaseSource.Unknown)]
    [InlineData("/elsewhere/Old.720p.WEB-DL/film.mkv", "film", ReleaseSource.Unknown)]
    public void Is_called_like_the_release(string file, string expected, ReleaseSource source)
    {
        var name = new DownloadName(file, "/downloads/");
        Assert.Equal((expected, source), ($"{name}", name.Release.Source));
    }
}
