namespace Hopparr.Server;

/// <summary>What the installation needs, as environment variables. Accounts and preferences are set in the admin panel. Not a record, whose ToString would print the secrets.</summary>
public sealed class AppConfig
{
    public required string Secret { get; init; }
    public required string TmdbKey { get; init; }
    public required string TvdbKey { get; init; }
    public required Uri JellyfinUrl { get; init; }
    public required string JellyfinApiKey { get; init; }
    public required Uri QBittorrentUrl { get; init; }
    public required string QBittorrentApiKey { get; init; }

    /// <summary>Where qBittorrent saves movies and series. The same path in every container.</summary>
    public required string DownloadsPath { get; init; }

    /// <summary>The movie library's folder. The same path in every container.</summary>
    public required string LibraryPath { get; init; }

    /// <summary>The series library's folder. The same path in every container.</summary>
    public required string SeriesPath { get; init; }

    /// <summary>Holds the database and the nCore session.</summary>
    public required string DataPath { get; init; }

    /// <param name="variable">Returns an environment variable, or null.</param>
    /// <exception cref="ConfigurationException">Lists everything that is missing or malformed.</exception>
    public static AppConfig Read(Func<string, string?> variable)
    {
        List<string> problems = [];
        var config = new AppConfig
        {
            Secret = Text("HOPPARR_SECRET"),
            TmdbKey = Text("HOPPARR_TMDB_KEY"),
            TvdbKey = Text("HOPPARR_TVDB_KEY"),
            JellyfinUrl = Url("HOPPARR_JELLYFIN_URL"),
            JellyfinApiKey = Text("HOPPARR_JELLYFIN_API_KEY"),
            QBittorrentUrl = Url("HOPPARR_QBITTORRENT_URL"),
            QBittorrentApiKey = Text("HOPPARR_QBITTORRENT_API_KEY"),
            DownloadsPath = Text("HOPPARR_DOWNLOADS_PATH"),
            LibraryPath = Text("HOPPARR_LIBRARY_PATH"),
            SeriesPath = Text("HOPPARR_SERIES_PATH"),
            DataPath = Text("HOPPARR_DATA_PATH"),
        };
        if (config.DataPath != "" && !Directory.Exists(config.DataPath))
            problems.Add($"HOPPARR_DATA_PATH: the folder {config.DataPath} does not exist");
        return problems.Count == 0 ? config : throw new ConfigurationException(problems);

        string Text(string name)
        {
            if (variable(name) is { } value && !string.IsNullOrWhiteSpace(value)) return value;
            problems.Add($"{name} is missing");
            return "";
        }

        Uri Url(string name)
        {
            var text = Text(name);
            if (Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "http" or "https") return url;
            if (text != "") problems.Add($"{name} is not an http(s) address");
            return new Uri("http://invalid");
        }
    }
}

public sealed class ConfigurationException(IEnumerable<string> problems)
    : Exception("Hopparr cannot start. Check these environment variables:\n- " + string.Join("\n- ", problems));
