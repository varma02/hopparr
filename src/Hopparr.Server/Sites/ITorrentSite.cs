namespace Hopparr.Server.Sites;

/// <summary>One torrent site. Everything site-specific stays behind this interface.</summary>
public interface ITorrentSite
{
    string Id { get; }

    /// <summary>Searches by IMDb ID, and by title only when the movie has none or nothing was found with it.</summary>
    Task<IReadOnlyList<SiteTorrent>> SearchMovieAsync(MovieQuery movie, CancellationToken ct);

    /// <summary>All movie torrents that the site finds for a text that an admin typed.</summary>
    Task<IReadOnlyList<SiteTorrent>> SearchTextAsync(string text, CancellationToken ct);

    /// <summary>
    /// The series torrents by IMDb ID, and by title only when the series has none or nothing was found with it: then only those that
    /// are named after exactly this series. Newest first, because new episodes have few seeders.
    /// </summary>
    Task<IReadOnlyList<SiteTorrent>> SearchSeriesAsync(SeriesQuery series, CancellationToken ct);

    /// <summary>All series torrents that the site finds for a text that an admin typed.</summary>
    Task<IReadOnlyList<SiteTorrent>> SearchSeriesTextAsync(string text, CancellationToken ct);

    /// <summary>
    /// Reads the uploader's NFO or tech info and, for languages that it does not list, the description. Null when neither says anything.
    /// </summary>
    Task<TechInfo?> GetTechInfoAsync(string torrentId, CancellationToken ct);

    /// <summary>The torrent's page for an admin to open. Holds nothing secret.</summary>
    Uri DetailsUrl(string torrentId);

    Task<byte[]> DownloadTorrentAsync(string torrentId, CancellationToken ct);

    /// <summary>Starts a new session. Never called automatically after a <see cref="SiteLoginRejectedException"/>.</summary>
    Task LoginAsync(SiteCredentials credentials, string? twoFactorCode, CancellationToken ct);

    /// <summary>Seeding time the site still requires, given what was downloaded and the ratio reached.</summary>
    TimeSpan RequiredSeedTime(long downloadedBytes, double ratio);
}

/// <param name="ImdbId">Form "tt1234567".</param>
public sealed record MovieQuery(string? ImdbId, string? HungarianTitle, string OriginalTitle, int Year);

/// <param name="ImdbId">Form "tt1234567".</param>
/// <param name="Year">Of the first episode.</param>
public sealed record SeriesQuery(string? ImdbId, string HungarianTitle, string EnglishTitle, string OriginalTitle, int? Year);

/// <param name="ImdbId">Form "tt1234567"; null when the listing does not carry one.</param>
/// <param name="IsHungarian">The site itself files this torrent as having Hungarian audio.</param>
public sealed record SiteTorrent(
    string Id,
    string Name,
    long SizeBytes,
    int Seeders,
    int Leechers,
    DateTimeOffset UploadedAt,
    string? ImdbId,
    bool IsHungarian,
    TorrentFormat Format);

public enum TorrentFormat { Sd, Hd, DvdImage }

/// <summary>Languages are ISO 639-1 codes ("hu", "en"). An empty set means the text listed none.</summary>
/// <param name="AudioLanguages">Commentary tracks are left out when the text marks them.</param>
/// <param name="SubtitleLanguages">Only languages with full subtitles. Forced-only tracks are left out, because they do not make the
/// movie watchable.</param>
/// <param name="VideoHeight">Pixel height when stated, for example 804 for a cropped 1080p encode.</param>
public sealed record TechInfo(
    IReadOnlySet<string> AudioLanguages,
    IReadOnlySet<string> SubtitleLanguages,
    int? VideoWidth,
    int? VideoHeight);

/// <summary>The session is missing or expired; an admin has to log in again.</summary>
public sealed class SiteLoginRequiredException(string siteId)
    : Exception($"{siteId}: login required");

/// <summary>The site refused the user name, password or two-factor code.</summary>
public sealed class SiteLoginRejectedException(string siteId)
    : Exception($"{siteId}: login rejected");

/// <summary>The site answered with a page we do not understand. This is never the same as "not found".</summary>
public sealed class SiteLayoutException(string siteId, string detail)
    : Exception($"{siteId}: unexpected page: {detail}");
