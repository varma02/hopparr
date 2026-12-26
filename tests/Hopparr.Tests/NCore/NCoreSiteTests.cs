using System.Net;
using System.Text;
using Hopparr.Server.Sites;
using Hopparr.Server.Sites.NCore;
using Xunit;

namespace Hopparr.Tests.NCore;

public sealed class NCoreSiteTests : IDisposable
{
    private const string Passkey = "0123456789abcdef";
    private const string LoginPage = "<html><head><title>nCore</title></head><body></body></html>";
    private static readonly MovieQuery ByImdb = new("tt0000001", "A torony", "The Tower", 2019);
    private static readonly SeriesQuery SeriesByImdb = new("tt0000001", "A torony", "The Tower", "The Tower", 2019);
    private static readonly MovieQuery ByTitle = ByImdb with { ImdbId = null };

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ncore-test");
    private readonly FakeSite _fake = new();

    private string SessionFile => Path.Combine(_folder.FullName, "session");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task Rows_are_read_and_other_categories_ignored()
    {
        _fake.Answer = _ => Html(ListPage(
            Row(11, "hdser_hun", "The.Tower.S01.1080p"),
            Row(12, "hd_hun", "The.Tower.2019.1080p.BluRay.x264.HUN-MADEUP", nameClass: "torrent_txt2"),
            Row(13, "dvd9", "The.Tower.2019.PAL.DVD9-MADEUP", imdb: "tt0000001", date: "2020-01-05<br>12:02:21", size: "639.5 MiB")));

        var torrents = await NewSite().SearchMovieAsync(ByImdb, default);

        Assert.Equal(
            [
                new SiteTorrent("12", "The.Tower.2019.1080p.BluRay.x264.HUN-MADEUP", 2_684_354_560, 1977, 4,
                    new DateTimeOffset(2024, 7, 15, 20, 32, 39, TimeSpan.FromHours(2)), null, true, TorrentFormat.Hd),
                new SiteTorrent("13", "The.Tower.2019.PAL.DVD9-MADEUP", 670_564_352, 1977, 4,
                    new DateTimeOffset(2020, 1, 5, 12, 2, 21, TimeSpan.FromHours(1)), "tt0000001", false, TorrentFormat.DvdImage),
            ],
            torrents);
        Assert.Equal(
            ["GET /torrents.php?tipus=all_own&miszerint=seeders&hogyan=DESC&mire=tt0000001&miben=imdb"],
            _fake.Requests);
    }

    [Fact]
    public async Task Following_pages_are_read()
    {
        _fake.Answer = request => Html(request.Contains("oldal=2")
            ? ListPage(Row(2, "hd", "The.Tower.2019.B"))
            : ListPage(Row(1, "hd", "The.Tower.2019.A"), """<div id="pager_bottom"><a href="/torrents.php?oldal=2&mire=x">26-50</a></div>"""));

        var torrents = await NewSite().SearchMovieAsync(ByImdb, default);

        Assert.Equal(["1", "2"], torrents.Select(t => t.Id));
    }

    [Fact]
    public async Task Without_imdb_id_both_titles_are_searched_and_other_movies_dropped()
    {
        _fake.Answer = request => Html(request.Contains("mire=A%20torony")
            ? ListPage(Row(1, "hd_hun", "A.Torony.2019.1080p.HUN"), Row(2, "hd_hun", "A torony 720p"), Row(3, "hd_hun", "A.torony.2.2019.HUN"))
            : ListPage(Row(1, "hd_hun", "A.Torony.2019.1080p.HUN"), Row(4, "hd", "The.Tower.2018.WEB"), Row(5, "hd", "The.Tower.1999.WEB")));

        var torrents = await NewSite().SearchMovieAsync(ByTitle, default);

        Assert.Equal(["1", "2", "4"], torrents.Select(t => t.Id));
        Assert.All(_fake.Requests, r => Assert.EndsWith("&miben=name", r));
    }

    [Fact]
    public async Task By_title_a_release_is_kept_whose_name_lacks_the_apostrophe()
    {
        _fake.Answer = _ => Html(ListPage(Row(1, "hd", "Millers.Tower.2019.1080p"), Row(2, "hd", "Millers.Tower.1999.1080p")));

        var torrents = await NewSite().SearchMovieAsync(new MovieQuery(null, null, "Miller's Tower", 2019), default);

        Assert.Equal("1", Assert.Single(torrents).Id);
    }

    [Fact]
    public async Task Titles_are_searched_when_the_imdb_id_finds_nothing()
    {
        _fake.Answer = request => Html(request.EndsWith("&miben=imdb")
            ? """<title>nCore | x</title><div class="lista_mini_error">Nincs találat!</div>"""
            : ListPage(
                Row(1, "hd_hun", "A.Torony.2019.1080p.HUN"),
                Row(2, "hd_hun", "A.Torony.2019.720p.HUN", imdb: "tt0000001"),
                Row(3, "hd_hun", "A.Torony.2019.480p.HUN", imdb: "tt0000002")));

        var torrents = await NewSite().SearchMovieAsync(ByImdb, default);

        Assert.Equal(["1", "2"], torrents.Select(t => t.Id));
        Assert.EndsWith("&miben=imdb", _fake.Requests[0]);
        Assert.All(_fake.Requests.Skip(1), r => Assert.EndsWith("&miben=name", r));
    }

    [Fact]
    public async Task A_text_finds_every_movie_whatever_its_name()
    {
        _fake.Answer = _ => Html(ListPage(Row(1, "hd_hun", "Egeszen.Mas.Film.2003", imdb: "tt0000002"), Row(2, "hdser_hun", "A.Torony.S01")));

        Assert.Equal("1", Assert.Single(await NewSite().SearchTextAsync("a torony&", default)).Id);
        Assert.Equal(["GET /torrents.php?tipus=all_own&miszerint=seeders&hogyan=DESC&mire=a%20torony%26&miben=name"], _fake.Requests);
    }

    [Fact]
    public async Task Only_series_are_taken_and_the_newest_come_first()
    {
        _fake.Answer = _ => Html(ListPage(
            Row(11, "hdser_hun", "The.Tower.S01.1080p"), Row(12, "hd_hun", "The.Tower.2019.1080p"), Row(13, "xvidser", "The.Tower.S01"),
            Row(14, "dvdser", "The.Tower.S01.DVD")));

        var torrents = await NewSite().SearchSeriesAsync(SeriesByImdb, default);

        Assert.Equal(
            [("11", true, TorrentFormat.Hd), ("13", false, TorrentFormat.Sd), ("14", false, TorrentFormat.DvdImage)],
            torrents.Select(t => (t.Id, t.IsHungarian, t.Format)));
        Assert.Equal(
            ["GET /torrents.php?tipus=kivalasztottak_kozott&kivalasztott_tipus=xvidser,xvidser_hun,hdser,hdser_hun,dvdser,dvdser_hun"
                + "&miszerint=ctime&hogyan=DESC&mire=tt0000001&miben=imdb"],
            _fake.Requests);
    }

    [Fact]
    public async Task A_long_series_is_read_whole()
    {
        var pager = string.Concat(Enumerable.Range(2, 9).Append(12).Select(n => $"""<a href="/torrents.php?oldal={n}&mire=x">{n}</a>"""));
        _fake.Answer = request =>
        {
            var page = request.Contains("oldal=") ? int.Parse(request.Split("oldal=")[1]) : 1;
            // An upload in between moved the last torrent of a page to the next one.
            return Html(ListPage(
                Row(page, "hdser", $"The.Tower.S01E{page:D2}"), Row(page + 1, "hdser", $"The.Tower.S01E{page + 1:D2}"),
                $"""<div id="pager_bottom">{pager}</div>"""));
        };

        var torrents = await NewSite().SearchSeriesAsync(SeriesByImdb, default);

        Assert.Equal(Enumerable.Range(1, 11).Select(n => $"{n}"), torrents.Select(t => t.Id));
        Assert.Equal(10, _fake.Requests.Count);
        Assert.InRange(_fake.MostAtOnce, 1, 2);
    }

    [Fact]
    public async Task Series_titles_are_searched_when_the_imdb_id_finds_nothing()
    {
        _fake.Answer = request => Html(request.EndsWith("&miben=imdb")
            ? """<title>nCore | x</title><div class="lista_mini_error">Nincs találat!</div>"""
            : ListPage(
                Row(1, "hdser_hun", "A.Torony.S01.1080p.HUN"),
                Row(2, "hdser_hun", "A torony - 2. évad", imdb: "tt0000001"),
                Row(3, "hdser_hun", "A.Torony.S01.720p.HUN", imdb: "tt0000002"),
                Row(4, "hdser", "The.Tower.2019.S01E03.720p"),
                Row(5, "hdser", "The.Tower.1999.S01E03.720p"),
                Row(6, "hdser", "The.Tower.of.London.S01E03.720p")));

        var torrents = await NewSite().SearchSeriesAsync(SeriesByImdb, default);

        Assert.Equal(["1", "2", "4"], torrents.Select(t => t.Id));
        Assert.Equal(3, _fake.Requests.Count); // The English title is the original one.
    }

    [Fact]
    public async Task A_text_finds_every_series_whatever_its_name()
    {
        _fake.Answer = _ => Html(ListPage(Row(1, "hd_hun", "A.Torony.2003"), Row(2, "hdser_hun", "Valami.Mas.2009.11.12", imdb: "tt0000002")));

        Assert.Equal("2", Assert.Single(await NewSite().SearchSeriesTextAsync("a torony&", default)).Id);
        Assert.EndsWith("&mire=a%20torony%26&miben=name", Assert.Single(_fake.Requests));
    }

    [Fact]
    public async Task Nothing_found_is_not_the_same_as_an_unknown_page()
    {
        _fake.Answer = _ => Html("""<title>nCore | x</title><div class="lista_mini_error">Nincs találat!</div>""");
        Assert.Empty(await NewSite().SearchMovieAsync(ByImdb, default));

        _fake.Answer = _ => Html("<title>nCore | x</title><p>Maintenance</p>");
        await Assert.ThrowsAsync<SiteLayoutException>(() => NewSite().SearchMovieAsync(ByImdb, default));

        _fake.Answer = _ => Html(ListPage(Row(1, "hd", "The.Tower.2019", size: "big")));
        await Assert.ThrowsAsync<SiteLayoutException>(() => NewSite().SearchMovieAsync(ByImdb, default));
    }

    [Fact]
    public async Task An_expired_session_asks_for_a_login()
    {
        _fake.Answer = _ => Redirect("login.php?honnan=/torrents.php");
        await Assert.ThrowsAsync<SiteLoginRequiredException>(() => NewSite().SearchMovieAsync(ByImdb, default));

        _fake.Answer = _ => Html(LoginPage);
        await Assert.ThrowsAsync<SiteLoginRequiredException>(() => NewSite().GetTechInfoAsync("1", default));
        await Assert.ThrowsAsync<SiteLoginRequiredException>(() => NewSite().DownloadTorrentAsync("1", default));
    }

    [Fact]
    public async Task Tech_info_is_null_without_an_nfo()
    {
        AnswerTechInfo(NoNfo, "Egy film.");
        Assert.Null(await NewSite().GetTechInfoAsync("7", default));

        AnswerTechInfo("<pre>Audio: Hungarian\nSubtitles: English</pre>", "");
        Assert.Equal(["hu"], (await NewSite().GetTechInfoAsync("7", default))!.AudioLanguages);
        // The description is not needed then.
        Assert.Equal("GET /ajax.php?action=nfo&id=7&details=1", _fake.Requests[^1]);

        _fake.Answer = _ => Html("<p>?</p>");
        await Assert.ThrowsAsync<SiteLayoutException>(() => NewSite().GetTechInfoAsync("7", default));
        _fake.Answer = request => Html(request.Contains("nfo") ? $"""<div class="torrent_leiras">{NoNfo}</div>""" : "<p>?</p>");
        await Assert.ThrowsAsync<SiteLayoutException>(() => NewSite().GetTechInfoAsync("7", default));
    }

    [Theory]
    [InlineData(NoNfo, "Hangsáv: Magyar 2.0<br />Felirat: angol", "hu", "en", null)]
    [InlineData("<pre>Width: 1 920 pixels\nHeight: 804 pixels\nAudio: English</pre>", "Hangsáv: magyar<br>Feliratok: magyar, angol<br>640x480", "en", "en hu", 804)] // The NFO wins.
    [InlineData("<pre>Subtitles: English</pre>", "Eredeti release!", "", "en", null)]
    [InlineData(NoNfo, "<table><tr><td>Hangsáv:</td><td>magyar</td></tr></table><div>Felirat</div>: angol", "hu", "en", null)]
    [InlineData(NoNfo, "Hangsáv: Magyar 2.0<br>Felirat: Nincs<br><br>Angol karácsonyi történet.", "hu", "", null)]
    [InlineData(NoNfo, "Hangsáv: Magyar 2.0<br>Felirat: magyar<br>Angol karácsonyi történet.", "hu", "hu", null)]
    // These are on other sites.
    [InlineData(NoNfo, "Hangsáv: angol<br>Felirat: magyar, <a href='https://x.example'>https://x.example/film.srt</a>", "en", "", null)]
    [InlineData(NoNfo, "Hangsáv: angol<br>Felirat:<br>https://x.example/film.srt<br>Magyar, angol koprodukció.", "en", "", null)]
    public async Task The_description_fills_what_the_nfo_leaves_open(string nfo, string description, string audio, string subtitles, int? height)
    {
        AnswerTechInfo(nfo, description);
        var info = (await NewSite().GetTechInfoAsync("7", default))!;

        Assert.Equal((audio, subtitles, height), (string.Join(' ', info.AudioLanguages.Order()), string.Join(' ', info.SubtitleLanguages.Order()), info.VideoHeight));
        Assert.Equal(["GET /ajax.php?action=nfo&id=7&details=1", "GET /torrents.php?action=details&id=7"], _fake.Requests);
    }

    private const string NoNfo = "<p><br>Ehhez a torrenthez nem tartozik NFO!</p>";

    private void AnswerTechInfo(string nfo, string description) => _fake.Answer = request => Html(request.Contains("action=nfo")
        ? $"""<div class="torrent_leiras">{nfo}</div>"""
        : $"""<div class="torrent_reszletek">Típus: Film</div><div class="torrent_leiras">Cím</div><div class="torrent_leiras proba42">{description}</div>""");

    [Fact]
    public async Task A_torrent_is_downloaded_with_the_passkey_of_the_page()
    {
        var torrent = "d8:announce3:url4:infod4:name1:xee"u8.ToArray();
        _fake.Answer = request => request.Contains("action=download") ? Bytes(torrent) : Html(ListPage());

        Assert.Equal(torrent, await NewSite().DownloadTorrentAsync("42", default));
        Assert.Equal(["GET /torrents.php", $"GET /torrents.php?action=download&id=42&key={Passkey}"], _fake.Requests);
    }

    [Fact]
    public async Task Failed_downloads_do_not_reveal_the_passkey()
    {
        Func<HttpResponseMessage>[] failures =
        [
            () => Html($"<p>{Passkey}</p>"),
            () => Redirect($"/x.php?key={Passkey}"),
            () => new(HttpStatusCode.NotFound),
            () => throw new HttpRequestException("connection lost"),
        ];
        foreach (var failure in failures)
        {
            _fake.Answer = request => request.Contains("action=download") ? failure() : Html(ListPage());

            var error = await Assert.ThrowsAnyAsync<Exception>(() => NewSite().DownloadTorrentAsync("42", default));

            Assert.Contains(Passkey, _fake.Requests[^1]);
            Assert.DoesNotContain(Passkey, error.ToString());
        }
    }

    [Fact]
    public async Task A_login_is_kept_for_the_next_start()
    {
        _fake.Answer = _ => Redirect("index.php", "PHPSESSID=s1; path=/", "nick=me; expires=Fri, 01 Jan 2100 00:00:00 GMT; Max-Age=99999999; path=/; domain=.ncore.pro");
        await NewSite().LoginAsync(Credentials, "123456", default);

        Assert.Equal(["POST /login.php nev=me&pass=p%26w&set_lang=hu&submitted=1&ne_leptessen_ki=1&2factor=123456"], _fake.Requests);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(SessionFile));

        _fake.Answer = _ => Html(ListPage());
        await NewSite().SearchMovieAsync(ByImdb, default);
        Assert.Contains("PHPSESSID=s1", _fake.Cookie);
        Assert.Contains("nick=me", _fake.Cookie);
    }

    [Fact]
    public async Task A_rejected_login_is_tried_once_and_keeps_the_old_session()
    {
        await File.WriteAllTextAsync(SessionFile, "nick=old");
        var site = NewSite();

        _fake.Answer = _ => Redirect("login.php?problema=1", "PHPSESSID=new; path=/");
        await Assert.ThrowsAsync<SiteLoginRejectedException>(() => site.LoginAsync(Credentials, null, default));

        Assert.Single(_fake.Requests);
        Assert.DoesNotContain("2factor", _fake.Requests[0]);
        Assert.Equal("nick=old", await File.ReadAllTextAsync(SessionFile));
    }

    [Fact]
    public async Task At_most_two_requests_run_at_once()
    {
        _fake.Delay = TimeSpan.FromMilliseconds(20);
        AnswerTechInfo("x", "y");
        var site = NewSite();

        await Task.WhenAll(Enumerable.Range(1, 8).Select(id => site.GetTechInfoAsync($"{id}", default)));

        Assert.Equal(2, _fake.MostAtOnce);
    }

    [Theory]
    [InlineData(10_000_000_000, 0, 52)]
    [InlineData(10_000_000_000, 0.5, 26)]
    [InlineData(10_000_000_000, 1.7, 0)]
    public void Seed_time_shrinks_with_the_ratio(long bytes, double ratio, double hours) =>
        Assert.Equal(TimeSpan.FromHours(hours), NewSite().RequiredSeedTime(bytes, ratio));

    private static readonly SiteCredentials Credentials = new("me", "p&w");

    private NCoreSite NewSite() => new(SessionFile, _fake);

    private static string ListPage(params string[] content) => $"""
        <html><head><link rel="alternate" href="/rss.php?key={Passkey}" title="x" /><title>nCore | Letöltés</title></head>
        <body><div class="box_torrent_all">{string.Concat(content)}</div>
        {(content.Length == 0 ? "<div class=\"lista_mini_error\">Nincs találat!</div>" : "")}</body></html>
        """;

    private static string Row(
        int id, string category, string name, string nameClass = "torrent_txt", string? imdb = null,
        string date = "2024-07-15<br>20:32:39", string size = "2.5 GiB") => $"""
        <div class="box_torrent">
          <div class="box_alap_img"><a href="/torrents.php?tipus={category}"><img alt="x"></a></div>
          <div class="box_nagy2"><div class="box_nev2">
            <div class="tabla_szoveg"><div class="{nameClass}">
              <a href="torrents.php?action=details&id={id}" title="{name}"><nobr>{name[..5]}...</nobr></a>
              <div class='torrent_txt_also'><div class="siterank"><span title="Cím">Cím</span>
                {(imdb is null ? "" : $"<a class=\"infolink\" href=\"https://redirect.example/?q=https://imdb.com/title/{imdb}/\">imdb</a>")}</div></div>
            </div></div>
            <div class="box_feltoltve2">{date}</div>
            <div class="box_meret2">{size}</div>
            <div class="box_s2"><a href="#">1977</a></div>
            <div class="box_l2"><a href="#">4</a></div>
          </div></div>
        </div>
        """;

    private static HttpResponseMessage Html(string html) =>
        new() { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private static HttpResponseMessage Bytes(byte[] content) => new() { Content = new ByteArrayContent(content) };

    private static HttpResponseMessage Redirect(string location, params string[] cookies)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(location, UriKind.Relative);
        response.Headers.Add("Set-Cookie", cookies);
        return response;
    }

    private sealed class FakeSite : HttpMessageHandler
    {
        private int _running;

        public Func<string, HttpResponseMessage> Answer { get; set; } = _ => new(HttpStatusCode.NotFound);
        public TimeSpan Delay { get; set; }
        public List<string> Requests { get; } = [];
        public string Cookie { get; private set; } = "";
        public int MostAtOnce { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : " " + await request.Content.ReadAsStringAsync(ct);
            var line = $"{request.Method} {request.RequestUri!.PathAndQuery}{body}";
            lock (Requests)
            {
                Requests.Add(line);
                Cookie = string.Join("; ", request.Headers.GetValues("Cookie"));
                MostAtOnce = Math.Max(MostAtOnce, ++_running);
            }
            await Task.Delay(Delay, ct);
            lock (Requests)
                _running--;
            return Answer(line);
        }
    }
}
