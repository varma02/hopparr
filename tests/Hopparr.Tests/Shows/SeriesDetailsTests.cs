using Hopparr.Server.Shows;
using Xunit;

namespace Hopparr.Tests.Shows;

public sealed class SeriesDetailsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(1, true, true)]
    [InlineData(20, false, false)]
    [InlineData(22, false, true)]
    [InlineData(-1, true, false)]
    public void A_season_is_over_after_its_finale_or_weeks_without_an_announcement(int daysSinceLast, bool isFinale, bool expected) =>
        Assert.Equal(expected, Details(false, Aired(1, 1, 40), Aired(1, 2, daysSinceLast, isFinale)).IsOver(1, Now));

    [Fact]
    public void An_episode_without_a_date_keeps_the_season_open() =>
        Assert.False(Details(false, Aired(1, 1, 90), new Episode(1, 2, null, null, null, false)).IsOver(1, Now));

    [Fact]
    public void A_season_is_over_when_the_next_one_started_or_the_series_ended()
    {
        Assert.True(Details(false, Aired(1, 1, 5), Aired(2, 1, 1)).IsOver(1, Now));
        Assert.True(Details(true, Aired(1, 1, 5)).IsOver(1, Now));
        Assert.False(Details(true).IsOver(1, Now));
    }

    private static Episode Aired(int season, int number, int daysAgo, bool isFinale = false) =>
        new(season, number, null, Now.AddDays(-daysAgo), null, isFinale);

    private static SeriesDetails Details(bool hasEnded, params Episode[] episodes) =>
        new(new Series(1, null, "x", "x", "x", "en", 2020, null), hasEnded, null, null, episodes);
}
