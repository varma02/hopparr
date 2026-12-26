using Hopparr.Server.Api;
using Hopparr.Server.Library;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Shows;

/// <summary>The site numbers the seasons by another of TVDB's orders than Hopparr, which always uses the default one.</summary>
public sealed class EpisodeOrderTests : SeasonScenario
{
    /// <summary>One long season on TVDB, in two parts on the site.</summary>
    private void HasOneSeasonInTwoParts()
    {
        HasSeasons(18);
        Series.WithOrder("alternate", "Parts", 10, 8);
        AddPart("one", 1, 10);
        AddPart("two", 2, 8);
    }

    /// <summary>As with a series that TVDB has in the seasons in which it aired, and the site in the parts of a streaming service.</summary>
    private void HasShiftedSeasons(params int[] parts)
    {
        HasSeasons(15, 16, 10);
        Series.WithOrder("dvd", null, 20, 21).WithOrder("alternate", "Parts", 13, 9, 8, 8, 10);
        foreach (var part in parts) AddPart($"part {part}", part, new[] { 13, 9, 8, 8, 10 }[part - 1]);
    }

    [Fact]
    public async Task Two_packs_of_the_site_make_one_season()
    {
        HasOneSeasonInTwoParts();

        var request = await RequestAsync(1);

        Assert.Equal([("one", "1-10"), ("two", "11-18")], request.Downloads.Select(d => (d.Name.Contains("S01") ? "one" : "two", $"{d.Episodes[0]}-{d.Episodes[^1]}")));
        Complete("one");
        Complete("two");
        await PassAsync();
        Assert.Equal((RequestStatus.Ready, 18), (Find(request).Status, Links().Length));
        Assert.Equal(["S01E01 one", "S01E10 one", "S01E11 two", "S01E18 two"], Links().Where(l => l[4..6] is "01" or "10" or "11" or "18"));
        Assert.Equal([request.Season], (await Server.Seasons.GetSeriesAsync(Id, default)).Seasons.Select(s => s.Facts.Season));
        Assert.Empty(await Server.AlertsAsync());
    }

    [Fact]
    public async Task What_the_site_lacks_of_a_season_is_still_missing()
    {
        HasOneSeasonInTwoParts();
        Server.Site.Remove("one");

        var request = await RequestAsync(1);
        Complete("two");
        await PassAsync();

        Assert.Equal((RequestStatus.NotFound, "S01E11 two", 8), (Find(request).Status, Links()[0], Links().Length));
    }

    [Fact]
    public async Task Shifted_seasons_come_from_the_parts_of_several_packs()
    {
        HasShiftedSeasons(1, 2, 3, 4, 5);

        var second = await RequestAsync(2);
        Assert.Equal(["1-7", "8-15", "16-16"], second.Downloads.Select(d => $"{d.Episodes[0]}-{d.Episodes[^1]}"));
        Assert.Equal((7, 8, 1), (Videos("part 2"), Videos("part 3"), Videos("part 4")));
        foreach (var part in new[] { "part 2", "part 3", "part 4" }) Complete(part);
        await PassAsync();
        Assert.Equal((RequestStatus.Ready, 16), (Find(second).Status, Links().Length));
        Assert.Equal(["S02E01 part 2", "S02E07 part 2", "S02E08 part 3", "S02E16 part 4"], Links().Where(l => l[4..6] is "01" or "07" or "08" or "16"));
        Assert.EndsWith("s02e03.mkv", TargetOf("S02E01"));

        // The rest of a pack that is there already belongs to the season before.
        var first = await RequestAsync(1);
        Assert.Equal(9, Videos("part 2"));
        Complete("part 1");
        Complete("part 2");
        await PassAsync();
        Assert.Equal((RequestStatus.Ready, 31), (Find(first).Status, Links().Length));
        Assert.EndsWith("s02e02.mkv", TargetOf("S01E15"));
    }

    /// <summary>The first two parts are another cut, with episodes that the default order does not have at all.</summary>
    [Fact]
    public async Task Parts_without_a_counterpart_are_not_taken_for_a_season_with_the_same_number()
    {
        HasSeasons(6, 8, 4);
        Series.WithOrder("alternate", "Parts", 6, 4, 4, 4);
        var order = Series.Orders["alternate"].Episodes;
        order.RemoveAll(e => e.seasonNumber == 1);
        for (var i = 0; i < order.Count; i++) order[i] = order[i] with { seasonNumber = order[i].seasonNumber + 1 };
        order.InsertRange(0, from season in new[] { 1, 2 } from number in Enumerable.Range(1, 5) select new FakeEpisode(9000 + season * 10 + number, season, number, "Other cut", "2020-06-01", 40, null));
        foreach (var part in new[] { 1, 2 }) AddPart($"part {part}", part, 5);
        foreach (var part in new[] { 3, 4, 5 }) AddPart($"part {part}", part, 4);

        var requests = await RequestAsync([1, 2]);

        Assert.Equal((RequestStatus.NotFound, 0), (requests[0].Status, requests[0].Downloads.Count));
        Assert.Equal(["1-4", "5-8"], requests[1].Downloads.Select(d => $"{d.Episodes[0]}-{d.Episodes[^1]}"));
        Assert.False(HasTorrent("part 1") || HasTorrent("part 2"));
        Assert.Equal([5, 5, 4, 4, 4], (await Server.Seasons.GetEpisodeOrderAsync(Id, default)).Orders[1].Seasons.Select(s => s.Episodes));
        // A pack with everything has all 22 of them.
        AddParts("all", 1, 5, 5, 4, 4, 4);
        var all = (await Server.Seasons.SearchReleasesAsync(Id, 2, null, default)).Single(f => f.Candidate.Release.Torrent.Id == "all").Candidate;
        Assert.Equal((8, (15L << 30) / 22), (all.Coverage!.Episodes.Count, all.BytesPerEpisode));
    }

    [Fact]
    public async Task A_pack_with_every_season_is_used_for_one_and_then_for_another()
    {
        HasShiftedSeasons(1, 2, 3, 4, 5);
        foreach (var part in new[] { 1, 2, 3, 4, 5 }) Server.Site.Remove($"part {part}");
        AddParts("all", 1, 13, 9, 8, 8, 10);

        var second = await RequestAsync(2);
        Assert.Equal(("all", 16), (Assert.Single(second.Downloads).Name.Contains("S01-S05") ? "all" : "", Videos("all")));
        Complete("all");
        await PassAsync();
        var third = await RequestAsync(3);
        Assert.Equal((1, 26), (Server.Services.Torrents.Count, Videos("all")));
        Complete("all");
        await PassAsync();

        Assert.Equal((RequestStatus.Ready, 26), (Find(third).Status, Links().Length));
        Assert.EndsWith("s04e02.mkv", TargetOf("S03E01"));
    }

    [Fact]
    public async Task Single_episodes_are_translated_too()
    {
        HasOneSeasonInTwoParts();
        Server.Site.Remove("two");
        AddEpisode("e3", 2, 3);

        var request = await RequestAsync(1);
        Assert.Equal(13, request.Downloads[^1].Episodes.Single());
        Complete("e3");
        await PassAsync();

        Assert.Equal(["S01E13 e3"], Links());
    }

    [Fact]
    public async Task Without_an_order_that_fits_nothing_is_translated()
    {
        HasSeasons(6, 6);
        Series.WithOrder("alternate", "Parts", 4, 8);
        AddPart("two", 2, 6);
        AddPart("three", 3, 6);

        var request = await RequestAsync(2);
        Complete("two");
        await PassAsync();

        Assert.Equal((RequestStatus.Ready, 6), (Find(request).Status, Links().Length));
        Assert.EndsWith("s02e01.mkv", TargetOf("S02E01"));
    }

    [Theory]
    [InlineData(2, true)] // A season that TVDB does not know yet
    [InlineData(1, false)] // or a mistake in a name.
    public async Task Little_evidence_changes_nothing(int uploads, bool isNew)
    {
        HasSeasons(6, 6);
        Series.WithOrder("dvd", null, 4, 4, 4);
        AddPart("two", 2, 6);
        for (var i = 0; i < uploads; i++)
            Server.Site.Add(Imdb, $"odd {i}", $"The.Show.S03.{Tags}-{i}", uploadedAt: isNew ? Server.Clock.GetUtcNow().AddDays(-2) : null);

        await RequestAsync(2);
        Complete("two");
        await PassAsync();

        Assert.Equal(6, Links().Length);
        Assert.EndsWith("s02e01.mkv", TargetOf("S02E01"));
        Assert.DoesNotContain(Server.Services.Tvdb.Requests, r => r.Contains("/episodes/dvd"));
    }

    [Fact]
    public async Task A_new_part_is_known_at_once_when_TVDB_has_new_episodes_too()
    {
        var today = Server.Clock.GetUtcNow();
        for (var number = 1; number <= 6; number++) HasEpisode(1, number, number <= 3 ? "2025-01-01" : $"{today.AddDays(-2):yyyy-MM-dd}");
        Series.WithOrder("alternate", "Parts", 3, 3);
        AddPart("one", 1, 3, today.AddDays(-300));
        AddPart("two", 2, 3, today.AddDays(-1));

        var request = await RequestAsync(1);

        Assert.Equal(2, request.Downloads.Count);
    }

    [Fact]
    public async Task A_part_that_is_over_comes_as_a_pack_while_the_season_goes_on()
    {
        for (var number = 1; number <= 6; number++) HasEpisode(1, number, number <= 3 ? "2025-01-01" : null);
        Series.WithOrder("alternate", "Parts", 3, 3);
        AddPart("one", 1, 3);
        AddPart("two", 2, 3); // Nobody can have it yet.

        var request = await RequestAsync(1);

        Assert.Equal([1, 2, 3], Assert.Single(request.Downloads).Episodes);
    }

    [Fact]
    public async Task Packs_of_the_parts_replace_single_episodes_once_the_season_is_over()
    {
        var today = Server.Clock.GetUtcNow();
        for (var number = 1; number <= 4; number++) HasEpisode(1, number, $"{today.AddDays(number - 6):yyyy-MM-dd}", number == 4 ? "season" : null);
        Series.WithOrder("alternate", "Parts", 2, 2);
        for (var number = 1; number <= 4; number++) AddEpisode($"e{number}", (number + 1) / 2, (number + 1) % 2 + 1);
        var request = await RequestAsync(1);
        foreach (var number in new[] { 1, 2, 3, 4 }) Complete($"e{number}");
        await PassAsync();
        Assert.Equal(["S01E01 e1", "S01E02 e2", "S01E03 e3", "S01E04 e4"], Links());

        AddPart("one", 1, 2);
        AddPart("two", 2, 2);
        await Server.PassAsync(TimeSpan.FromHours(7));
        Complete("one");
        Complete("two");
        await PassAsync();

        Assert.Equal(["S01E01 one", "S01E02 one", "S01E03 two", "S01E04 two"], Links());
        Assert.Equal(RequestStatus.Ready, Find(request).Status);
    }

    [Fact]
    public async Task A_file_whose_number_the_order_lacks_is_left_out()
    {
        HasOneSeasonInTwoParts();
        Server.Services.Contents["two"] = [.. Server.Services.Contents["two"], (FileOf("two", 2, 9), 100), (FileOf("two", 3, 1), 100)];

        await RequestAsync(1);
        Complete("one");
        Complete("two");
        await PassAsync();

        Assert.Equal(18, Links().Length);
    }

    [Fact]
    public async Task An_admin_sees_for_which_episodes_a_release_counts()
    {
        HasShiftedSeasons(1, 2, 3, 4, 5);

        var found = await Server.Seasons.SearchReleasesAsync(Id, 2, null, default);

        Assert.Equal(["part 2: 1-7", "part 3: 8-15", "part 4: 16-16"],
            found.Where(f => f.Candidate.Release.Rejections.Count == 0).Select(f => $"{f.Candidate.Release.Torrent.Id}: {f.Candidate.Coverage!.Episodes[0]}-{f.Candidate.Coverage.Episodes[^1]}"));
        var second = found.Single(f => f.Candidate.Release.Torrent.Id == "part 2").Candidate;
        Assert.Equal((2, 2, (3L << 30) / 9), (second.Coverage!.FirstSeason, second.Coverage.LastSeason, second.BytesPerEpisode));
        Assert.Equal([RejectionReason.WrongSeason], found.Single(f => f.Candidate.Release.Torrent.Id == "part 5").Candidate.Release.Rejections);

        var chosen = await Server.Seasons.DownloadAsync(Id, new DownloadSeriesRelease(1, "part 2", $"The.Show.S02.{Tags}"), Admin, default);
        Assert.Equal([14, 15], chosen.Downloads.Single(d => d.IsChosen).Episodes);
        Assert.Equal(2, Videos("part 2"));
    }

    [Fact]
    public async Task A_running_download_keeps_the_order_that_it_was_picked_with()
    {
        HasOneSeasonInTwoParts();
        var request = await RequestAsync(1);

        Assert.Equal("default", (await Server.Seasons.ChooseEpisodeOrderAsync(Id, "default", default)).Choice);
        await Server.RestartAsync();
        Complete("one");
        Complete("two");
        await PassAsync();

        Assert.Equal((RequestStatus.Ready, 18), (Find(request).Status, Links().Length));
        Assert.EndsWith("s02e08.mkv", TargetOf("S01E18"));
    }

    [Fact]
    public async Task An_admins_choice_counts_without_evidence_and_after_a_restart()
    {
        HasSeasons(18);
        Series.WithOrder("alternate", "Parts", 10, 8);
        AddParts("one", 1, 10);
        AddParts("two", 2, 8);
        var request = await RequestAsync(1);
        Complete("one");
        await PassAsync();
        Assert.Equal((RequestStatus.NotFound, "default"), (Find(request).Status, (await Server.Seasons.GetEpisodeOrderAsync(Id, default)).Automatic));

        // The request goes on by itself, also with what seemed to lack episodes.
        await Server.Seasons.ChooseEpisodeOrderAsync(Id, "alternate", default);
        await Server.RestartAsync();
        await PassAsync();
        Complete("two");
        await PassAsync();
        Assert.Equal((RequestStatus.Ready, 18), (Find(request).Status, Links().Length));
        Assert.Equal("alternate", (await Server.Seasons.GetEpisodeOrderAsync(Id, default)).Choice);
        await Assert.ThrowsAsync<ApiException>(() => Server.Seasons.ChooseEpisodeOrderAsync(Id, "dvd", default));
    }

    [Fact]
    public async Task The_same_release_can_be_picked_again_in_the_right_order()
    {
        HasShiftedSeasons(1, 2, 3, 4, 5);
        await Server.Seasons.ChooseEpisodeOrderAsync(Id, "default", default);
        var request = await RequestAsync(2);
        Complete("part 2");
        await PassAsync();
        Assert.EndsWith("s02e01.mkv", TargetOf("S02E01"));

        await Server.Seasons.ChooseEpisodeOrderAsync(Id, null, default);
        Assert.EndsWith("s02e01.mkv", TargetOf("S02E01"));
        await Server.Seasons.DownloadAsync(Id, new DownloadSeriesRelease(2, "part 2", $"The.Show.S02.{Tags}"), Admin, default);
        await PassAsync();

        Assert.EndsWith("s02e03.mkv", TargetOf("S02E01"));
        Assert.True(HasTorrent("part 2"));
        Assert.Equal([9, 7], Find(request).Downloads.OfType<SeasonRelease>().Where(d => d.TorrentId == "part 2").Select(d => d.Links.Count + (d.Order is null ? 7 : 0)));
    }

    [Fact]
    public async Task Automatic_says_what_it_means_and_the_seasons_of_the_site_are_remembered()
    {
        HasOneSeasonInTwoParts();
        Series.Orders["absolute"] = (null, Series.Episodes);
        Series.Orders["regional"] = (null, []);
        Series.Orders["dvd"] = (null, Series.Episodes);

        var setting = await Server.Seasons.GetEpisodeOrderAsync(Id, default);

        Assert.Equal((null, "alternate"), (setting.Choice, setting.Automatic));
        Assert.Equal([("default", null, "18"), ("alternate", "Parts", "10 8")], setting.Orders.Select(o => (o.Type, o.Name, string.Join(' ', o.Seasons.Select(s => s.Episodes)))));
        Server.Site.Failure = new SiteLoginRequiredException("ncore");
        await Server.RestartAsync();
        Assert.Equal("alternate", (await Server.Seasons.GetEpisodeOrderAsync(Id, default)).Automatic);
        Assert.Equal(1, Server.Site.Searches);
    }

    [Fact]
    public async Task The_setting_can_be_seen_while_the_site_does_not_answer()
    {
        HasOneSeasonInTwoParts();
        Server.Site.Failure = new SiteLoginRequiredException("ncore");

        var setting = await Server.Seasons.GetEpisodeOrderAsync(Id, default);

        Assert.Equal((null, null, 2), (setting.Choice, setting.Automatic, setting.Orders.Count));
    }

    [Fact]
    public async Task Without_another_order_there_is_nothing_to_choose_and_the_site_is_not_asked()
    {
        Assert.Single((await Server.Seasons.GetEpisodeOrderAsync(Id, default)).Orders);
        Assert.Equal(0, Server.Site.Searches);
    }

    [Fact]
    public async Task Of_two_orders_that_fit_equally_well_none_is_guessed()
    {
        HasOneSeasonInTwoParts();
        Series.WithOrder("dvd", null, 9, 9);
        Assert.Equal("default", (await Server.Seasons.GetEpisodeOrderAsync(Id, default)).Automatic);
    }

    [Fact]
    public async Task The_order_with_the_fewest_other_seasons_fits_best()
    {
        HasOneSeasonInTwoParts();
        Series.WithOrder("dvd", null, 6, 6, 6);
        Assert.Equal("alternate", (await Server.Seasons.GetEpisodeOrderAsync(Id, default)).Automatic);
    }

    [Fact]
    public async Task Files_of_any_torrent_are_suggested_in_the_numbers_of_the_library()
    {
        HasOneSeasonInTwoParts();
        var foreign = new FakeTorrent("abc", Server.Folders.Downloads) { Name = "The.Show.S02" };
        Server.Services.Torrents.Add(foreign);
        foreach (var name in new[] { "a.s02e03.mkv", "b.s02e09.mkv", "c.e01.mkv" }) Server.AddFile(foreign, name);

        Assert.Equal([(1, 13), (null, null), (1, 11)], await SuggestAsync(Id));
        Assert.Equal([(2, 3), (2, 9), (2, 1)], await SuggestAsync(null));

        async Task<(int?, int?)[]> SuggestAsync(int? id) =>
            (await Server.Seasons.GetVideosAsync("abc", id, default)).OrderBy(v => v.Path, StringComparer.Ordinal).Select(v => (v.Season, v.Episode)).ToArray();
    }

    [Fact]
    public async Task The_scan_reads_the_names_of_downloads_in_the_order_of_the_site()
    {
        HasOneSeasonInTwoParts();
        await RequestAsync(1);
        Complete("one");
        Complete("two");
        await PassAsync();
        Assert.Empty(await Server.ScanAsync());

        // When the admin says that the site uses the default order, the second part is in the wrong season.
        await Server.Seasons.ChooseEpisodeOrderAsync(Id, "default", default);
        Assert.Equal(ReportProblem.WrongTitle, Assert.Single(await Server.ScanAsync()).Report.Problem);
    }

    [Fact]
    public async Task A_fix_brings_missing_episodes_from_the_right_part()
    {
        HasOneSeasonInTwoParts();
        for (var number = 1; number <= 12; number++) AddBySonarr(1, number, isLink: true);
        var report = Assert.Single(await Server.ScanAsync());
        Assert.Equal((ReportProblem.MissingEpisodes, 6), (report.Report.Problem, report.Finding!.Numbers.Count));

        await Server.FixAsync(OldVersions.Keep, report);

        Assert.Equal([13, 14, 15, 16, 17, 18], Assert.Single(Store.GetBySeries(Id).Single().Downloads).Episodes);
        Assert.True(HasTorrent("two"));
    }

    private void HasSeasons(params int[] sizes)
    {
        foreach (var (i, size) in sizes.Index())
            for (var number = 1; number <= size; number++) HasEpisode(i + 1, number, $"202{i}-03-{number:00}");
    }

    /// <summary>In place of the seasons that the scenario begins with.</summary>
    private void HasEpisode(int season, int number, string? aired, string? finale = null)
    {
        if (Series.Orders.Count == 0 && Series.Episodes.Exists(e => e.aired == "2021-08-01")) Series.Episodes.Clear();
        Series.With(season, number, aired, finale);
    }

    /// <summary>Puts a season on the site as a pack, and once more in a quality that nobody wants.</summary>
    private void AddPart(string id, int season, int episodes, DateTimeOffset? uploadedAt = null)
    {
        AddParts(id, season, [episodes], uploadedAt);
        Server.Site.Add(Imdb, $"{id} old", $"The.Show.S0{season}.DVDRip.x264.HUN-B", uploadedAt: uploadedAt);
    }

    private void AddParts(string id, int first, params int[] sizes) => AddParts(id, first, sizes, null);

    private void AddParts(string id, int first, int[] sizes, DateTimeOffset? uploadedAt)
    {
        var seasons = sizes.Length == 1 ? $"S0{first}" : $"S0{first}-S0{first + sizes.Length - 1}";
        Server.Site.Add(Imdb, id, $"The.Show.{seasons}.{Tags}", gib: 3 * sizes.Length, uploadedAt: uploadedAt);
        Server.Services.Contents[id] = [.. sizes.SelectMany((size, i) => Enumerable.Range(1, size).Select(number => (FileOf(id, first + i, number), 100)))];
    }

    private int Videos(string id) => Wanted(id).Count(name => name.EndsWith(".mkv"));

    /// <param name="episode">Such as "S01E02".</param>
    private string TargetOf(string episode) =>
        LibraryFolder.TargetOf(Directory.GetFiles(Server.Folders.Series, $"*{episode}.mkv", SearchOption.AllDirectories).Single())!;
}
