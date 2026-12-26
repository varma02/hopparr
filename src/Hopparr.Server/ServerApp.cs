using System.Net;
using Hopparr.Server.Alerts;
using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Scan;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;
using Microsoft.Extensions.Caching.Memory;

namespace Hopparr.Server;

public static class ServerApp
{
    /// <param name="http">Carries all calls to TMDB, TVDB, Jellyfin, qBittorrent and Discord.</param>
    public static WebApplication Create(AppConfig config, ITorrentSite site, HttpMessageHandler http, TimeProvider clock)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        var database = new Database(Path.Combine(config.DataPath, "hopparr.db"));
        var statuses = new StatusStore(database);
        var settings = new SettingsStore(database);
        var alertText = new AlertText(settings);
        // An episode is in the folder of its season, in the folder of its series.
        var libraries = new LibraryFolders(new LibraryFolder(config.LibraryPath), new LibraryFolder(config.SeriesPath, foldersPerItem: 2));

        builder.Services
            .AddMemoryCache()
            .AddSingleton(config)
            .AddSingleton(site)
            .AddSingleton(clock)
            .AddSingleton(database)
            .AddSingleton<MovieStore>()
            .AddSingleton<SeasonStore>()
            .AddSingleton<ReportStore>()
            .AddSingleton<EpisodeOrderStore>()
            .AddSingleton(settings)
            .AddSingleton(alertText)
            .AddSingleton<AccountStore>()
            .AddSingleton<AlertStore>()
            .AddSingleton(statuses)
            .AddSingleton(s => new TmdbClient(Client("TMDB", http), config.TmdbKey, s.GetRequiredService<IMemoryCache>()))
            .AddSingleton(s => new TvdbClient(
                Client("TVDB", new TvdbLogin(config.TvdbKey, http)), s.GetRequiredService<TmdbClient>(), s.GetRequiredService<IMemoryCache>()))
            .AddSingleton(new JellyfinClient(Client("Jellyfin", http), config.JellyfinUrl, config.JellyfinApiKey, clock))
            .AddSingleton(new QBittorrentClient(Client("qBittorrent", http), new QBittorrentSettings(config.QBittorrentUrl, config.QBittorrentApiKey)))
            .AddSingleton(s => new DiscordClient(
                new HttpClient(http), s.GetRequiredService<AccountStore>(), s.GetRequiredService<AlertStore>(), clock))
            .AddSingleton(libraries)
            .AddSingleton(new MovieImporter(libraries.Movies))
            .AddSingleton(new SeriesImporter(libraries.Series))
            .AddSingleton<LibraryMonitor>()
            .AddSingleton<LibraryService>()
            .AddSingleton<SeriesLibrary>()
            .AddSingleton<MediaService>()
            .AddSingleton<LibraryRenamer>()
            .AddSingleton<ReplacedTorrents>()
            .AddSingleton<SiteMonitor>()
            .AddSingleton<TechInfoReader>()
            .AddSingleton<ReleaseSearch>()
            .AddSingleton<EpisodeOrders>()
            .AddSingleton<SeriesReleaseSearch>()
            .AddSingleton<RequestWorkflow>()
            .AddSingleton<RequestService>()
            .AddSingleton<RequestViews>()
            .AddSingleton<SeasonTorrents>()
            .AddSingleton<SeasonDownloads>()
            .AddSingleton<SeasonWorkflow>()
            .AddSingleton<SeasonService>()
            .AddSingleton<SeasonViews>()
            .AddSingleton<MovieCheck>()
            .AddSingleton<SeriesCheck>()
            .AddSingleton<LibraryScan>()
            .AddSingleton<ProblemFixer>()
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
        api.MapSeriesEndpoints();
        api.MapAdminEndpoints();

        var monitor = app.Services.GetRequiredService<LibraryMonitor>();
        monitor.CheckMovies();
        monitor.CheckSeries();
        return app;

        // Not from IHttpClientFactory: its logging would write addresses, and TMDB's and Discord's contain secrets.
        HttpClient Client(string service, HttpMessageHandler handler) =>
            new(new ServiceMonitor(service, statuses, alertText, clock, handler)) { Timeout = TimeSpan.FromSeconds(30) };
    }

    public static HttpMessageHandler CreateHttpHandler() => new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(15),
    };
}
