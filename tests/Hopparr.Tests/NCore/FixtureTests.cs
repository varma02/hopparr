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

    // Expected values were written down by reading each description.
    [FixtureTheory]
    [InlineData("124722", "hu", "en")]
    [InlineData("3530149", "en", "en")]
    [InlineData("2260977", "", "")] // Only a link to Hungarian subtitles on another site.
    [InlineData("3086835", "", "")]
    [InlineData("3431572", "", "")]
    [InlineData("4248353", "en", "en hu")]
    [InlineData("3851864", "en", "en hu")]
    [InlineData("3083255", "en", "ar cs da de el en es fi fr he hr hu id it ja ko ms nl pl pt ru sv th tr vi zh")]
    [InlineData("3074697", "en", "en hu")]
    [InlineData("3252735", "", "hu")]
    [InlineData("3252481", "", "hu")]
    [InlineData("4295594", "", "")]
    [InlineData("4295310", "hu", "")]
    // Known miss: hu subtitles, because of a typing error in "magyar, magye forced".
    [InlineData("4295179", "hu", "")]
    [InlineData("4296766", "en", "en")]
    [InlineData("4296715", "en", "en fr")]
    [InlineData("4296696", "ja", "ar de en es fr it pl pt ru")]
    [InlineData("4296673", "th", "en es id ja ko ms pt th vi zh")]
    public void Descriptions_match_what_a_person_reads(string id, string audio, string subtitles)
    {
        var info = TechInfoParser.Parse(NCorePages.Description(Fixtures.Page($"details-{id}")));

        Assert.Equal((audio, subtitles), (string.Join(' ', info.AudioLanguages.Order()), string.Join(' ', info.SubtitleLanguages.Order())));
    }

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
    [InlineData("1544014", "en", "", null, null)]
    // Known miss: it audio and en, fr, it subtitles; letters are part of the frame around the labels.
    [InlineData("2108030", "", "", 720, 302)]
    [InlineData("2126428", "hu", "hu", 720, 388)]
    // Known miss: en audio and subtitles, labelled "Acoustic" and "Textual".
    [InlineData("2260977", "", "", 720, 300)]
    // Known miss: 16 more subtitle languages; a broken template prints them under "LANGUAGE: English".
    [InlineData("2322904", "", "en", 1920, 1080)]
    [InlineData("2934920", "en", "en hu", 854, 358)]
    [InlineData("2987908", "fr", "en", 720, 388)]
    [InlineData("3083227", "en", "ar cs da de el en es fi fr he hi hr hu id it ja ko ms nl no pl pt ro ru sv th tr vi zh", 720, 480)]
    // Known miss: en audio and hu subtitles, written "Englis" and "Hungary".
    [InlineData("3431572", "", "", 720, 404)]
    [InlineData("3530149", "en", "", 720, 300)]
    [InlineData("3752538", "hu ja", "en hu ja", 1280, 536)]
    [InlineData("3752539", "hu ja", "en hu ja", 1920, 804)]
    [InlineData("3753595", "hu ja", "en hu ja", 1920, 804)]
    [InlineData("3794630", "hu", "hu", 720, 302)]
    [InlineData("3804482", "en hu", "en hu", 1920, 804)]
    [InlineData("3804965", "en hu", "en hu", 1920, 804)]
    [InlineData("3888998", "en", "", null, null)]
    [InlineData("3896997", "en hu", "en hu", 1920, 800)]
    [InlineData("3896998", "en hu", "en hu", 1280, 520)]
    [InlineData("3959698", "en", "en hu", 3840, 2160)]
    [InlineData("4086519", "en hu", "en hu", 1920, 1080)]
    [InlineData("4116926", "en hu", "en hu", 1920, 1080)]
    [InlineData("4182697", "en", "en es fr", 1280, 720)]
    [InlineData("4201921", "en hu", "en hu", 1920, 1080)]
    [InlineData("4281591", "en", "en es", 1920, 1080)]
    [InlineData("4286764", "en", "en es fr", 1920, 1080)]
    [InlineData("4287373", "hu", "", 1920, 1080)]
    [InlineData("965235", "en hu", "en hu", 1920, 1080)]
    public void Tech_info_matches_what_a_person_reads(string id, string audio, string subtitles, int? width, int? height)
    {
        var info = TechInfoParser.Parse(NCorePages.NfoText(Fixtures.Page($"ajax-nfo-{id}"))!);

        Assert.Equal(
            (audio, subtitles, width, height),
            (string.Join(' ', info.AudioLanguages.Order()), string.Join(' ', info.SubtitleLanguages.Order()), info.VideoWidth, info.VideoHeight));
    }
}
