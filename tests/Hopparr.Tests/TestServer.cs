using System.Text.Json;
using Hopparr.Server;
using Hopparr.Server.Alerts;
using Hopparr.Server.Api;
using Hopparr.Server.Requests;
using Hopparr.Server.Storage;
using Hopparr.Tests.Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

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
        App = CreateApp();
        Accounts.SaveDiscordWebhook(new Uri("https://discord.com/api/webhooks/1/token"));
    }

    public FakeSite Site { get; } = new();
    public FakeServices Services { get; } = new();
    public FakeClock Clock { get; } = new();
    public TempFolders Folders { get; } = new();
    public WebApplication App { get; private set; }

    public RequestService Requests => Get<RequestService>();
    public RequestStore Store => Get<RequestStore>();
    public SettingsStore Settings => Get<SettingsStore>();
    public AccountStore Accounts => Get<AccountStore>();
    public string DataFolder => data.FullName;

    public T Get<T>() where T : notnull => App.Services.GetRequiredService<T>();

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
        await Get<DiscordClient>().SendAlertsAsync(default);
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
            JellyfinUrl = new Uri("http://jellyfin"),
            JellyfinApiKey = "jellyfin-key",
            QBittorrentUrl = new Uri("http://qbittorrent"),
            QBittorrentApiKey = "qbittorrent-key",
            DownloadsPath = Folders.Downloads,
            LibraryPath = Folders.Library,
            DataPath = data.FullName,
        };
        var app = ServerApp.Create(config, Site, Services, Clock);
        app.Urls.Add("http://127.0.0.1:0");
        return app;
    }
}
