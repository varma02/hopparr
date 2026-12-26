using System.Net.Http.Json;
using System.Text.Json;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Shows;
using Xunit;
using Xunit.Abstractions;

namespace Hopparr.Tests.Library;

/// <summary>Runs against a real, new Jellyfin, started by tests/live-jellyfin.sh with some videos in /downloads.</summary>
public sealed class JellyfinLiveTests(ITestOutputHelper output)
{
    private const string UrlVariable = "HOPPARR_TEST_JELLYFIN_URL";
    private const string LibraryPath = "/media/series";

    private static readonly Series Show = new(42, "tt1234567", "A sorozat", "The Show", "The Show", "en", 2020, null);

    private readonly SeriesImporter importer = new(new LibraryFolder(LibraryPath, foldersPerItem: 2));

    [LiveFact(UrlVariable, "tests/live-jellyfin.sh")]
    public async Task An_episode_stays_watched_when_the_pack_replaces_it()
    {
        var url = new Uri(Environment.GetEnvironmentVariable(UrlVariable)!);
        using var http = new HttpClient { BaseAddress = url };
        var (key, user) = await SetUpAsync(http);
        var jellyfin = new JellyfinClient(new HttpClient(), url, key, TimeProvider.System);

        foreach (var file in new[] { "Show.S01E01.720p.mkv", "Show.S01E02.720p.mkv", "Show.S01E03.720p.mp4" }) Import(file);
        await jellyfin.ScanEverythingAsync(default);
        var singles = await WaitForAsync(jellyfin, episodes => episodes.Count == 3 && episodes.All(e => IsFrom(e, 720, "eng")));
        Assert.Equal([(1, 1), (1, 2), (1, 3)], singles.Select(e => (e.ParentIndexNumber!.Value, e.IndexNumber!.Value)));

        foreach (var watched in new[] { singles[0], singles[2] })
            (await http.PostAsync($"UserPlayedItems/{watched.Id}?userId={user}", null)).EnsureSuccessStatusCode();
        Assert.Equal([true, false, true], await WatchedAsync());

        foreach (var number in new[] { 1, 2, 3 }) Import($"Show.S01.1080p/Show.S01E0{number}.1080p.mkv");
        await jellyfin.ScanLibraryOfAsync(LibraryPath + "/x", default);
        var pack = await WaitForAsync(jellyfin, episodes => episodes.Count == 3 && episodes.All(e => IsFrom(e, 1080, "hun")));

        Assert.Equal([true, false, true], await WatchedAsync());
        // Only a new file extension makes a new item, which Jellyfin still knows to be watched.
        Assert.Equal([true, true, false], pack.Zip(singles, (now, before) => now.Id == before.Id));

        async Task<IEnumerable<bool>> WatchedAsync()
        {
            var items = await http.GetFromJsonAsync<JsonElement>(
                $"Items?userId={user}&includeItemTypes=Episode&recursive=true&sortBy=ParentIndexNumber,IndexNumber");
            output.WriteLine(items.ToString());
            return items.GetProperty("Items").EnumerateArray().Select(i => i.GetProperty("UserData").GetProperty("Played").GetBoolean());
        }
    }

    private void Import(string download)
    {
        var path = Path.Combine("/downloads", download);
        var file = new TorrentFile(download, path, new FileInfo(path).Length, 1, FilePriority.Normal);
        output.WriteLine($"{importer.Import(Assert.Single(EpisodeContent.Read([file], "Show")), Show, Path.Combine(LibraryPath, SeriesImporter.FolderName(Show)), [])} -> {path}");
    }

    /// <summary>Also that Jellyfin is done with it: in the middle of a scan, a new episode has no number for a moment.</summary>
    private static bool IsFrom(JellyfinEpisode episode, int height, string language) =>
        episode is { ParentIndexNumber: not null, IndexNumber: not null } && episode.MediaSources is [{ MediaStreams: var streams }] && streams.Any(s => s.Height == height) && streams.Any(s => s.Language == language);

    private static async Task<IReadOnlyList<JellyfinEpisode>> WaitForAsync(JellyfinClient jellyfin, Func<IReadOnlyList<JellyfinEpisode>, bool> isDone)
    {
        IReadOnlyList<JellyfinEpisode> episodes = [];
        for (var i = 0; i < 60; i++)
        {
            if ((await jellyfin.GetSeriesAsync(default)).ItemsOf(Show) is [var series])
            {
                Assert.Equal("/media/series/The Show (2020) [imdbid-tt1234567]", series.Path);
                episodes = await jellyfin.GetEpisodesAsync(Guid.Parse(series.Id), default);
                if (isDone(episodes)) return episodes;
            }
            await Task.Delay(1000);
        }
        throw new TimeoutException($"Jellyfin has only {JsonSerializer.Serialize(episodes)}");
    }

    /// <summary>Goes through the first start, and adds the library.</summary>
    /// <returns>An API key and the user's ID.</returns>
    private static async Task<(string Key, string User)> SetUpAsync(HttpClient http)
    {
        const string client = "MediaBrowser Client=\"test\", Device=\"test\", DeviceId=\"test\", Version=\"1\"";
        for (var i = 0; i < 60 && !await IsHealthyAsync(http); i++) await Task.Delay(1000);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", client);
        await PostAsync("Startup/Configuration", new { UICulture = "en-US", MetadataCountryCode = "US", PreferredMetadataLanguage = "en" });
        await http.GetStringAsync("Startup/User");
        await PostAsync("Startup/User", new { Name = "admin", Password = "admin-test" });
        await PostAsync("Startup/Complete", new { });
        var login = await (await PostAsync("Users/AuthenticateByName", new { Username = "admin", Pw = "admin-test" })).Content.ReadFromJsonAsync<JsonElement>();
        http.DefaultRequestHeaders.Remove("Authorization");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"{client}, Token=\"{login.GetProperty("AccessToken")}\"");
        await PostAsync("Library/VirtualFolders?name=Series&collectionType=tvshows", new
        {
            LibraryOptions = new { PathInfos = new[] { new { Path = LibraryPath } }, EnableInternetProviders = false },
        });
        await PostAsync("Auth/Keys?app=hopparr", new { });
        var keys = await http.GetFromJsonAsync<JsonElement>("Auth/Keys");
        return (keys.GetProperty("Items")[0].GetProperty("AccessToken").GetString()!, login.GetProperty("User").GetProperty("Id").GetString()!);

        async Task<HttpResponseMessage> PostAsync(string path, object body) => (await http.PostAsJsonAsync(path, body)).EnsureSuccessStatusCode();
    }

    private static async Task<bool> IsHealthyAsync(HttpClient http)
    {
        try
        {
            return await http.GetStringAsync("health") == "Healthy";
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }
}
