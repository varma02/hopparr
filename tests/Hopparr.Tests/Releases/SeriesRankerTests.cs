using Hopparr.Server.Releases;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;
using Xunit;

namespace Hopparr.Tests.Releases;

public class SeriesRankerTests
{
    private static readonly SeriesQuery Series = new("tt0000001", "Vasrét", "Iron Meadow", "Iron Meadow", 2019);
    private static readonly Dictionary<string, TechInfo?> NothingFetched = [];
    private static readonly Dictionary<int, int> Counts = new() { [1] = 10, [2] = 8, [3] = 6 };

    private static readonly QualityProfile Profile = QualityProfile.SeriesDefault with
    {
        Qualities = [new(Quality.BluRay720, MaxGiB: 2, LastResortGiB: 3), new(Quality.WebDl1080, MaxGiB: 2, LastResortGiB: 3), new(Quality.WebDl720, MaxGiB: 2)],
    };

    private static SiteTorrent Torrent(string name, double gib, int seeders = 50, string? imdbId = "tt0000001") =>
        new(name, name, (long)(gib * (1L << 30)), seeders, 0, DateTimeOffset.UnixEpoch, imdbId, IsHungarian: false, TorrentFormat.Hd);

    private static SeasonNeed Season(int season, params int[] missing) => new(season, missing.ToHashSet(), IsOver: true, Counts);

    private static SeriesRanker Ranker(SeasonNeed need, params SiteTorrent[] torrents) => new(torrents, Profile, Series, "en", need);

    /// <summary>Those for the first episode.</summary>
    private static string[] Packs(SeasonNeed need, params SiteTorrent[] torrents) => PackRanking(need, torrents).Accepted.Select(c => c.Torrent.Name).ToArray();

    private static Ranking PackRanking(SeasonNeed need, params SiteTorrent[] torrents) =>
        Ranker(need with { Missing = new HashSet<int> { 1 } }, torrents).Rank(packs: true, NothingFetched)[0];

    [Fact]
    public void Of_equal_packs_the_one_with_more_seasons_wins()
    {
        string[] expected =
        [
            "Iron.Meadow.S01.720p.BluRay.HUN.ENG-A",         // The profile's order comes first.
            "Iron.Meadow.COMPLETE.1080p.WEB-DL.HUN.ENG-B",
            "Iron.Meadow.S01-S02.1080p.WEB-DL.HUN.ENG-C",
            "Iron.Meadow.S01.PROPER.1080p.WEB-DL.HUN.ENG-D",
            "Iron.Meadow.S01.1080p.WEB-DL.HUN.ENG-E",
            "Iron.Meadow.S01.1080p.WEB-DL.HUN-F",
        ];
        var torrents = expected.Reverse().Select((name, i) => Torrent(name, 15, seeders: 90 - i)).ToArray();

        Assert.Equal(expected, Packs(Season(1), torrents));
    }

    [Fact]
    public void A_pack_is_judged_by_the_average_size_of_its_episodes()
    {
        // 24 episodes in all, 10 of them in the first season.
        Assert.Single(Packs(Season(1), Torrent("Iron.Meadow.S01-S03.720p.BluRay.HUN", 47)));
        Assert.Single(Packs(Season(1), Torrent("Iron.Meadow.COMPLETE.720p.BluRay.HUN", 47)));
        Assert.Single(Packs(Season(1), Torrent("Iron.Meadow.S01.720p.BluRay.HUN", 19)));
        Assert.Empty(Packs(Season(1), Torrent("Iron.Meadow.S01.720p.BluRay.HUN", 47)));
        Assert.Equal(
            ["Iron.Meadow.S01.720p.WEB-DL.HUN", "Iron.Meadow.S01.720p.BluRay.HUN"], // The bigger one only as a last resort.
            Packs(Season(1), Torrent("Iron.Meadow.S01.720p.BluRay.HUN", 25), Torrent("Iron.Meadow.S01.720p.WEB-DL.HUN", 19)));
    }

    [Fact]
    public void A_pack_counts_for_what_the_order_of_the_site_says()
    {
        // The site has 10 + 8 + 6 episodes in four seasons: 6, 6, 6 and 6.
        var all = new[] { 1, 2, 3 }.SelectMany(season => Enumerable.Range(1, Counts[season]).Select(number => (Season: season, Number: number)));
        var order = new EpisodeOrder("dvd", null, all.Select((e, i) => new OrderedEpisode(i / 6 + 1, i % 6 + 1, e.Season, e.Number)).ToList());
        var ranker = Ranker(
            Season(1, Enumerable.Range(1, 10).ToArray()) with { Order = order },
            Torrent("Iron.Meadow.S01.720p.BluRay.HUN", 11), // 6 episodes, so nearly 2 GiB each.
            Torrent("Iron.Meadow.S02.720p.BluRay.HUN", 13), // More than that.
            Torrent("Iron.Meadow.S02E01-E02.1080p.WEB-DL.HUN", 3),
            Torrent("Iron.Meadow.S01-S02.1080p.WEB-DL.HUN", 15),
            Torrent("Iron.Meadow.S03.720p.BluRay.HUN", 6),
            Torrent("Iron.Meadow.S05.720p.BluRay.HUN", 6));

        var picks = ranker.Pick(packs: true, NothingFetched);
        Assert.Equal(["Iron.Meadow.S01.720p.BluRay.HUN", "Iron.Meadow.S01-S02.1080p.WEB-DL.HUN"], picks.Select(p => p.Name));
        Assert.Equal(["1,2,3,4,5,6", "1,2,3,4,5,6,7,8,9,10"], picks.Select(p => string.Join(',', p.Coverage.Episodes)));
        Assert.Equal([7, 8], ranker.Pick(packs: false, NothingFetched).Single().Coverage.Episodes);
        Assert.Equal(
            [
                ("Iron.Meadow.S01.720p.BluRay.HUN", 1, 6, ""), ("Iron.Meadow.S01-S02.1080p.WEB-DL.HUN", 1, 10, ""), ("Iron.Meadow.S02.720p.BluRay.HUN", 1, 4, ""),
                ("Iron.Meadow.S02E01-E02.1080p.WEB-DL.HUN", 1, 2, ""), ("Iron.Meadow.S03.720p.BluRay.HUN", 2, 6, "WrongSeason"), ("Iron.Meadow.S05.720p.BluRay.HUN", null, 0, "WrongSeason"),
            ],
            ranker.RankAll(NothingFetched).Select(c => (c.Release.Torrent.Name, c.Coverage?.FirstSeason, c.Coverage?.Episodes.Count ?? 0, string.Join(' ', c.Release.Rejections))));
    }

    [Fact]
    public void A_replacement_must_not_have_worse_languages()
    {
        var pack = Torrent("Iron.Meadow.S01.720p.BluRay.HUN", 15);

        Assert.Single(Packs(Season(1) with { MaxLanguageTier = 1 }, pack));
        Assert.Empty(Packs(Season(1) with { MaxLanguageTier = 0 }, pack));
        // Tech info may still show the original audio.
        Assert.Single(PackRanking(Season(1) with { MaxLanguageTier = 0 }, pack).FetchNext);
    }

    [Fact]
    public void Every_missing_episode_gets_its_best_release()
    {
        var ranker = Ranker(
            Season(2, 1, 2, 3, 5),
            Torrent("Iron.Meadow.S02E01.720p.WEB-DL.HUN", 1),
            Torrent("Iron.Meadow.S02E01.1080p.WEB-DL.HUN", 1.5),
            Torrent("Iron.Meadow.S02E02E03.1080p.WEB-DL.HUN", 3.5),
            Torrent("Iron.Meadow.S02E03.720p.WEB-DL.HUN", 1),
            Torrent("Iron.Meadow.S02E04.1080p.WEB-DL.HUN", 1),
            Torrent("Iron.Meadow.S02E05.1080p.WEB-DL.HUN", 9),
            Torrent("Iron.Meadow.S01E05.1080p.WEB-DL.HUN", 1),
            Torrent("Iron.Meadow.S02.1080p.WEB-DL.HUN", 10));

        var picks = ranker.Pick(packs: false, NothingFetched);

        Assert.Equal(["Iron.Meadow.S02E01.1080p.WEB-DL.HUN", "Iron.Meadow.S02E02E03.1080p.WEB-DL.HUN"], picks.Select(p => p.Name));
        Assert.Equal([2, 3], picks[1].Coverage.Episodes);
        Assert.All(picks, p => Assert.Equal((p.Name, 1), (p.TorrentId, p.LanguageTier)));
    }

    [Fact]
    public void An_admin_sees_everything_with_the_reasons()
    {
        var ranker = Ranker(
            Season(2),
            Torrent("Iron.Meadow.S01.720p.BluRay.HUN", 15),
            Torrent("Iron.Meadow.2019.11.12.720p.WEB-DL.HUN", 1),
            Torrent("Other.Meadow.S02.720p.BluRay.HUN", 8, imdbId: "tt0000002"),
            Torrent("Other.Meadow.S02.720p.BluRay.HUN-B", 8, imdbId: null),
            Torrent("Vasrét S02 Extrák 720p", 1),
            Torrent("Iron.Meadow.S02E02.720p.BluRay.HUN", 1),
            Torrent("Iron.Meadow.S02E01.720p.WEB-DL.HUN", 1),
            Torrent("Iron.Meadow.S02E01.720p.BluRay.HUN", 1),
            Torrent("Iron.Meadow.S02.720p.BluRay.HUN", 80),
            Torrent("Iron.Meadow.S01-S03.720p.WEB-DL.HUN", 24, imdbId: null));

        Assert.Equal(
            [
                ("Iron.Meadow.S01-S03.720p.WEB-DL.HUN", "", 1L << 30),
                ("Iron.Meadow.S02E01.720p.BluRay.HUN", "", 1L << 30),
                ("Iron.Meadow.S02E01.720p.WEB-DL.HUN", "", 1L << 30),
                ("Iron.Meadow.S02E02.720p.BluRay.HUN", "", 1L << 30),
                ("Vasrét S02 Extrák 720p", "ExtrasOnly QualityNotAllowed LanguageNotAccepted", null),
                ("Iron.Meadow.S02.720p.BluRay.HUN", "TooLarge", 10L << 30),
                ("Iron.Meadow.S01.720p.BluRay.HUN", "WrongSeason", 3L << 29),
                ("Iron.Meadow.2019.11.12.720p.WEB-DL.HUN", "WrongSeason", null),
                ("Other.Meadow.S02.720p.BluRay.HUN", "WrongMovie", 1L << 30),
                ("Other.Meadow.S02.720p.BluRay.HUN-B", "WrongMovie", 1L << 30),
            ],
            ranker.RankAll(NothingFetched).Select(c => (c.Release.Torrent.Name, string.Join(' ', c.Release.Rejections), c.BytesPerEpisode)));
        Assert.Equal("Iron.Meadow.S02.720p.BluRay.HUN", ranker.OfThisSeason.First().Name);
        Assert.Equal(5, ranker.OfThisSeason.Count());
    }
}
