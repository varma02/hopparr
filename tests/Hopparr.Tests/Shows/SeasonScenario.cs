using Hopparr.Server.Api;
using Hopparr.Server.Shows;
using Hopparr.Server.Storage;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Shows;

/// <summary>
/// A series with two old seasons of three episodes and a third one that airs weekly: its first episode came out 34 hours ago, the
/// next ones follow in 4 and in 11 days.
/// </summary>
public abstract class SeasonScenario : IAsyncLifetime
{
    protected const int Id = 42;
    protected const string Imdb = "tt0000200", Folder = "The Show (2021) [imdbid-tt0000200]", Tags = "720p.WEB-DL.HUN.ENG-A";
    protected static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(10);
    protected static readonly DateTimeOffset SecondAirsAt = new(2026, 1, 15, 2, 0, 0, TimeSpan.Zero), FinaleAirsAt = SecondAirsAt.AddDays(7);

    protected TestServer Server { get; } = new();
    protected FakeSeries Series { get; }
    protected SeasonStore Store => Server.Get<SeasonStore>();

    protected SeasonScenario()
    {
        Series = Server.Services.Tvdb.Add(new FakeSeries(Id, "The Show", Imdb) { Titles = new() { ["hun"] = "A *sorozat*" } });
        foreach (var number in new[] { 1, 2, 3 })
        {
            Series.With(1, number, $"2021-08-0{number}");
            Series.With(2, number, $"2022-08-0{number}");
        }
        Series.With(3, 1, "2026-01-08").With(3, 2, "2026-01-14").With(3, 3, "2026-01-21", finale: "season");
        Server.Services.FindsSeries = true;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => Server.DisposeAsync().AsTask();

    /// <summary>Puts a release with these seasons on the site, 1 GiB per episode, with a folder per season and an NFO.</summary>
    protected void AddPack(string id, int first, int last, int episodes = 3, string tags = Tags, bool isHungarian = true)
    {
        var name = first == last ? $"The.Show.S0{first}.{tags}" : $"The.Show.S0{first}-S0{last}.{tags}";
        Server.Site.Add(Imdb, id, name, isHungarian, gib: (last - first + 1) * 3);
        Server.Services.Contents[id] =
        [
            .. from season in Enumerable.Range(first, last - first + 1)
               from episode in Enumerable.Range(1, episodes)
               select (FileOf(id, season, episode), 100),
            ($"{id}/{name}.nfo", 0),
        ];
    }

    protected void AddEpisode(string id, int season, int episode, string tags = Tags, bool isHungarian = true)
    {
        Server.Site.Add(Imdb, id, $"The.Show.S0{season}E0{episode}.{tags}", isHungarian, gib: 1);
        Server.Services.Contents[id] = [(FileOf(id, season, episode), 100)];
    }

    protected static string FileOf(string id, int season, int episode) => $"{id}/S0{season}/the.show.s0{season}e0{episode}.mkv";

    protected FakeTorrent Torrent(string id) => Server.Services.Torrents.Single(t => t.Hash == FakeServices.HashOf(id));

    protected bool HasTorrent(string id) => Server.Services.Torrents.Exists(t => t.Hash == FakeServices.HashOf(id));

    /// <summary>Completes files of a torrent, or all that are wanted.</summary>
    protected void Complete(string id, params string[] names)
    {
        var torrent = Torrent(id);
        foreach (var (name, size, _) in torrent.Files.Where(f => names.Length == 0 ? !torrent.Unwanted.Contains(f.Name) : names.Contains(f.Name)).ToList())
        {
            // In its place, because qBittorrent numbers the files.
            torrent.Files[torrent.Files.FindIndex(f => f.Name == name)] = (name, size, 1);
            Server.Folders.AddDownload(name, (int)(size / 1_000_000));
        }
        torrent.Resume();
    }

    /// <summary>The names of the files that a torrent downloads, without the folder of the release.</summary>
    protected string[] Wanted(string id) =>
        Torrent(id).Files.Select(f => f.Name).Except(Torrent(id).Unwanted).Select(n => n[(n.IndexOf('/') + 1)..]).Order().ToArray();

    /// <summary>The files in the folders of these seasons with their priorities: "S01/the.show.s01e01.mkv 7".</summary>
    protected string[] Priorities(string id, params int[] seasons) => Torrent(id).Files
        .Select(f => $"{f.Name[(f.Name.IndexOf('/') + 1)..]} {Torrent(id).PriorityOf(f.Name)}")
        .Where(f => seasons.Any(s => f.StartsWith($"S0{s}/")))
        .Order(StringComparer.Ordinal)
        .ToArray();

    protected async Task<SeasonRequest> RequestAsync(int season, Caller? caller = null) => (await RequestAsync([season], caller))[0];

    protected Task<IReadOnlyList<SeasonRequest>> RequestAsync(int[] seasons, Caller? caller = null) =>
        Server.Seasons.CreateAsync(Id, seasons, caller ?? User, default);

    protected SeasonRequest Find(SeasonRequest request) => Store.Find(request.Id)!;

    protected async Task PassAsync(int steps = 2)
    {
        for (var i = 0; i < steps; i++) await Server.PassAsync(CheckInterval);
    }

    /// <summary>Lets time pass up to a moment in steps, as the worker would take them.</summary>
    protected async Task PassUntilAsync(DateTimeOffset end, TimeSpan step)
    {
        while (Server.Clock.GetUtcNow() < end)
        {
            var left = end - Server.Clock.GetUtcNow();
            await Server.PassAsync(left < step ? left : step);
        }
    }

    /// <summary>The library's episodes with the torrents that their links lead to: "S01E01 pack".</summary>
    protected string[] Links()
    {
        var folder = Path.Combine(Server.Folders.Series, Folder);
        return !Directory.Exists(folder) ? [] : Directory.GetFiles(folder, "*.mkv", SearchOption.AllDirectories)
            .Select(f => $"{Path.GetFileNameWithoutExtension(f)[^6..]} {Path.GetRelativePath(Server.Folders.Downloads, new FileInfo(f).LinkTarget ?? f).Split('/')[0]}")
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Puts an episode into the library that Hopparr knows nothing about, and has Jellyfin find it.</summary>
    protected string AddBySonarr(int season, int episode, bool isLink)
    {
        var path = Path.Combine(Server.Folders.Series, Folder, $"Season 0{season}", $"The Show - S0{season}E0{episode}.mkv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (isLink) File.CreateSymbolicLink(path, Server.Folders.AddDownload($"sonarr/s0{season}e0{episode}.mkv", 100));
        else File.WriteAllText(path, "video");
        Server.Services.ScanSeries();
        return path;
    }

    protected static async Task WrongStatusAsync(Func<Task> action) =>
        Assert.Equal(ErrorCode.WrongStatus, (await Assert.ThrowsAsync<ApiException>(action)).Code);

    protected static async Task RefusedAsync(RefusalReason reason, Func<Task> action) =>
        Assert.Equal(reason, (await Assert.ThrowsAsync<RequestRefusedException>(action)).Reason);
}
