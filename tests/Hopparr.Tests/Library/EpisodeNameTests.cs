using Hopparr.Server.Library;
using Xunit;

namespace Hopparr.Tests.Library;

public sealed class EpisodeNameTests
{
    [Theory]
    [InlineData("Breaking.Bad.S01E02.720p.BluRay.DTS.x264.HUN.ENG-prldm", 1, 2)]
    [InlineData("fulcrum-bg.s02e10.720p.web", 2, 10)]
    [InlineData("Severance.S01E04.The.You.You.Are.720p.ATVP.WEB-DL.DDP5.1.Atmos.H.264-TEPES", 1, 4)]
    [InlineData("Gyilkos a házban S06 E02", 6, 2)]
    [InlineData("Show_s1.e3_x", 1, 3)]
    [InlineData("Show.S2009E05", 2009, 5)]
    [InlineData("Show S01E1012", 1, 1012)]
    [InlineData("Show.1x02.1920x1080", 1, 2)]
    [InlineData("The.Cleaner.S03E00.Death.in", 3, 0)]
    [InlineData("Show S01E01E02", 1, 1, 2)]
    [InlineData("Show S01E01-E03", 1, 1, 2, 3)]
    [InlineData("Show S01E01-02.720p", 1, 1, 2)]
    [InlineData("Show.S01E09-720p", 1, 9)]
    [InlineData("Show.S01E09-1080p", 1, 9)]
    [InlineData("Show.S01E05.E01", 1, 5)]
    public void Reads_season_and_episodes(string name, int season, params int[] episodes) =>
        Assert.Equal((season, string.Join(',', episodes)), Read(name));

    [Theory]
    [InlineData("Breaking.Bad.S05.720p.BluRay.DTS.x264.HUN.ENG-prldm", 5)]
    [InlineData("Különválás S01 1080p", 1)]
    [InlineData("Show S01 - 1080p", 1)]
    [InlineData("Season 01", 1)]
    [InlineData("Season 1", 1)]
    [InlineData("2. évad", 2)]
    [InlineData("Specials", 0)]
    [InlineData("Breaking.Bad.S01-S05.COMPLETE.720p.BluRay", null)]
    [InlineData("Show S01-05", null)]
    [InlineData("Totál szívás 1-5. évad", null)]
    [InlineData("Totál szívás 1. - 5. évad", null)]
    [InlineData("Breaking.Bad.COMPLETE.BDRIP", null)]
    [InlineData("Barátok közt 2009.11.12.", null)]
    [InlineData("Series7.720p.x264", null)]
    public void Reads_a_season_alone_only_when_it_is_the_only_one(string name, int? season) =>
        Assert.Equal((season, ""), Read(name));

    [Theory]
    [InlineData("Rosalinda E123", 123)]
    [InlineData("Episode 4 - Title", 4)]
    [InlineData("12. rész", 12)]
    public void Reads_an_episode_without_a_season(string name, int episode) => Assert.Equal(((int?)null, $"{episode}"), Read(name));

    private static (int?, string) Read(string name) =>
        EpisodeName.Parse(name) is var read ? (read.Season, string.Join(',', read.Episodes)) : default;
}
