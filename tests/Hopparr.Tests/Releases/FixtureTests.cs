using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Xunit;
using Xunit.Abstractions;

namespace Hopparr.Tests.Releases;

/// <summary>Runs only where the private nCore samples exist. Refers to them by ID, because their content may not be published.</summary>
public partial class FixtureTests(ITestOutputHelper output)
{
    private static string FixtureDirectory([CallerFilePath] string thisFile = "") =>
        Path.Combine(Path.GetDirectoryName(thisFile)!, "../../../.private/fixtures");

    private sealed class FixtureTheoryAttribute : TheoryAttribute
    {
        public FixtureTheoryAttribute()
        {
            if (!Directory.Exists(FixtureDirectory())) Skip = "Private nCore samples are not on this machine.";
        }
    }

    [FixtureTheory]
    [InlineData("dune2",
        "3726460:Sd 3726265:WebDl1080 3726264:WebDl720 3739740:BluRay2160 3726266:WebDl2160 3740288:BluRay1080 " +
        "3739283:Remux2160 3739124:Remux1080 3724036:Sd 3726470:WebDl2160 4087234:BluRayDisc 4105292:BluRayDisc " +
        "3851788:BluRay1080 3739338:BluRayDisc 3749558:DvdDisc 3749931:Sd")]
    [InlineData("oppenheimer",
        "3644485:Sd 3645754:BluRay720 3645755:BluRay1080 3638521:Sd 3645759:Remux2160 3986526:BluRay1080 " +
        "3986527:BluRay2160 3644513:WebDl2160 3645756:Remux1080 3640193:BluRay1080 3647377:DvdDisc " +
        "3665691:BluRayDisc 3640142:Sd 4152180:BluRayDisc 3637486:BluRayDisc 3640171:BluRay720")]
    [InlineData("a-tanu",
        "3086835:Hdtv1080 3086837:Sd 3086836:Hdtv720 2225191:Hdtv720 2225192:Sd 1904589:Sd 2988475:Hdtv1080 " +
        "913930:Sd 124722:DvdDisc 940192:DvdDisc")]
    [InlineData("parasite",
        "3082924:Sd 3082788:BluRay720 3082789:BluRay1080 2972081:Sd 3089971:BluRay720 4236342:BluRay1080 " +
        "3210115:BluRay2160 3418659:Remux2160 3031339:DvdDisc 4100365:BluRayDisc 3089970:BluRay1080 " +
        "3082757:Remux1080 3082759:Remux2160")]
    public void ReadsQualityOfRealNames(string search, string expected)
    {
        var ranking = ReleaseRanker.Rank(
            Torrents(search), QualityProfile.Default, new MovieQuery(null, null, "", 0), "en",
            new Dictionary<string, TechInfo?>());
        Assert.Equal(
            expected.Split(' ').Order(),
            ranking.Rejected.Select(c => $"{c.Torrent.Id}:{c.Quality}").Order());
    }

    [FixtureTheory]
    [InlineData("dune2", "tt15239678", "en", "3740288 3726265", "3740288")]
    [InlineData("oppenheimer", "tt15398776", "en", "3645755 3645754", "")]
    [InlineData("a-tanu", "tt0065067", "hu", "3086835 2988475", "")]
    [InlineData("parasite", "tt6751668", "ko", "3082789 4236342", "3082789 4236342 3089970 3082788 3089971")]
    public void PicksFromRealSearches(
        string search, string imdbId, string originalLanguage, string firstTwo, string expectedFetches)
    {
        var torrents = Torrents(search);
        var techInfo = new Dictionary<string, TechInfo?>();
        Ranking ranking;
        while (true)
        {
            ranking = ReleaseRanker.Rank(
                torrents, QualityProfile.Default, new MovieQuery(imdbId, null, "", 0), originalLanguage, techInfo);
            if (ranking.FetchNext.Count == 0) break;
            var next = ranking.FetchNext[0].Id;
            techInfo.Add(next, TechInfoFromNfo.GetValueOrDefault(next));
        }

        foreach (var c in ranking.Accepted.Concat(ranking.Rejected))
            output.WriteLine(
                $"{c.Torrent.Name} | {c.Torrent.SizeBytes / (double)(1L << 30):F2} GiB | {c.Torrent.Seeders} | {c.Quality} | " +
                $"{string.Join('+', c.AudioLanguages)} | tier {c.LanguageTier} | {string.Join(' ', c.Rejections)}");
        Assert.Equal(firstTwo.Split(' '), ranking.Accepted.Take(2).Select(c => c.Torrent.Id));
        Assert.Equal(expectedFetches.Split(' ', StringSplitOptions.RemoveEmptyEntries), techInfo.Keys);
    }

    /// <summary>Read by hand from the NFO samples of the torrents the default profile asks about.</summary>
    private static readonly Dictionary<string, TechInfo> TechInfoFromNfo = new()
    {
        ["3740288"] = new(new HashSet<string> { "en", "hu" }, new HashSet<string> { "en", "hu" }, 1920, 804),
        ["3082788"] = new(new HashSet<string> { "hu", "ko" }, new HashSet<string> { "hu", "en" }, 1280, 536),
    };

    private static List<SiteTorrent> Torrents(string search) =>
        Row().Matches(File.ReadAllText(Path.Combine(FixtureDirectory(), $"search-{search}.html")))
            .Select(row => new SiteTorrent(
                row.Groups["id"].Value,
                WebUtility.HtmlDecode(row.Groups["name"].Value),
                (long)(double.Parse(row.Groups["size"].Value, CultureInfo.InvariantCulture)
                    * (row.Groups["unit"].Value == "GiB" ? 1L << 30 : 1L << 20)),
                int.Parse(row.Groups["seeders"].Value, CultureInfo.InvariantCulture),
                0,
                DateTimeOffset.UnixEpoch,
                row.Groups["imdb"].Value,
                row.Groups["category"].Value.EndsWith("_hun", StringComparison.Ordinal),
                row.Groups["category"].Value switch
                {
                    ['d', 'v', 'd', ..] => TorrentFormat.DvdImage,
                    ['h', 'd', ..] => TorrentFormat.Hd,
                    _ => TorrentFormat.Sd,
                }))
            .ToList();

    [GeneratedRegex("""
        class="box_torrent".*?tipus=(?<category>\w+).*?details&(amp;)?id=(?<id>\d+)"[^>]*title="(?<name>[^"]*)".*?(?<imdb>tt\d+).*?box_meret2">(?<size>[\d.]+) (?<unit>\w+)<.*?box_s2"><a[^>]*>(?<seeders>\d+)
        """, RegexOptions.Singleline)]
    private static partial Regex Row();
}
