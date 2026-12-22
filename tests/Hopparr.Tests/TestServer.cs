using Hopparr.Server;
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

    public TestServer() => App = CreateApp();

    public FakeSite Site { get; } = new();
    public FakeServices Services { get; } = new();
    public FakeClock Clock { get; } = new();
    public TempFolders Folders { get; } = new();
    public WebApplication App { get; private set; }

    public RequestService Requests => Get<RequestService>();
    public RequestStore Store => Get<RequestStore>();
    public SettingsStore Settings => Get<SettingsStore>();
    public IReadOnlyList<string> Alerts => Get<AlertStore>().GetAll().Select(a => a.Text).ToList();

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
            NCoreUser = "user",
            NCorePassword = "password",
            DiscordWebhook = new Uri("http://discord/webhook"),
            DownloadsPath = Folders.Downloads,
            LibraryPath = Folders.Library,
            DataPath = data.FullName,
        };
        var app = ServerApp.Create(config, Site, Services, Clock);
        app.Urls.Add("http://127.0.0.1:0");
        return app;
    }
}
