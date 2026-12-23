using Hopparr.Server.Releases;
using Xunit;

namespace Hopparr.Tests.Releases;

public class ReleaseNameTests
{
    [Theory]
    [InlineData("Iron.Meadow.2024.1080p.AMZN.WEB-DL.DDP5.1.Atmos.H.264.HUN.ENG-GRP", Quality.WebDl1080)]
    [InlineData("Iron.Meadow.2024.720p.WEB.h264-GRP", Quality.WebDl720)]
    [InlineData("Iron.Meadow.2024.1080p.WEBRip.x264.HUN-GRP", Quality.WebRip1080)]
    [InlineData("Iron.Meadow.2024.1080p.WEB-DLRip.x264.HunSub-GRP", Quality.WebRip1080)]
    [InlineData("Iron.Meadow.2024.1080p.UHD.BluRay.DDP.7.1.DoVi.HDR10+.HUN.x265-GRP", Quality.BluRay1080)]
    [InlineData("Iron.Meadow.2024.1080p.BluRay.HEVC.HUN-GRP", Quality.BluRay1080)]
    [InlineData("Iron.Meadow.2024.READ.NFO.720p.BluRay.DD5.1.x264.HUN-GRP", Quality.BluRay720)]
    [InlineData("Iron.Meadow.2024.4K.BluRay.x265.HUN-GRP", Quality.BluRay2160)]
    [InlineData("Iron.Meadow.2024.1080p.BluRay.REMUX.AVC.TrueHD.Atmos.7.1.HuN-GRP", Quality.Remux1080)]
    [InlineData("Iron.Meadow.2024.REMUX.2160p.UHD.BluRay.TrueHD.7.1.HDR.HEVC.HuN-GRP", Quality.Remux2160)]
    [InlineData("Iron.Meadow.2024.BD50.AVC.TrueHD.HUN-GRP", Quality.BluRayDisc)]
    [InlineData("Iron.Meadow.2024.UHD.BD50.2160p.HDR10.DV.DTSHD.7.1.HUN.x265-GRP", Quality.BluRayDisc)]
    [InlineData("Iron.Meadow.2024.Repack.BD25.Hybrid.AVC.x264.HUN-GRP", Quality.BluRayDisc)]
    [InlineData("Iron.Meadow.2024.1080p.Blu-ray.AVC.DTS-HD.MA.5.1-GRP", Quality.BluRayDisc)]
    [InlineData("Iron.Meadow.2024.CUSTOM.HUN.PAL.DVD9-GRP", Quality.DvdDisc)]
    [InlineData("Iron.Meadow.1969.PROPER.HUN.DVDRip.XviD-GRP", Quality.Sd)]
    [InlineData("Iron.Meadow.1969.Hybrid.1080p.HDTV.AAC2.0.x264.Hun-GRP", Quality.Hdtv1080)]
    [InlineData("Iron.Meadow.2024.2160p.HDTV.H.265.HUN-GRP", Quality.Hdtv2160)]
    [InlineData("Iron.Meadow.2024.1080p.HDCAM.x264-GRP", Quality.Cam)]
    [InlineData("Iron.Meadow.2024.CAMRip.HUN-GRP", Quality.Cam)]
    [InlineData("Iron.Meadow.2024.720p.HDTS.x264.HUN-GRP", Quality.Telesync)]
    [InlineData("Iron.Meadow.2024.TS.XviD.HUN-GRP", Quality.Telesync)]
    [InlineData("Iron.Meadow.2024.TC.XviD.HUN-GRP", Quality.Telecine)]
    [InlineData("Iron.Meadow.2024.DVDSCR.XviD.HUN-GRP", Quality.Screener)]
    [InlineData("Iron.Meadow.2024.WORKPRINT.XviD-GRP", Quality.Workprint)]
    [InlineData("Iron.Meadow.2024.BluRay.x264.HUN-GRP", Quality.Unknown)]
    [InlineData("Vasrét 1080i", Quality.Hdtv1080)]
    [InlineData("Vasrét BD50", Quality.BluRayDisc)]
    [InlineData("Vasrét", Quality.Unknown)]
    // Title words and years that look like tags.
    [InlineData("Meadow.Runner.2049.2017.2160p.WEB-DL.HUN-GRP", Quality.WebDl2160)]
    [InlineData("The.Cam.2018.1080p.WEB-DL.H.264-GRP", Quality.WebDl1080)]
    [InlineData("Web.of.the.Workprint.2019.720p.BluRay.x264-GRP", Quality.BluRay720)]
    [InlineData("2012.1080p.BluRay.x264-GRP", Quality.BluRay1080)]
    public void ReadsQuality(string name, Quality expected)
    {
        var release = ReleaseName.Parse(name);
        Assert.Equal(expected, QualityResolver.Resolve(release.Source, release.Resolution));
    }

    [Theory]
    [InlineData("Iron.Meadow.2024.1080p.WEB-DL.HUN.ENG-GRP", "hu en", "")]
    [InlineData("Iron.Meadow.2024.1080p.BluRay.x264.HuN-GRP", "hu", "")]
    [InlineData("Iron.Meadow.2024.1080p.BluRay.x264.Hun-GRP", "hu", "")]
    [InlineData("Iron.Meadow.2024.TS.x264.HUNDUB-GRP", "hu", "")]
    [InlineData("Iron.Meadow.2024.WEB-DLRip.x264.HunSub-GRP", "", "hu")]
    [InlineData("Iron.Meadow.2024.1080p.WEB-DL.ENG.Hun.Sub-GRP", "en", "hu")]
    [InlineData("Iron.Meadow.2024.German.DL.1080p.BluRay.x264-GRP", "de", "")]
    [InlineData("The.Hun.2024.1080p.WEB-DL.H.264-GRP", "", "")]
    [InlineData("The Hun 720p", "", "")]
    [InlineData("The.Good.German.2006.1080p.BluRay.x264.HUN-GRP", "hu", "")]
    public void ReadsLanguages(string name, string audio, string subtitles)
    {
        var release = ReleaseName.Parse(name);
        Assert.Equal(audio.Split(' ', StringSplitOptions.RemoveEmptyEntries), release.AudioLanguages);
        Assert.Equal(subtitles.Split(' ', StringSplitOptions.RemoveEmptyEntries), release.SubtitleLanguages);
    }

    [Theory]
    [InlineData("Iron.Meadow.2024.German.DL.1080p.BluRay.x264-GRP", true)]
    [InlineData("Iron.Meadow.2024.1080p.WEB-DL.HUN.DUAL-GRP", true)]
    [InlineData("Iron.Meadow.2024.1080p.WEB-DL.HUN-GRP", false)]
    public void WebDlIsNotDualLanguage(string name, bool expected) =>
        Assert.Equal(expected, ReleaseName.Parse(name).IsDualLanguage);

    [Theory]
    [InlineData("Iron.Meadow.2024.PROPER.720p.BluRay.x264-GRP", true, false)]
    [InlineData("Iron.Meadow.2024.Repack.1080p.WEB-DL-GRP", true, false)]
    [InlineData("Iron.Meadow.2024.1080p.BluRay.x264.RERiP-GRP", true, false)]
    [InlineData("Proper.Extras.2024.1080p.BluRay.x264-GRP", false, false)]
    [InlineData("Iron.Meadow.2024.1080p.Special.Features.Blu-ray.AVC-GRP", false, true)]
    public void ReadsProperAndExtras(string name, bool isProper, bool isExtras)
    {
        var release = ReleaseName.Parse(name);
        Assert.Equal((isProper, isExtras), (release.IsProper, release.IsExtras));
    }

    [Theory]
    [InlineData(3840, 1606, 2160)]
    [InlineData(1920, 804, 1080)]
    [InlineData(1440, 1080, 1080)]
    [InlineData(1280, 536, 720)]
    [InlineData(1482, 620, 720)]
    [InlineData(960, 720, 720)]
    [InlineData(1024, 576, 480)]
    [InlineData(720, 302, 480)]
    [InlineData(1920, null, 1080)]
    [InlineData(null, null, null)]
    public void CroppedVideoKeepsItsResolution(int? width, int? height, int? expected) =>
        Assert.Equal(expected, QualityResolver.ResolutionOf(width, height));
}
