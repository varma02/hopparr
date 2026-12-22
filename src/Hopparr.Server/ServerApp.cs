using System.Net;
using Hopparr.Server.Alerts;
using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;
using Microsoft.Extensions.Caching.Memory;

namespace Hopparr.Server;

public static class ServerApp
{
    /// <param name="http">Carries all calls to TMDB, Jellyfin, qBittorrent and Discord.</param>
    public static WebApplication Create(AppConfig config, ITorrentSite site, HttpMessageHandler http, TimeProvider clock)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        // Not from IHttpClientFactory: its logging would write addresses, and TMDB's and Discord's contain secrets.
        var client = new HttpClient(http) { Timeout = TimeSpan.FromSeconds(30) };

        builder.Services
            .AddMemoryCache()
            .AddSingleton(config)
            .AddSingleton(site)
            .AddSingleton(clock)
            .AddSingleton(new Database(Path.Combine(config.DataPath, "hopparr.db")))
            .AddSingleton<RequestStore>()
            .AddSingleton<SettingsStore>()
            .AddSingleton<AlertStore>()
            .AddSingleton<SiteStatusStore>()
            .AddSingleton(s => new TmdbClient(client, config.TmdbKey, s.GetRequiredService<IMemoryCache>()))
            .AddSingleton(new JellyfinClient(client, config.JellyfinUrl, config.JellyfinApiKey, clock))
            .AddSingleton(new QBittorrentClient(client, new QBittorrentSettings(config.QBittorrentUrl, config.QBittorrentApiKey)))
            .AddSingleton(new DiscordClient(client, config.DiscordWebhook, clock))
            .AddSingleton(new MovieImporter(config.LibraryPath))
            .AddSingleton<SiteMonitor>()
            .AddSingleton<ReleaseSearch>()
            .AddSingleton<RequestWorkflow>()
            .AddSingleton<RequestService>()
            .AddSingleton<RequestViews>()
            .AddHostedService<Worker>()
            .Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true)
            .ConfigureHttpJsonOptions(o =>
            {
                o.SerializerOptions.RespectRequiredConstructorParameters = true;
                o.SerializerOptions.RespectNullableAnnotations = true;
            });

        var app = builder.Build();
        app.MapGet("/health", () => Results.Ok());
        app.UseWhen(context => context.Request.Path.StartsWithSegments("/api"), branch => branch
            .Use(Caller.Authenticate(config.Secret))
            .Use(ErrorAnswers.HandleAsync));
        var api = app.MapGroup("/api");
        api.MapUserEndpoints();
        api.MapAdminEndpoints();

        if (LibraryCheck.Run(config.DownloadsPath, config.LibraryPath) is { Status: not LibraryCheckStatus.Ok } problem)
            app.Logger.LogError("Downloads cannot be linked into the library: {Status}: {Detail}", problem.Status, problem.Detail);
        return app;
    }

    public static HttpMessageHandler CreateHttpHandler() => new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(15),
    };
}
