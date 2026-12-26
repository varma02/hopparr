using System.Text;
using Hopparr.Server.Sites;

namespace Hopparr.Tests;

/// <summary>A torrent site with the releases a test puts there.</summary>
public sealed class FakeSite : ITorrentSite
{
    public const string TorrentFile = "torrent-file-with-passkey";

    private readonly List<SiteTorrent> torrents = [];

    public int Searches { get; private set; }
    public int TechInfoFetches { get; private set; }
    public string? LastText { get; private set; }

    /// <summary>By torrent ID.</summary>
    public Dictionary<string, TechInfo> TechInfo { get; } = [];
    public int Logins { get; private set; }

    /// <summary>Thrown by searches and downloads until a login succeeds.</summary>
    public Exception? Failure { get; set; }

    public SiteCredentials? UsedCredentials { get; private set; }
    public Exception? LoginFailure { get; set; }

    /// <summary>Searches do not answer before this is done.</summary>
    public Task Delay { get; set; } = Task.CompletedTask;

    public string Id => "ncore";

    /// <summary>A release the default profile accepts.</summary>
    public void AddGoodRelease(string imdbId) => Add(imdbId, "good", "Some.Movie.2020.720p.BluRay.x264.HUN.ENG-A");

    /// <summary>A release the default profile rejects because of its quality.</summary>
    public void AddBadRelease(string imdbId) => Add(imdbId, "bad", "Some.Movie.2020.HDCAM.x264.HUN-B");

    public void Add(string? imdbId, string id, string name, bool isHungarian = true, double gib = 5, int seeders = 20, DateTimeOffset? uploadedAt = null) => torrents.Add(new SiteTorrent(
        id, name, (long)(gib * (1L << 30)), seeders, Leechers: 0, uploadedAt ?? DateTimeOffset.UnixEpoch, imdbId, isHungarian, TorrentFormat.Hd));

    public void Remove(string id) => torrents.RemoveAll(t => t.Id == id);

    public async Task<IReadOnlyList<SiteTorrent>> SearchMovieAsync(MovieQuery movie, CancellationToken ct)
    {
        Searches++;
        await Delay.WaitAsync(ct);
        return Failure is null ? torrents.Where(t => t.ImdbId == movie.ImdbId).ToList() : throw Failure;
    }

    public Task<IReadOnlyList<SiteTorrent>> SearchTextAsync(string text, CancellationToken ct)
    {
        LastText = text;
        return Task.FromResult<IReadOnlyList<SiteTorrent>>(torrents.Where(t => t.Name.Contains(text)).ToList());
    }

    public async Task<IReadOnlyList<SiteTorrent>> SearchSeriesAsync(SeriesQuery series, CancellationToken ct)
    {
        Searches++;
        await Delay.WaitAsync(ct);
        return Failure is null ? torrents.Where(t => t.ImdbId == series.ImdbId).ToList() : throw Failure;
    }

    public Task<IReadOnlyList<SiteTorrent>> SearchSeriesTextAsync(string text, CancellationToken ct) => SearchTextAsync(text, ct);

    public Task<TechInfo?> GetTechInfoAsync(string torrentId, CancellationToken ct)
    {
        TechInfoFetches++;
        return Task.FromResult(TechInfo.GetValueOrDefault(torrentId));
    }

    public Uri DetailsUrl(string torrentId) => new($"https://site.example/{torrentId}");

    public Task<byte[]> DownloadTorrentAsync(string torrentId, CancellationToken ct) =>
        Failure is null ? Task.FromResult(Encoding.UTF8.GetBytes($"{TorrentFile}:{torrentId};")) : throw Failure;

    public Task LoginAsync(SiteCredentials credentials, string? twoFactorCode, CancellationToken ct)
    {
        Logins++;
        UsedCredentials = credentials;
        if (LoginFailure is not null) throw LoginFailure;
        Failure = null;
        return Task.CompletedTask;
    }

    public double RequiredSeedSecondsPerByte { get; set; }

    public TimeSpan RequiredSeedTime(long downloadedBytes, double ratio) =>
        TimeSpan.FromSeconds(RequiredSeedSecondsPerByte * downloadedBytes * (1 - ratio));
}
