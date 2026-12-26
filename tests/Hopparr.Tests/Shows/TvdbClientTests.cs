using Hopparr.Server.Alerts;
using Hopparr.Server.Movies;
using Hopparr.Server.Shows;
using Xunit;

namespace Hopparr.Tests.Shows;

public sealed class TvdbClientTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly TestServer server = new();

    private FakeTvdb Tvdb => server.Services.Tvdb;
    private TvdbClient Client => server.Get<TvdbClient>();

    public ValueTask DisposeAsync() => server.DisposeAsync();

    private static FakeSeries Tower(int id = 7) => new(id, "The Tower", "tt0000007")
    {
        Titles = { ["hun"] = "A torony", ["eng"] = "The Tower" },
        Overviews = { ["hun"] = "Magyarul.", ["eng"] = "In English." },
    };

    [Fact]
    public async Task Reads_a_series_once()
    {
        Tvdb.Add(Tower() with { AirsTime = "00:00" })
            .With(0, 1, "2021-08-01")
            .With(2, 2, null, "season").With(2, 1, "2026-12-22")
            .With(1, 1, "2021-08-31").With(1, 2, "2021-09-07", "midseason").With(1, 3, "2021-12-07", "season");

        var details = (await Client.GetSeriesAsync(7, default))!;
        var calls = Tvdb.Requests.Count;
        await Client.GetSeriesAsync(7, default);

        Assert.Equal(
            new Series(7, "tt0000007", "A torony", "The Tower", "The Tower", "en", 2021, "https://artworks.thetvdb.com/poster.jpg"),
            details.Series);
        Assert.Equal((false, "Magyarul.", "In English."), (details.HasEnded, details.HungarianOverview, details.EnglishOverview));
        // Midnight in New York is 4 or 5 o'clock UTC.
        Assert.Equal(
            [
                new Episode(1, 1, "Episode 1", new DateTimeOffset(2021, 8, 31, 4, 0, 0, TimeSpan.Zero), 40, IsFinale: false),
                new Episode(1, 2, "Episode 2", new DateTimeOffset(2021, 9, 7, 4, 0, 0, TimeSpan.Zero), 40, IsFinale: false),
                new Episode(1, 3, "Episode 3", new DateTimeOffset(2021, 12, 7, 5, 0, 0, TimeSpan.Zero), 40, IsFinale: true),
                new Episode(2, 1, "Episode 1", new DateTimeOffset(2026, 12, 22, 5, 0, 0, TimeSpan.Zero), 40, IsFinale: false),
                new Episode(2, 2, "Episode 2", null, 40, IsFinale: true),
            ],
            details.Episodes.Select(e => e with { Id = 0 }));
        Assert.True(details.IsOver(1, Now));
        Assert.False(details.IsOver(2, Now));
        Assert.Equal(calls, Tvdb.Requests.Count);
        Assert.Null(await Client.GetSeriesAsync(8, default));
    }

    [Fact]
    public async Task Reads_every_page_of_episodes()
    {
        Tvdb.PageSize = 2;
        Tvdb.Add(Tower() with { Status = "Ended" }).With(1, 1, "2021-08-31").With(1, 2, "2021-09-07").With(1, 3, "2021-09-14").With(1, 4, "2021-09-21").With(1, 5, "2021-09-28");

        var details = (await Client.GetSeriesAsync(7, default))!;

        Assert.Equal([1, 2, 3, 4, 5], details.Episodes.Select(e => e.Number));
        Assert.True(details.HasEnded);
    }

    [Fact]
    public async Task Reads_the_other_orders_only_when_asked_and_once()
    {
        Tvdb.PageSize = 2;
        var tower = Tvdb.Add(Tower()).With(0, 1, "2021-08-01").With(1, 1, "2021-08-31").With(1, 2, "2021-09-07").With(1, 3, "2021-09-14").With(2, 1, "2022-09-14");
        tower.WithOrder("alternate", "In parts", 2, 2).WithOrder("dvd", null, 3, 1).WithOrder("absolute", null, 4);
        tower.Orders["regional"] = (null, []);
        // Two episodes with the same number, and one that is a special here.
        tower.Orders["altdvd"] = (null, [tower.Episodes[0] with { seasonNumber = 1, number = 5 }, tower.Episodes[1] with { number = 2 }, tower.Episodes[2], tower.Episodes[3]]);
        var details = (await Client.GetSeriesAsync(7, default))!;
        Assert.DoesNotContain(Tvdb.Requests, r => r.Contains("/episodes/") && !r.Contains("/default"));

        var orders = await Client.GetOrdersAsync(details, default);
        var calls = Tvdb.Requests.Count;
        await Client.GetOrdersAsync(details, default);

        // The DVD order numbers them like the default one.
        Assert.Equal([("alternate", "In parts"), ("altdvd", null)], orders.Select(o => (o.Type, o.Name)));
        Assert.Equal([new OrderedEpisode(1, 1, 1, 1), new(1, 2, 1, 2), new(2, 1, 1, 3), new(2, 2, 2, 1)], orders[0].Episodes);
        Assert.Equal([new OrderedEpisode(1, 3, 1, 3), new(1, 5, null, null)], orders[1].Episodes);
        Assert.Equal(calls, Tvdb.Requests.Count);
    }

    [Fact]
    public async Task Tmdb_fills_in_missing_Hungarian_texts()
    {
        server.Services.HungarianTexts["tt0000001"] = ("A tmdb címe", "A tmdb leírása.");
        server.Services.HungarianTexts["tt0000002"] = ("A tmdb címe", "A tmdb leírása.");
        Tvdb.Add(new FakeSeries(1, "Tower", "tt0000001"));
        Tvdb.Add(new FakeSeries(2, "Tower", "tt0000002") { Titles = { ["hun"] = "A torony" } });
        Tvdb.Add(new FakeSeries(3, "Tower", "tt0000003"));
        Tvdb.Add(new FakeSeries(4, "Tower", null));

        Assert.Equal(("A tmdb címe", "A tmdb leírása."), await TextsAsync(1));
        Assert.Equal(("A torony", "A tmdb leírása."), await TextsAsync(2));
        Assert.Equal(("Tower", null), await TextsAsync(3));
        Assert.Equal(3, server.Services.Calls.Count(c => c == "api.themoviedb.org"));
        Assert.Equal(("Tower", null), await TextsAsync(4));
        Assert.Equal(3, server.Services.Calls.Count(c => c == "api.themoviedb.org"));

        async Task<(string, string?)> TextsAsync(int id)
        {
            var details = (await Client.GetSeriesAsync(id, default))!;
            return (details.Series.HungarianTitle, details.HungarianOverview);
        }
    }

    [Theory]
    [InlineData("kor", "ko")]
    [InlineData("hun", "hu")]
    [InlineData("zho", "zh")]
    [InlineData("zhtw", "zh")]
    [InlineData("nor", "no")]
    [InlineData("deu", "de")]
    public async Task Languages_get_the_short_code(string tvdb, string expected)
    {
        Tvdb.Add(Tower() with { Language = tvdb });

        Assert.Equal(expected, (await Client.GetSeriesAsync(7, default))!.Series.OriginalLanguage);
    }

    [Fact]
    public async Task The_year_that_tells_titles_apart_is_not_part_of_the_title()
    {
        Tvdb.Add(new FakeSeries(1, "塔", null) { Titles = { ["eng"] = "The Tower (2020)" } });
        Tvdb.Add(new FakeSeries(2, "1899", null));

        Assert.Equal("The Tower", (await Client.GetSeriesAsync(1, default))!.Series.EnglishTitle);
        Assert.Equal("1899", (await Client.GetSeriesAsync(2, default))!.Series.EnglishTitle);
    }

    [Fact]
    public async Task Searches_in_both_languages()
    {
        Tvdb.Add(Tower());
        Tvdb.Add(new FakeSeries(8, "塔 torony", null) { Titles = { ["eng"] = "Tower Two" } });
        Tvdb.Add(new FakeSeries(9, "Torony, unannounced", null) { FirstAired = null });
        Tvdb.Add(new FakeSeries(10, "The Torony Podcast", null) { Network = null });

        var hungarian = await Client.SearchAsync("torony", Language.Hungarian, default);
        var english = await Client.SearchAsync("torony", Language.English, default);

        Assert.Equal(
            [
                new SeriesHit(7, "tt0000007", "A torony", "The Tower", 2021, new DateOnly(2021, 8, 31), "Magyarul.", "https://artworks.thetvdb.com/poster_t.jpg"),
                new SeriesHit(8, null, "塔 torony", "塔 torony", 2021, new DateOnly(2021, 8, 31), null, "https://artworks.thetvdb.com/poster_t.jpg"),
            ],
            hungarian);
        Assert.Equal([("The Tower", "In English."), ("Tower Two", null)], english.Select(h => (h.Title, h.Overview)));

        var asked = Tvdb.Requests.Count;
        Assert.Equal(hungarian, await Client.SearchAsync("Torony ", Language.Hungarian, default));
        Assert.Equal(asked, Tvdb.Requests.Count);
    }

    [Fact]
    public async Task Finds_a_series_by_its_IMDb_ID()
    {
        Tvdb.Add(Tower());

        Assert.Equal(7, await Client.FindAsync("tt0000007", default));
        Assert.Null(await Client.FindAsync("tt0000008", default));
    }

    [Fact]
    public async Task Logs_in_once_and_again_when_the_token_expires()
    {
        Tvdb.Add(Tower());
        await Task.WhenAll(Client.FindAsync("tt0000007", default), Client.FindAsync("tt0000007", default));
        Assert.Equal(1, Tvdb.Logins);

        Tvdb.ExpireToken();

        Assert.Equal(7, await Client.FindAsync("tt0000007", default));
        Assert.Equal(3, Tvdb.Logins);
        Assert.Equal(1, Tvdb.Requests.Count(r => r == "/v4/login") - 1);
        Assert.Empty(await server.AlertsAsync());
    }

    [Fact]
    public async Task A_refused_key_is_alerted_and_never_shown()
    {
        Tvdb.RefusesLogin = true;

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Client.FindAsync("tt0000007", default));

        Assert.DoesNotContain("tvdb-key", error.ToString());
        var alert = Assert.Single(await server.AlertsAsync());
        Assert.Contains("TVDB", alert);
        Assert.DoesNotContain("tvdb-key", alert);
        Assert.Equal(ServiceStatus.Refused, server.Get<Hopparr.Server.Storage.StatusStore>().Get<ServiceStatus>("TVDB"));
    }

    [Theory]
    [InlineData("00:00", "usa", "2026-12-22 05:00")]  // On nCore at 05:03 UTC.
    [InlineData("21:00", "usa", "2026-12-23 02:00")]
    [InlineData("20:00", "hun", "2026-12-22 19:00")]
    [InlineData("17:00", "kor", "2026-12-22 08:00")]
    [InlineData("9:00 PM", "gbr", "2026-12-22 21:00")]
    [InlineData(null, "jpn", "2026-12-21 15:00")]
    [InlineData("", "deu", "2026-12-21 23:00")]
    [InlineData("20:00", "xyz", "2026-12-22 20:00")]
    [InlineData("20:00", null, "2026-12-22 20:00")]
    public void Air_times_are_local_to_the_country(string? time, string? country, string utc) =>
        Assert.Equal(DateTimeOffset.Parse(utc + "Z"), AirTime.At(new DateOnly(2026, 12, 22), time, country));
}
