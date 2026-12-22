using System.Text.Json;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Xunit;

namespace Hopparr.Tests.Releases;

public class ReleaseRankerTests
{
    private static readonly MovieQuery Movie = new("tt0000001", "Vasrét", "Iron Meadow", 2024);
    private static readonly Dictionary<string, TechInfo?> NothingFetched = [];

    /// <summary>Independent of the default profile, which only reflects taste.</summary>
    private static readonly QualityProfile Profile = QualityProfile.Default with
    {
        Qualities =
        [
            new(Quality.BluRay1080, MaxGiB: 25), new(Quality.WebDl1080, MaxGiB: 25), new(Quality.Hdtv1080, MaxGiB: 25),
            new(Quality.WebDl720, MaxGiB: 12),
        ],
    };

    private static SiteTorrent Torrent(
        string name, double gib = 10, int seeders = 50, string? imdbId = "tt0000001", bool hungarian = true,
        TorrentFormat format = TorrentFormat.Hd) =>
        new(name, name, (long)(gib * (1L << 30)), seeders, 0, DateTimeOffset.UnixEpoch, imdbId, hungarian, format);

    private static TechInfo Tech(string audio, string subtitles = "", int? width = null, int? height = null) => new(
        audio.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(),
        subtitles.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(),
        width, height);

    private static Ranking Rank(
        IEnumerable<SiteTorrent> torrents, Dictionary<string, TechInfo?>? techInfo = null,
        QualityProfile? profile = null, MovieQuery? movie = null, string originalLanguage = "en") =>
        ReleaseRanker.Rank(
            torrents, profile ?? Profile, movie ?? Movie, originalLanguage, techInfo ?? NothingFetched);

    [Fact]
    public void OrdersByLanguageThenQualityThenWordsThenProperThenSeeders()
    {
        string[] expected =
        [
            "Iron.Meadow.2024.720p.WEB-DL.x264.HUN.ENG-A",
            "Iron.Meadow.2024.1080p.BluRay.x264.HUN-B",
            "Iron.Meadow.2024.1080p.WEB-DL.Atmos.HUN-C",
            "Iron.Meadow.2024.PROPER.1080p.WEB-DL.HUN-D",
            "Iron.Meadow.2024.1080p.WEB-DL.HUN-E",
            "Iron.Meadow.2024.1080p.WEB-DL.HUN-F",
        ];
        var torrents = expected.Select((name, i) => Torrent(name, seeders: i == 4 ? 90 : 50)).Reverse();
        var profile = Profile with { PreferredWords = ["atmos"] };

        Assert.Equal(expected, Rank(torrents, profile: profile).Accepted.Select(c => c.Torrent.Name));
    }

    [Theory]
    [InlineData("Iron.Meadow.2024.2160p.WEB-DL.HUN-A", 10, 50, RejectionReason.QualityNotAllowed)]
    [InlineData("Iron.Meadow.2024.1080p.HDCAM.HUN-A", 10, 50, RejectionReason.QualityNotAllowed)]
    [InlineData("Iron.Meadow.2024.1080p.WEB-DL.HUN-A", 25.5, 50, RejectionReason.TooLarge)]
    [InlineData("Iron.Meadow.2024.1080p.WEB-DL.HUN-A", 0.5, 50, RejectionReason.TooSmall)]
    [InlineData("Iron.Meadow.2024.1080p.WEB-DL.HUN-A", 10, 0, RejectionReason.TooFewSeeders)]
    [InlineData("Iron.Meadow.2024.1080p.WEB-DL.H.265.HUN-A", 10, 50, RejectionReason.BlockedWord)]
    [InlineData("Iron.Meadow.2024.1080p.Extras.WEB-DL.HUN-A", 10, 50, RejectionReason.ExtrasOnly)]
    public void RejectsWithTheReason(string name, double gib, int seeders, RejectionReason reason)
    {
        var profile = Profile with
        {
            Qualities = [new(Quality.WebDl1080, MinGiB: 1, MaxGiB: 25)],
            BlockedWords = ["H.265"],
        };
        var ranking = Rank([Torrent(name, gib, seeders)], profile: profile);

        Assert.Equal([reason], Assert.Single(ranking.Rejected).Rejections);
        Assert.Empty(ranking.FetchNext);
    }

    [Fact]
    public void TakesAnOversizedReleaseOnlyWhenNothingSmallerFits()
    {
        const string oversized = "Iron.Meadow.2024.1080p.WEB-DL.HUN.ENG-A";
        const string small = "Iron.Meadow.2024.1080p.WEB-DL.HUN-B";
        const string tooLarge = "Iron.Meadow.2024.1080p.WEB-DL.HUN.ENG-C";
        var profile = Profile with { Qualities = [new(Quality.WebDl1080, MaxGiB: 10, LastResortGiB: 12)] };
        SiteTorrent[] large = [Torrent(oversized, gib: 11.4), Torrent(tooLarge, gib: 12.5)];

        Assert.Equal(oversized, Assert.Single(Rank(large, profile: profile).Accepted).Torrent.Name);
        Assert.Equal(
            [small, oversized],
            Rank([.. large, Torrent(small, gib: 8)], profile: profile).Accepted.Select(c => c.Torrent.Name));
    }

    [Fact]
    public void BlockedWordInTheTitleDoesNotReject()
    {
        var profile = Profile with { BlockedWords = ["iron"] };
        Assert.Single(Rank([Torrent("Iron.Meadow.2024.1080p.WEB-DL.HUN-A")], profile: profile).Accepted);
    }

    [Theory]
    [InlineData("tt0000001", "Something.Else.1990.1080p.WEB-DL.HUN-A", true)]
    [InlineData("tt0000002", "Iron.Meadow.2024.1080p.WEB-DL.HUN-A", false)]
    [InlineData(null, "Iron.Meadow.2023.1080p.WEB-DL.HUN-A", true)]
    [InlineData(null, "Vasret.2025.1080p.WEB-DL.HUN-A", true)]
    [InlineData(null, "VASRÉT (2024) 1080p", true)]
    [InlineData(null, "Iron.Meadow.2022.1080p.WEB-DL.HUN-A", false)]
    [InlineData(null, "Iron.Meadow.Returns.2024.1080p.WEB-DL.HUN-A", false)]
    [InlineData(null, "Vasrét 1080p", false)]
    public void MatchesByImdbIdElseByTitleAndYear(string? imdbId, string name, bool isMatch)
    {
        var ranking = Rank([Torrent(name, imdbId: imdbId)]);
        Assert.Equal(isMatch, ranking.Accepted.Count == 1);
        if (!isMatch) Assert.Equal([RejectionReason.WrongMovie], ranking.Rejected[0].Rejections);
    }

    [Fact]
    public void MovieWithoutImdbIdMatchesByTitle()
    {
        var movie = Movie with { ImdbId = null };
        Assert.Single(Rank([Torrent("Iron.Meadow.2024.1080p.WEB-DL.HUN-A")], movie: movie).Accepted);
    }

    [Fact]
    public void TechInfoBeatsTheName()
    {
        const string name = "Iron.Meadow.2024.1080p.WEB-DL.HuN-A";
        var ranking = Rank([Torrent(name)], new() { [name] = Tech("hu en", "hu", 1280, 536) });

        var candidate = Assert.Single(ranking.Accepted);
        Assert.Equal(Quality.WebDl720, candidate.Quality);
        Assert.Equal(["hu", "en"], candidate.AudioLanguages);
        Assert.Equal(["hu"], candidate.SubtitleLanguages);
        Assert.Equal(0, candidate.LanguageTier);
    }

    [Fact]
    public void CategoryDecidesWhenTechInfoListsNoAudio()
    {
        var ranking = Rank([Torrent("Vasrét 1080p")], new() { ["Vasrét 1080p"] = Tech("") });
        Assert.Equal(1, Assert.Single(ranking.Accepted).LanguageTier);
    }

    [Fact]
    public void OtherAudioNeedsHungarianSubtitles()
    {
        const string plain = "Iron.Meadow.2024.1080p.WEB-DL-A";
        const string subtitled = "Iron.Meadow.2024.1080p.WEB-DL.HunSub-A";
        SiteTorrent[] torrents = [Torrent(plain, hungarian: false), Torrent(subtitled, hungarian: false, seeders: 1)];

        var before = Rank(torrents);
        Assert.Equal(2, Assert.Single(before.Accepted).LanguageTier);
        Assert.Equal([RejectionReason.LanguageNotAccepted], Assert.Single(before.Rejected).Rejections);
        Assert.Equal([plain], before.FetchNext.Select(t => t.Name));

        var after = Rank(torrents, new() { [plain] = Tech("en", "en hu") });
        Assert.Equal(plain, after.Accepted[0].Torrent.Name);
    }

    [Fact]
    public void HungarianMovieNeedsNoEnglishAudio()
    {
        var ranking = Rank([Torrent("Iron.Meadow.2024.1080p.WEB-DL.HUN-A")], originalLanguage: "hu");
        Assert.Equal(0, Assert.Single(ranking.Accepted).LanguageTier);
        Assert.Empty(ranking.FetchNext);
    }

    [Theory]
    [InlineData("hu ja", 0)]
    [InlineData("hu en", 1)]
    [InlineData("ja", null)]
    public void OriginalLanguageFollowsTheMovie(string audio, int? tier)
    {
        const string name = "Iron.Meadow.2024.1080p.WEB-DL-A";
        var ranking = Rank([Torrent(name)], new() { [name] = Tech(audio) }, originalLanguage: "ja");
        Assert.Equal(tier, ranking.Accepted.Concat(ranking.Rejected).Single().LanguageTier);
    }

    [Fact]
    public void DualLanguageMeansTheOriginalAudioIsIncluded()
    {
        var ranking = Rank([Torrent("Iron.Meadow.2024.1080p.WEB-DL.HUN.DUAL-A")]);
        Assert.Equal(0, Assert.Single(ranking.Accepted).LanguageTier);
    }

    [Fact]
    public void FetchesOnlyWhatCouldBeatTheBestPick()
    {
        const string bluRay = "Iron.Meadow.2024.1080p.BluRay.x264.HUN-A";
        const string webDl = "Iron.Meadow.2024.1080p.WEB-DL.HUN.ENG-B";
        const string small = "Iron.Meadow.2024.720p.WEB-DL.HUN-C";
        const string ultraHd = "Iron.Meadow.2024.2160p.BluRay.x265.HUN-D";
        SiteTorrent[] torrents = [Torrent(small), Torrent(ultraHd), Torrent(webDl), Torrent(bluRay)];

        var first = Rank(torrents);
        Assert.Equal(webDl, first.Accepted[0].Torrent.Name);
        Assert.Equal([bluRay], first.FetchNext.Select(t => t.Name));

        var withEnglish = Rank(torrents, new() { [bluRay] = Tech("hu en") });
        Assert.Equal(bluRay, withEnglish.Accepted[0].Torrent.Name);
        Assert.Empty(withEnglish.FetchNext);

        var withoutTechInfo = Rank(torrents, new() { [bluRay] = null });
        Assert.Equal(webDl, withoutTechInfo.Accepted[0].Torrent.Name);
        Assert.Empty(withoutTechInfo.FetchNext);
    }

    [Fact]
    public void FetchesUnknownQualityOnlyWhenItsSizeCouldFit()
    {
        const string plain = "Vasrét";
        Assert.Equal([RejectionReason.QualityUnknown], Rank([Torrent(plain)]).Rejected[0].Rejections);
        Assert.Single(Rank([Torrent(plain)]).FetchNext);
        Assert.Empty(Rank([Torrent(plain, gib: 40)]).FetchNext);

        var fetched = Rank([Torrent(plain)], new() { [plain] = Tech("hu", "", 1920, 804) });
        Assert.Equal(Quality.Hdtv1080, Assert.Single(fetched.Accepted).Quality);
    }

    [Theory]
    [InlineData(TorrentFormat.Sd, Quality.Sd)]
    [InlineData(TorrentFormat.DvdImage, Quality.DvdDisc)]
    public void CategoryCompletesAPlainTitle(TorrentFormat format, Quality expected) =>
        Assert.Equal(expected, Rank([Torrent("Vasrét", format: format)]).Rejected[0].Quality);

    [Fact]
    public void ProfileSurvivesJson()
    {
        var json = JsonSerializer.Serialize(QualityProfile.Default);
        Assert.Contains("\"BluRay1080\"", json);
        Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<QualityProfile>(json)));
    }
}
