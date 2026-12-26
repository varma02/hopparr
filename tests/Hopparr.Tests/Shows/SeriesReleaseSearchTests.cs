using Hopparr.Server.Releases;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;
using Xunit;

namespace Hopparr.Tests.Shows;

public sealed class SeriesReleaseSearchTests : IAsyncDisposable
{
    private const string Imdb = "tt0000001";
    private static readonly SeriesDetails Series = new(new Series(7, Imdb, "Vasrét", "Iron Meadow", "Iron Meadow", "en", 2019, null), HasEnded: true, null, null, []);

    private readonly TestServer server = new();

    private SeriesReleaseSearch Search => server.Get<SeriesReleaseSearch>();

    public ValueTask DisposeAsync() => server.DisposeAsync();

    private static SeasonNeed Need(bool isOver, params int[] missing) =>
        new(1, missing.ToHashSet(), isOver, new Dictionary<int, int> { [1] = 10, [2] = 10 });

    [Fact]
    public async Task A_season_that_is_over_gets_a_pack()
    {
        server.Site.Add(Imdb, "pack", "Iron.Meadow.S01-S02.720p.WEB-DL.HUN.ENG", gib: 20);
        server.Site.Add(Imdb, "one", "Iron.Meadow.S01E01.720p.WEB-DL.HUN.ENG", gib: 1);

        var pick = Assert.Single(await Search.FindBestAsync(Series, Need(isOver: true, 1, 2), prefersEpisodes: false, default));

        Assert.Equal(("pack", 1, 2, 0), (pick.TorrentId, pick.Coverage.FirstSeason, pick.Coverage.LastSeason, pick.LanguageTier));
        Assert.Equal(0, server.Site.TechInfoFetches);
    }

    [Theory]
    [InlineData(false, 10)] // Still airing, whatever the pack claims.
    [InlineData(true, 90)]
    public async Task Without_an_acceptable_pack_there_are_single_episodes(bool isOver, double packGiB)
    {
        server.Site.Add(Imdb, "pack", "Iron.Meadow.S01.720p.WEB-DL.HUN.ENG", gib: packGiB);
        server.Site.Add(Imdb, "one", "Iron.Meadow.S01E01.720p.WEB-DL.HUN.ENG", gib: 1);

        var pick = await Search.FindBestAsync(Series, Need(isOver, 1, 2), prefersEpisodes: false, default);

        Assert.Equal("one", Assert.Single(pick).TorrentId);
        Assert.Empty(await Search.FindPacksAsync(Series, Need(isOver, 1, 2), default));
    }

    [Fact]
    public async Task Tech_info_decides_about_releases_without_Hungarian_audio()
    {
        foreach (var episode in new[] { 1, 2 })
        {
            server.Site.Add(Imdb, $"a{episode}", $"Iron.Meadow.S01E0{episode}.1080p.WEB-DL-A", isHungarian: false, gib: 1);
            server.Site.Add(Imdb, $"b{episode}", $"Iron.Meadow.S01E0{episode}.720p.WEB-DL-B", isHungarian: false, gib: 1);
        }
        server.Site.TechInfo["a1"] = new TechInfo(new HashSet<string> { "en" }, new HashSet<string> { "hu" }, 1920, 1080);
        server.Site.TechInfo["b2"] = new TechInfo(new HashSet<string> { "en" }, new HashSet<string> { "hu" }, 1280, 720);

        var pick = await Search.FindBestAsync(Series, Need(isOver: false, 1, 2), prefersEpisodes: false, default);

        Assert.Equal([("a1", 2), ("b2", 2)], pick.Select(p => (p.TorrentId, p.LanguageTier)));
        Assert.Equal(3, server.Site.TechInfoFetches); // Not b1, which cannot be better than a1.
    }

    [Fact]
    public async Task A_search_reads_a_limited_number_of_tech_infos_and_the_next_one_goes_on()
    {
        foreach (var i in Enumerable.Range(1, 30))
            server.Site.Add(Imdb, $"{i}", $"Iron.Meadow.S01E01.1080p.WEB-DL-{i}", isHungarian: false, gib: 1, seeders: 100 - i);
        server.Site.TechInfo["30"] = new TechInfo(new HashSet<string> { "en" }, new HashSet<string> { "hu" }, 1920, 1080);

        Assert.Empty(await Search.FindBestAsync(Series, Need(isOver: false, 1), prefersEpisodes: false, default));
        Assert.Equal(24, server.Site.TechInfoFetches);
    }

    [Fact]
    public async Task Several_seasons_share_one_listing()
    {
        server.Site.Add(Imdb, "one", "Iron.Meadow.S01.720p.WEB-DL.HUN.ENG", gib: 10);
        server.Site.Add(Imdb, "two", "Iron.Meadow.S02.720p.WEB-DL.HUN.ENG", gib: 10);

        await Search.FindBestAsync(Series, Need(isOver: true, 1), prefersEpisodes: false, default);
        var second = await Search.FindBestAsync(Series, Need(isOver: true, 1) with { Season = 2 }, prefersEpisodes: false, default);
        Assert.Equal("two", Assert.Single(second).TorrentId);
        Assert.Equal(1, server.Site.Searches);

        server.Clock.Advance(TimeSpan.FromMinutes(1));
        await Search.FindBestAsync(Series, Need(isOver: true, 1), prefersEpisodes: false, default);
        Assert.Equal(2, server.Site.Searches);
    }

    [Fact]
    public async Task An_admin_finds_everything_also_by_text()
    {
        server.Site.Add(Imdb, "episode", "Iron.Meadow.S01E01.720p.WEB-DL.HUN.ENG", gib: 1);
        server.Site.Add(Imdb, "pack", "Iron.Meadow.S01.720p.WEB-DL.HUN.ENG", gib: 10);
        server.Site.Add("tt0000002", "other", "Meadow.S01.720p.WEB-DL.HUN.ENG", gib: 10);

        var all = await Search.FindAllAsync(Series, Need(isOver: false), null, default);
        Assert.Equal(["pack", "episode"], all.Select(c => c.Release.Torrent.Id));
        Assert.All(all, c => Assert.Empty(c.Release.Rejections));
        Assert.Equal(2, server.Site.TechInfoFetches);

        var byText = await Search.FindAllAsync(Series, Need(isOver: false), "Meadow.S01", default);
        Assert.Equal("Meadow.S01", server.Site.LastText);
        Assert.Equal([RejectionReason.WrongMovie], byText[^1].Release.Rejections);
    }
}
