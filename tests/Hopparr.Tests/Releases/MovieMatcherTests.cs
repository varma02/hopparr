using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Xunit;

namespace Hopparr.Tests.Releases;

public class MovieMatcherTests
{
    private static MovieMatch Match(string name, MovieQuery movie, string? imdbId = null) => MovieMatcher.Match(
        new SiteTorrent("1", name, 1, 1, 0, DateTimeOffset.UnixEpoch, imdbId, IsHungarian: true, TorrentFormat.Hd), movie);

    [Theory]
    [InlineData("Ocean's Eleven", "Oceans.Eleven.2001.1080p.BluRay", MovieMatch.Same)]
    [InlineData("Ocean's Eleven", "Ocean's Eleven (2001) 1080p", MovieMatch.Same)]
    [InlineData("Ocean's Eleven", "Ocean.s.Eleven.2001.1080p", MovieMatch.Same)]
    [InlineData("Ocean's Eleven", "Oceans.Twelve.2001.1080p", MovieMatch.Other)]
    [InlineData("Ocean’s Eleven", "Ocean's.Eleven.2001", MovieMatch.Same)]
    [InlineData("Élősködők", "Eloskodok.2001.720p", MovieMatch.Same)]
    [InlineData("Eloskodok", "ÉLŐSKÖDŐK_2001_720p", MovieMatch.Same)]
    [InlineData("Salt & Iron", "Salt.Iron.2001.720p", MovieMatch.Same)]
    [InlineData("Salt & Iron", "Salt.&.Iron.2001.720p", MovieMatch.Same)]
    [InlineData("鉄の草原", "鉄の草原.2001.720p", MovieMatch.Same)]
    [InlineData("The Tower", "The.Tower.2000.1080p", MovieMatch.Same)]
    [InlineData("The Tower", "The.Tower.2002.1080p", MovieMatch.Same)]
    [InlineData("The Tower", "The.Tower.1080p.WEB-DL", MovieMatch.YearUnknown)]
    [InlineData("The Tower", "The Tower", MovieMatch.YearUnknown)]
    [InlineData("The Tower", "The.Tower.1999.1080p", MovieMatch.Other)]
    [InlineData("The Tower", "The.Tower.2003.1080p", MovieMatch.Other)]
    [InlineData("The Tower", "The.Tower.2.2001.1080p", MovieMatch.Other)]
    [InlineData("The Tower", "The.Towers.2001.1080p", MovieMatch.Other)]
    [InlineData("1984", "1984.1080p", MovieMatch.YearUnknown)]
    [InlineData("?", "2001.1080p", MovieMatch.Other)]
    public void Matches_by_title_and_year(string title, string name, MovieMatch expected) =>
        Assert.Equal(expected, Match(name, new MovieQuery(null, null, title, 2001)));

    [Fact]
    public void Each_title_is_tried()
    {
        var movie = new MovieQuery("tt0000001", "A torony", "The Tower", 2001);
        Assert.Equal(MovieMatch.Same, Match("A.Torony.2001.1080p", movie));
        Assert.Equal(MovieMatch.Same, Match("The.Tower.2001.1080p", movie));
    }

    [Fact]
    public void The_imdb_id_decides_when_both_have_one()
    {
        var movie = new MovieQuery("tt0000001", null, "The Tower", 2001);
        Assert.Equal(MovieMatch.Same, Match("Something.Else.1990", movie, "tt0000001"));
        Assert.Equal(MovieMatch.Other, Match("The.Tower.2001", movie, "tt0000002"));
        Assert.Equal(MovieMatch.Same, Match("The.Tower.2001", movie with { ImdbId = null }, "tt0000002"));
    }
}
