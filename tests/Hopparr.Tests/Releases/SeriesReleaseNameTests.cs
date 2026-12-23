using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Xunit;

namespace Hopparr.Tests.Releases;

public class SeriesReleaseNameTests
{
    [Theory]
    [InlineData("Iron.Meadow.S06E05.1080p.DSNP.WEB-DL.DDP5.1.H.264.HUN.ENG-GRP", "S6 E5")]
    [InlineData("Vasrét S06E02", "S6 E2")]
    [InlineData("Iron_Meadow_S1E2_720p", "S1 E2")]
    [InlineData("Iron.Meadow.S01.E02.720p", "S1 E2")]
    [InlineData("Iron.Meadow.S01E01E02.720p", "S1 E1 2")]
    [InlineData("Iron.Meadow.S01E01E02E03.720p", "S1 E1 2 3")]
    [InlineData("Iron.Meadow.S01E01-E03.720p", "S1 E1 2 3")]
    [InlineData("Iron.Meadow.S01E01-03.720p", "S1 E1 2 3")]
    [InlineData("Iron.Meadow.S01E01-S01E03.720p", "S1 E1 2 3")]
    [InlineData("Iron.Meadow.S01E05-720p.WEB", "S1 E5")]
    [InlineData("The.Bold.Meadow.S40E173.720p", "S40 E173")]
    [InlineData("Iron.Meadow.S01.720p.BluRay.x264-GRP", "S1")]
    [InlineData("12.12.12.S01.720p.ATVP.WEB-DL", "S1")]
    [InlineData("A II. vasrét a magasból S04", "S4")]
    [InlineData("Iron.Meadow.S01-S05.COMPLETE.720p.BluRay", "S1-5")]
    [InlineData("Iron.Meadow.S01-05.720p.BluRay", "S1-5")]
    [InlineData("Vasrét S01 - S03 1080p", "S1-3")]
    [InlineData("Iron.Meadow.S01S02.720p", "S1-2")]
    [InlineData("Iron.Meadow.S01+S03.720p", null)]
    [InlineData("Iron Meadow - The Complete 1st Season 2008 Blu-ray AVC DTS-HD MA 5.1 - GRP", "S1")]
    [InlineData("Iron Meadow - The Complete 5th and Final Season [ 4 BD ] 2012-2013 Blu-ray AVC", "S5")]
    [InlineData("Iron Meadow Season 2 1080p", "S2")]
    [InlineData("Iron Meadow Seasons 1-3 1080p", "S1-3")]
    [InlineData("Vasrét 3. évad", "S3")]
    [InlineData("Vasrét 3.évad 720p", "S3")]
    [InlineData("Vasrét 1-3. évad", "S1-3")]
    [InlineData("Iron.Meadow.COMPLETE.BDRIP.x264.Hun.Eng-GRP", "all")]
    [InlineData("Iron.Meadow.Complete.720p.WEB-DL", "all")]
    [InlineData("Iron Meadow The Complete Series 1080p", "all")]
    // The name does not tell.
    [InlineData("Iron.Meadow.1080p.BluRay.x264-GRP", null)]
    [InlineData("The.Complete.Guide.to.Meadows.1080p.WEB-DL", null)]
    [InlineData("Iron Meadow - The Complete First Season DVD9", null)]
    // Specials and extras.
    [InlineData("Iron.Meadow.S03E00.Summer.in.the.Meadow.1080p", null)]
    [InlineData("Iron.Meadow.S00E05.1080p", null)]
    [InlineData("Iron.Meadow.S00.1080p", null)]
    [InlineData("Iron.Meadow.Bonus.COMPLETE.720p.BluRay", null)]
    [InlineData("Iron.Meadow.Bonus.Disk.BDRIP", null)]
    [InlineData("Vasrét S01 Extrák 720p", null)]
    // Only a part of the season, or of two.
    [InlineData("Iron.Meadow.S05.Part.1.1080p", null)]
    [InlineData("Iron.Meadow.S04.Vol.2.1080p", null)]
    [InlineData("Iron.Meadow.S05A.1080p", null)]
    [InlineData("Iron.Meadow.S01D02.COMPLETE.BLURAY", null)]
    [InlineData("Vasrét 3. évad 1-8. rész", null)]
    [InlineData("Iron.Meadow.S01E09-S02E03.720p", null)]
    // Daily shows and absolute numbers.
    [InlineData("Vasrét között 2009.11.12.", null)]
    [InlineData("Futball.Szuperkupa.2026.12.22.TVGO.WEB-DL.720p", null)]
    [InlineData("Rozália E123", null)]
    public void Reads_what_it_covers(string name, string? expected)
    {
        var coverage = SeriesReleaseName.Parse(name).Coverage;
        var text = coverage switch
        {
            null => null,
            { IsPack: false } => $"S{coverage.FirstSeason} E{string.Join(' ', coverage.Episodes)}",
            { FirstSeason: null } => "all",
            _ when coverage.FirstSeason == coverage.LastSeason => $"S{coverage.FirstSeason}",
            _ => $"S{coverage.FirstSeason}-{coverage.LastSeason}",
        };
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData("Iron.Meadow.S01.AMZN.WEB-DL.AAC2.0.H264.HuN.EnG-GRP", ReleaseSource.WebDl, null, "hu en")]
    [InlineData("Iron.Meadow.S06E05.1080p.WEB.H264-GRP", ReleaseSource.WebDl, 1080, "")]
    [InlineData("Iron.Meadow.S06E05.HUN.720p.WEB-DL-GRP", ReleaseSource.WebDl, 720, "hu")]
    [InlineData("Iron.Meadow.S01.German.DL.1080p.BluRay.x264-GRP", ReleaseSource.BluRay, 1080, "de")]
    [InlineData("Iron.Meadow.S01.1080p.BluRay.REMUX.AVC.HUN-GRP", ReleaseSource.Remux, 1080, "hu")]
    // The year belongs to the series or to the discs.
    [InlineData("Iron.Meadow.2019.S01E02.720p.HDTV.x264-GRP", ReleaseSource.Tv, 720, "")]
    [InlineData("Iron Meadow - The Complete 1st Season 2008 Blu-ray AVC DTS-HD MA 5.1", ReleaseSource.BluRayDisc, null, "")]
    [InlineData("Iron.Meadow.S01.COMPLETE.BLURAY-GRP", ReleaseSource.BluRayDisc, null, "")]
    [InlineData("Iron.Meadow.S01-S05.COMPLETE.BluRay.1080p.x264.HUN-GRP", ReleaseSource.BluRay, 1080, "hu")]
    [InlineData("Iron.Meadow.COMPLETE.BluRay.1080p.x264.HUN-GRP", ReleaseSource.BluRay, 1080, "hu")]
    // Words of the series' or the episode's title.
    [InlineData("The.German.Cam.S01.1080p.WEB-DL.H.264-GRP", ReleaseSource.WebDl, 1080, "")]
    [InlineData("The.Hun.S01E03.The.English.Cam.1080p.WEB-DL.H.264-GRP", ReleaseSource.WebDl, 1080, "")]
    [InlineData("The Hun S01E03", ReleaseSource.Unknown, null, "")]
    [InlineData("The.Dual.Workprint.1080p.WEB-DL.H.264-GRP", ReleaseSource.WebDl, 1080, "")]
    public void Reads_the_tags(string name, ReleaseSource source, int? resolution, string audio)
    {
        var release = SeriesReleaseName.Parse(name).Release;
        Assert.Equal((source, resolution, audio), (release.Source, release.Resolution, string.Join(' ', release.AudioLanguages)));
        Assert.False(release.IsExtras);
    }

    [Theory]
    [InlineData("Iron.Meadow.S06E05.REPACK.2160p.WEB-DL-GRP", true, false)]
    [InlineData("Iron.Meadow.S01.PROPER.720p.WEB-DL-GRP", true, false)]
    [InlineData("Extras.S01.720p.WEB-DL-GRP", false, false)]
    [InlineData("Iron.Meadow.S01E05.The.Extras.720p.WEB-DL-GRP", false, false)]
    [InlineData("Vasrét S01 Extrák 720p", false, true)]
    [InlineData("Iron.Meadow.Bonus.COMPLETE.720p.BluRay.x264-GRP", false, true)]
    [InlineData("Iron.Meadow.Bonus.Disk.BDRIP.x264-GRP", false, true)]
    public void Reads_proper_and_extras(string name, bool isProper, bool isExtras)
    {
        var release = SeriesReleaseName.Parse(name).Release;
        Assert.Equal((isProper, isExtras), (release.IsProper, release.IsExtras));
    }

    [Theory]
    [InlineData("Vasret.S01E02.720p", true)]
    [InlineData("Iron.Meadow.2019.S01.720p", true)]
    [InlineData("Iron Meadow - The Complete 1st Season", true)]
    [InlineData("Iron.Meadow.1080p.WEB-DL", true)]
    [InlineData("Vasrét", true)]
    [InlineData("鉄の草原.S01", true)]
    [InlineData("Iron.Meadow.1999.S01.720p", false)]
    [InlineData("Iron.Meadow.US.S01.720p", false)]
    [InlineData("The.Iron.Meadow.S01.720p", false)]
    [InlineData("Iron.S01.Meadow", false)]
    public void Is_named_after_a_series(string name, bool expected) =>
        Assert.Equal(expected, SeriesReleaseName.Parse(name).IsNamedAfter(new SeriesQuery(null, "Vasrét", "Iron Meadow", "鉄の草原", 2019)));
}
