using Hopparr.Server;
using Xunit;

namespace Hopparr.Tests;

public class AppConfigTests
{
    [Fact]
    public void Lists_everything_that_is_wrong_at_once()
    {
        var error = Assert.Throws<ConfigurationException>(() => AppConfig.Read(name => name switch
        {
            "HOPPARR_JELLYFIN_URL" => "jellyfin:8096",
            "HOPPARR_DATA_PATH" => "/does/not/exist",
            "HOPPARR_TMDB_KEY" => "tmdb-key",
            _ => null,
        }));

        Assert.Contains("HOPPARR_SECRET is missing", error.Message);
        Assert.Contains("HOPPARR_QBITTORRENT_API_KEY is missing", error.Message);
        Assert.Contains("HOPPARR_TVDB_KEY is missing", error.Message);
        Assert.Contains("HOPPARR_SERIES_PATH is missing", error.Message);
        Assert.Contains("HOPPARR_JELLYFIN_URL is not an http(s) address", error.Message);
        Assert.Contains("/does/not/exist does not exist", error.Message);
        Assert.DoesNotContain("HOPPARR_TMDB_KEY", error.Message);
    }
}
