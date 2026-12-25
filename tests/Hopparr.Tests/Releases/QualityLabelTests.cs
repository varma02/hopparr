using Hopparr.Server.Releases;
using Xunit;

namespace Hopparr.Tests.Releases;

public sealed class QualityLabelTests
{
    [Theory]
    [InlineData("Some.Movie.2020.1080p.BluRay.x264.HUN-A", 720, "BluRay-1080p")]
    [InlineData("Some.Movie.2020.2160p.WEB-DL.HUN-A", null, "WebDl-2160p")]
    [InlineData("Some.Movie.2020.DVDRip.XviD", null, "Sd")]
    [InlineData("Some.Movie.2020.BluRay.x264", 720, "BluRay-720p")]
    [InlineData("Some.Movie.2020.BluRay.x264", null, "BluRay")]
    [InlineData("Some.Movie.1080p", null, "1080p")]
    [InlineData("Some movie", 480, "480p")]
    [InlineData("Some movie", null, null)]
    public void Names_a_version_by_its_quality(string torrentName, int? resolution, string? expected) =>
        Assert.Equal(expected, QualityResolver.LabelOf(ReleaseName.Parse(torrentName), resolution));
}
