using Hopparr.Server.Sites;
using Hopparr.Server.Sites.NCore;
using Xunit;

namespace Hopparr.Tests.NCore;

public class FixtureTests
{
    [FixtureTheory]
    [InlineData("search-dune2", 16, "tt15239678")]
    [InlineData("search-oppenheimer", 16, "tt15398776")]
    [InlineData("search-a-tanu", 10, "tt0065067")]
    [InlineData("search-parasite", 13, "tt6751668")]
    public void Every_row_of_a_movie_search_is_read(string page, int count, string imdbId)
    {
        var torrents = NCorePages.Movies(Fixtures.Page(page));

        Assert.Equal(count, torrents.Count);
        Assert.Equal(count, torrents.DistinctBy(t => t.Id).Count());
        Assert.All(torrents, t => Assert.Equal(imdbId, t.ImdbId));
        Assert.All(torrents, t => Assert.True(t.SizeBytes > 500_000_000 && t.Name != ""));
    }

    [FixtureFact]
    public void An_empty_search_is_empty() => Assert.Empty(NCorePages.Movies(Fixtures.Page("search-none")));

    [FixtureFact]
    public void Only_movies_are_taken_from_a_mixed_list()
    {
        var torrents = NCorePages.Movies(Fixtures.Page("list-default"));

        Assert.Equal(7, torrents.Count);
        Assert.All(torrents, t => Assert.True(t.IsHungarian));
        Assert.Equal(4, torrents.Count(t => t.Format == TorrentFormat.Hd));
    }

    [FixtureFact]
    public void The_passkey_and_the_next_page_are_found()
    {
        Assert.Equal(new string('0', 32), NCorePages.Passkey(Fixtures.Page("list-default")));
        Assert.True(NCorePages.HasPage(Fixtures.Page("list-default"), 2));
        Assert.False(NCorePages.HasPage(Fixtures.Page("search-dune2"), 2));
    }

    [FixtureFact]
    public void A_torrent_without_nfo_has_no_text() => Assert.Null(NCorePages.NfoText(Fixtures.Page("ajax-nfo-124722")));

    // Expected values were written down by reading each NFO.
    [FixtureTheory]
    [InlineData("1904589", "hu", "", 640, 272)]
    [InlineData("2225191", "hu", "", 1280, 544)]
    [InlineData("2972081", "ko", "en zh", 720, 302)]
    [InlineData("2988475", "hu", "hu", 1920, 1080)]
    [InlineData("3031339", "hu ko", "hu", null, null)]
    [InlineData("3082788", "hu ko", "en hu", 1280, 536)]
    [InlineData("3082924", "hu", "en hu", 720, 302)]
    // Known miss: also has hu, en, es and fr subtitles, but says so only in an English sentence.
    [InlineData("3086835", "hu", "", 1920, 806)]
    [InlineData("3638521", "en", "en hu", 720, 406)]
    [InlineData("3644485", "hu", "hu", 720, 404)]
    [InlineData("3645754", "en hu", "en hu", 1280, 720)]
    [InlineData("3645759", "en hu", "en hu", 3840, 2160)]
    [InlineData("3724036", "en", "hu", 720, 302)]
    [InlineData("3726265", "en hu", "en hu", 1920, 800)]
    [InlineData("3726460", "hu", "en hu", 720, 300)]
    [InlineData("3726470", "en hu", "en hu", 3840, 1606)]
    [InlineData("3739124", "en hu", "en hu", 1920, 1080)]
    [InlineData("3739740", "en hu", "en hu", 3840, 1608)]
    [InlineData("3740288", "en hu", "en hu", 1920, 804)]
    [InlineData("3749558", "cs en hu sk", "cs en hu sk", 720, 576)]
    [InlineData("3851788", "de en", "de en", 1920, 808)]
    [InlineData("3986526", "en hu", "en hu", 1920, 1080)]
    [InlineData("4087234", "en hu", "en hu", 3840, 2160)]
    [InlineData("4100365", "hu ko", "hu", 1920, 1080)]
    public void Tech_info_matches_what_a_person_reads(string id, string audio, string subtitles, int? width, int? height)
    {
        var info = TechInfoParser.Parse(NCorePages.NfoText(Fixtures.Page($"ajax-nfo-{id}"))!);

        Assert.Equal(
            (audio, subtitles, width, height),
            (string.Join(' ', info.AudioLanguages.Order()), string.Join(' ', info.SubtitleLanguages.Order()), info.VideoWidth, info.VideoHeight));
    }
}
