using System.Net;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Hopparr.Server.Releases;

namespace Hopparr.Server.Sites.NCore;

public sealed class NCoreSite : ITorrentSite
{
    // A page has 25 rows.
    private const int MaxPages = 4;

    /// <summary>For an IMDb ID, which finds nothing else. A long series that is still airing has 5 or more.</summary>
    private const int MaxSeriesPages = 10;

    private const string BestSeededMovies = "tipus=all_own&miszerint=seeders&hogyan=DESC";
    private static readonly string NewestSeries = $"{NCorePages.SeriesFilter}&miszerint=ctime&hogyan=DESC";

    private static readonly Uri BaseUri = new("https://ncore.pro/");

    private readonly string _sessionFile;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _requests = new(2);
    private readonly Lock _sessionLock = new();
    private CookieContainer _session = new();
    private string? _passkey;

    /// <param name="sessionFile">Keeps the login across restarts. Whoever reads it is logged in as the user.</param>
    public NCoreSite(string sessionFile)
        : this(sessionFile, new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
        })
    {
    }

    /// <param name="handler">Must leave cookies and redirects alone; both are handled here.</param>
    public NCoreSite(string sessionFile, HttpMessageHandler handler)
    {
        _sessionFile = sessionFile;
        // Not from IHttpClientFactory: its logging would write download URLs, which contain the passkey.
        _http = new HttpClient(handler) { BaseAddress = BaseUri };
        if (File.Exists(sessionFile))
        {
            foreach (var cookie in File.ReadAllText(sessionFile).Split("; "))
                _session.SetCookies(BaseUri, cookie);
        }
    }

    public string Id => NCorePages.SiteId;

    public async Task<IReadOnlyList<SiteTorrent>> SearchMovieAsync(MovieQuery movie, CancellationToken ct)
    {
        if (movie.ImdbId is not null && await SearchMoviesAsync(movie.ImdbId, "imdb", ct) is { Count: > 0 } found)
            return found;

        string[] titles = movie.HungarianTitle is null ? [movie.OriginalTitle] : [movie.HungarianTitle, movie.OriginalTitle];
        var results = await Task.WhenAll(titles.Distinct().Select(title => SearchMoviesAsync(title, "name", ct)));
        return results
            .SelectMany(torrents => torrents)
            .DistinctBy(torrent => torrent.Id)
            // Those without a year are for an admin to judge; none is picked automatically.
            .Where(torrent => MovieMatcher.Match(torrent, movie) != MovieMatch.Other)
            .ToList();
    }

    public async Task<IReadOnlyList<SiteTorrent>> SearchTextAsync(string text, CancellationToken ct) => await SearchMoviesAsync(text, "name", ct);

    public async Task<IReadOnlyList<SiteTorrent>> SearchSeriesAsync(SeriesQuery series, CancellationToken ct)
    {
        if (series.ImdbId is not null && await SearchSeriesAsync(series.ImdbId, "imdb", MaxSeriesPages, ct) is { Count: > 0 } found)
            return found;

        string[] titles = [series.HungarianTitle, series.EnglishTitle, series.OriginalTitle];
        var results = await Task.WhenAll(titles.Distinct().Select(title => SearchSeriesAsync(title, "name", MaxPages, ct)));
        return results
            .SelectMany(torrents => torrents)
            .DistinctBy(torrent => torrent.Id)
            .Where(torrent => series.ImdbId is null || torrent.ImdbId is null || torrent.ImdbId == series.ImdbId)
            .Where(torrent => SeriesReleaseName.Parse(torrent.Name).IsNamedAfter(series))
            .ToList();
    }

    public async Task<IReadOnlyList<SiteTorrent>> SearchSeriesTextAsync(string text, CancellationToken ct) =>
        await SearchSeriesAsync(text, "name", MaxPages, ct);

    public async Task<TechInfo?> GetTechInfoAsync(string torrentId, CancellationToken ct)
    {
        var fragment = await GetPageAsync($"ajax.php?action=nfo&id={torrentId}&details=1", ct);
        var nfo = NCorePages.NfoText(fragment) is { } text ? TechInfoParser.Parse(text) : null;
        if (nfo is { AudioLanguages.Count: > 0, SubtitleLanguages.Count: > 0 }) return nfo;

        // The description only fills what the NFO leaves open: it costs another page, and anything can stand there.
        var page = await GetPageAsync($"torrents.php?action=details&id={torrentId}", ct);
        var description = TechInfoParser.Parse(NCorePages.Description(page));
        if (description is { AudioLanguages.Count: 0, SubtitleLanguages.Count: 0 }) return nfo;
        return new TechInfo(
            nfo is { AudioLanguages.Count: > 0 } ? nfo.AudioLanguages : description.AudioLanguages,
            nfo is { SubtitleLanguages.Count: > 0 } ? nfo.SubtitleLanguages : description.SubtitleLanguages,
            nfo?.VideoWidth, nfo?.VideoHeight);
    }

    public Uri DetailsUrl(string torrentId) => new(BaseUri, $"torrents.php?action=details&id={torrentId}");

    public async Task<byte[]> DownloadTorrentAsync(string torrentId, CancellationToken ct)
    {
        if (_passkey is null)
            await GetPageAsync("torrents.php", ct);
        if (_passkey is null)
            throw new SiteLayoutException(Id, "no passkey on the torrent list");

        using var request = new HttpRequestMessage(HttpMethod.Get, $"torrents.php?action=download&id={torrentId}&key={_passkey}");
        using var response = await SendAsync(request, _session, ct);
        var torrent = await response.Content.ReadAsByteArrayAsync(ct);
        if (!torrent.AsSpan().StartsWith("d"u8) || torrent.AsSpan().IndexOf("4:infod"u8) < 0)
        {
            ParsePage(Encoding.UTF8.GetString(torrent));
            throw new SiteLayoutException(Id, "the download is not a torrent file");
        }
        return torrent;
    }

    public async Task LoginAsync(SiteCredentials credentials, string? twoFactorCode, CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["nev"] = credentials.UserName,
            ["pass"] = credentials.Password,
            ["set_lang"] = "hu",
            ["submitted"] = "1",
            ["ne_leptessen_ki"] = "1",
        };
        if (twoFactorCode is not null)
            form["2factor"] = twoFactorCode;

        var session = new CookieContainer();
        using var request = new HttpRequestMessage(HttpMethod.Post, "login.php") { Content = new FormUrlEncodedContent(form) };
        try
        {
            using var response = await SendAsync(request, session, ct);
            if (RedirectPath(response) != "/index.php")
            {
                ParsePage(await response.Content.ReadAsStringAsync(ct));
                throw new SiteLayoutException(Id, "the login neither succeeded nor was rejected");
            }
        }
        catch (SiteLoginRequiredException)
        {
            // Being sent back to the login page is how nCore refuses a login.
            throw new SiteLoginRejectedException(Id);
        }

        lock (_sessionLock)
        {
            _session = session;
            _passkey = null;
            SaveSession();
        }
    }

    /// <summary>nCore wants 48 hours plus 0.4 per GB, reduced by the ratio reached.</summary>
    public TimeSpan RequiredSeedTime(long downloadedBytes, double ratio) =>
        TimeSpan.FromHours(Math.Max(0, 1 - ratio) * (48 + 0.4 * downloadedBytes / 1e9));

    private Task<List<SiteTorrent>> SearchMoviesAsync(string query, string field, CancellationToken ct) =>
        SearchAsync(BestSeededMovies, query, field, MaxPages, NCorePages.Movies, ct);

    private Task<List<SiteTorrent>> SearchSeriesAsync(string query, string field, int maxPages, CancellationToken ct) =>
        SearchAsync(NewestSeries, query, field, maxPages, NCorePages.Series, ct);

    private async Task<List<SiteTorrent>> SearchAsync(
        string listing, string query, string field, int maxPages, Func<IDocument, List<SiteTorrent>> read, CancellationToken ct)
    {
        var url = $"torrents.php?{listing}&mire={Uri.EscapeDataString(query)}&miben={field}";
        var first = await GetPageAsync(url, ct);
        // The first page links to the next nine.
        var others = await Task.WhenAll(Enumerable.Range(2, maxPages - 1)
            .TakeWhile(number => NCorePages.HasPage(first, number))
            .Select(number => GetPageAsync($"{url}&oldal={number}", ct)));
        // A torrent moves to the next page when a new one is uploaded meanwhile.
        return [.. others.Prepend(first).SelectMany(read).DistinctBy(torrent => torrent.Id)];
    }

    private async Task<IDocument> GetPageAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await SendAsync(request, _session, ct);
        if (RedirectPath(response) is { } path)
            throw new SiteLayoutException(Id, $"redirected to {path}");

        var page = ParsePage(await response.Content.ReadAsStringAsync(ct));
        _passkey = NCorePages.Passkey(page) ?? _passkey;
        return page;
    }

    private IDocument ParsePage(string html)
    {
        var page = new HtmlParser().ParseDocument(html);
        return NCorePages.IsLoginPage(page) ? throw new SiteLoginRequiredException(Id) : page;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CookieContainer session, CancellationToken ct)
    {
        // Unvalidated, because the validation error would quote the cookies.
        request.Headers.TryAddWithoutValidation("Cookie", session.GetCookieHeader(BaseUri));
        await _requests.WaitAsync(ct);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        finally
        {
            _requests.Release();
        }

        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            lock (_sessionLock)
            {
                foreach (var cookie in cookies)
                    session.SetCookies(BaseUri, cookie);
                if (session == _session)
                    SaveSession();
            }
        }

        var path = RedirectPath(response);
        if (path == "/login.php")
            throw new SiteLoginRequiredException(Id);
        if (path is null)
            response.EnsureSuccessStatusCode();
        return response;
    }

    private static string? RedirectPath(HttpResponseMessage response) =>
        response.Headers.Location is { } location ? new Uri(BaseUri, location).AbsolutePath : null;

    private void SaveSession()
    {
        if (OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The session file needs Unix permissions.");

        // Written beside the old file and moved, so a crash cannot leave half a session.
        var temporary = _sessionFile + ".new";
        File.Delete(temporary);
        using (var file = new FileStream(temporary, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        }))
        {
            file.Write(Encoding.UTF8.GetBytes(_session.GetCookieHeader(BaseUri)));
        }
        File.Move(temporary, _sessionFile, overwrite: true);
    }
}
