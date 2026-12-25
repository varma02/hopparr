using System.Text.Json;
using Hopparr.Server;
using Hopparr.Server.Alerts;
using Hopparr.Server.Api;
using Hopparr.Server.Requests;
using Hopparr.Server.Scan;
using Hopparr.Server.Shows;
using Hopparr.Server.Storage;
using Hopparr.Tests.Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hopparr.Tests;

/// <summary>The real server on fakes. Its background worker only runs when the app is started; PassAsync does without it.</summary>
public sealed class TestServer : IAsyncDisposable
{
    public static readonly Caller User = new(Guid.NewGuid(), IsAdmin: false);
    public static readonly Caller OtherUser = new(Guid.NewGuid(), IsAdmin: false);
    public static readonly Caller Admin = new(Guid.NewGuid(), IsAdmin: true);

    private readonly DirectoryInfo data = Directory.CreateTempSubdirectory("hopparr-test-data-");

    public TestServer()
    {
        Services.LibraryFolder = Folders.Library;
        Services.SeriesFolder = Folders.Series;
        Services.DownloadsFolder = Folders.Downloads;
        App = CreateApp();
        Accounts.SaveDiscordWebhook(new Uri("https://discord.com/api/webhooks/1/token"));
    }

    public FakeSite Site { get; } = new();
    public FakeServices Services { get; } = new();
    public FakeClock Clock { get; } = new();
    public TempFolders Folders { get; } = new();
    public WebApplication App { get; private set; }

    public RequestService Requests => Get<RequestService>();
    public SeasonService Seasons => Get<SeasonService>();
    public MovieStore Store => Get<MovieStore>();
    public SettingsStore Settings => Get<SettingsStore>();
    public AccountStore Accounts => Get<AccountStore>();
    public string DataFolder => data.FullName;

    public T Get<T>() where T : notnull => App.Services.GetRequiredService<T>();

    /// <summary>Gives a user an own limit; the others stay.</summary>
    public void LimitMovies(UserLimit limit) => Settings.SaveLimits(Settings.GetLimits() with { Movies = new(Settings.Get().GlobalLimit, [limit]) });

    /// <inheritdoc cref="LimitMovies"/>
    public void LimitSeasons(UserLimit limit) => Settings.SaveLimits(Settings.GetLimits() with { Series = new(Settings.Get().GlobalSeriesLimit, [limit]) });

    /// <summary>Stops the server as a shutdown would, and creates a new one on the same database.</summary>
    public async Task RestartAsync()
    {
        await StopAsync();
        App = CreateApp();
    }

    /// <summary>Lets time pass and takes everything that is due by then, like the background worker.</summary>
    public async Task PassAsync(TimeSpan time)
    {
        Clock.Advance(time);
        await Get<RequestWorkflow>().RunDueAsync(Enum.GetValues<RequestStatus>(), default);
        await Get<SeasonWorkflow>().RunDueAsync(searches: false, default);
        await Get<SeasonWorkflow>().RunDueAsync(searches: true, default);
        await Get<ProblemFixer>().RunDueAsync(default);
        await Get<DiscordClient>().SendAlertsAsync(default);
    }

    /// <summary>Scans the library, and returns every open report about what was found.</summary>
    public async Task<IReadOnlyList<AdminReportView>> ScanAsync()
    {
        Clock.Advance(TimeSpan.FromSeconds(6)); // Jellyfin may have been asked a moment ago.
        Get<LibraryScan>().Start();
        await Get<LibraryScan>().Running;
        Assert.Equal(ScanOutcome.Finished, Get<LibraryScan>().View.Last!.Outcome);
        return Get<ReportStore>().GetNewest(closed: 0).Reports.Where(r => r.Finding is not null).ToList();
    }

    public Task<IReadOnlyList<AdminReportView>> FixAsync(OldVersions old, params AdminReportView[] reports) =>
        Get<ProblemFixer>().StartAsync(new FixProblems(reports.Select(r => r.Report.Id).ToList(), old), Admin, default);

    /// <summary>The report as it is now.</summary>
    public AdminReportView Find(AdminReportView report) => Get<ReportStore>().Find(report.Report.Id)!;

    /// <summary>Puts a file into a torrent and on disk. An incomplete one has its full size there too.</summary>
    /// <returns>The file on disk.</returns>
    public string AddFile(FakeTorrent torrent, string name, double progress = 1, int megabytes = 100)
    {
        torrent.Files.RemoveAll(f => f.Name == name);
        torrent.Files.Add((name, megabytes * 1_000_000L, progress));
        return Folders.AddDownload(name, megabytes);
    }

    /// <summary>Completes a torrent with one video, unless it has files already.</summary>
    public void Finish(FakeTorrent torrent)
    {
        if (torrent.Files.Count == 0) AddFile(torrent, $"{torrent.Hash}.mkv");
        foreach (var file in torrent.Files.ToList()) AddFile(torrent, file.Name, megabytes: (int)(file.Size / 1_000_000));
        torrent.State = "uploading";
    }

    /// <summary>Every message Discord has got so far, after sending what is pending.</summary>
    public async Task<IReadOnlyList<string>> AlertsAsync()
    {
        await Get<DiscordClient>().SendAlertsAsync(default);
        return Services.DiscordMessages.Select(m => JsonDocument.Parse(m).RootElement.GetProperty("content").GetString()!).ToList();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        Folders.Dispose();
        data.Delete(recursive: true);
    }

    private async Task StopAsync()
    {
        App.Lifetime.StopApplication();
        await App.StopAsync();
        await App.DisposeAsync();
    }

    private WebApplication CreateApp()
    {
        var config = new AppConfig
        {
            Secret = "secret",
            TmdbKey = "tmdb-key",
            TvdbKey = "tvdb-key",
            JellyfinUrl = new Uri("http://jellyfin"),
            JellyfinApiKey = "jellyfin-key",
            QBittorrentUrl = new Uri("http://qbittorrent"),
            QBittorrentApiKey = "qbittorrent-key",
            DownloadsPath = Folders.Downloads,
            LibraryPath = Folders.Library,
            SeriesPath = Folders.Series,
            DataPath = data.FullName,
        };
        var app = ServerApp.Create(config, Site, Services, Clock);
        app.Urls.Add("http://127.0.0.1:0");
        return app;
    }
}
