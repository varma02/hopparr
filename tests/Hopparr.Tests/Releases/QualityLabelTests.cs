using Hopparr.Server.Releases;
using Xunit;

namespace Hopparr.Tests.Releases;

public sealed class QualityLabelTests
{
    [Theory]
    [InlineData("Some.Movie.2020.1080p.BluRay.x264.HUN-A", "BluRay-1080p")]
    [InlineData("Some.Movie.2020.2160p.WEB-DL.HUN-A", "WebDl-2160p")]
    [InlineData("Some.Movie.2020.DVDRip.XviD", "Sd")]
    [InlineData("Some movie", "Version")]
    public void Names_a_version_by_its_quality(string torrentName, string expected) =>
        Assert.Equal(expected, QualityResolver.LabelOf(torrentName));
}
