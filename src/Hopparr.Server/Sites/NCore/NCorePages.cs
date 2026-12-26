using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace Hopparr.Server.Sites.NCore;

/// <summary>Reads nCore's HTML. Anything unexpected is a <see cref="SiteLayoutException"/>.</summary>
internal static partial class NCorePages
{
    public const string SiteId = "ncore";

    private static readonly TimeZoneInfo SiteTime = TimeZoneInfo.FindSystemTimeZoneById("Europe/Budapest");

    private static readonly Dictionary<string, (TorrentFormat Format, bool IsHungarian)> MovieCategories = new()
    {
        ["xvid"] = (TorrentFormat.Sd, false),
        ["xvid_hun"] = (TorrentFormat.Sd, true),
        ["hd"] = (TorrentFormat.Hd, false),
        ["hd_hun"] = (TorrentFormat.Hd, true),
        ["dvd"] = (TorrentFormat.DvdImage, false),
        ["dvd_hun"] = (TorrentFormat.DvdImage, true),
        ["dvd9"] = (TorrentFormat.DvdImage, false),
        ["dvd9_hun"] = (TorrentFormat.DvdImage, true),
    };

    private static readonly Dictionary<string, (TorrentFormat Format, bool IsHungarian)> SeriesCategories = new()
    {
        ["xvidser"] = (TorrentFormat.Sd, false),
        ["xvidser_hun"] = (TorrentFormat.Sd, true),
        ["hdser"] = (TorrentFormat.Hd, false),
        ["hdser_hun"] = (TorrentFormat.Hd, true),
        ["dvdser"] = (TorrentFormat.DvdImage, false),
        ["dvdser_hun"] = (TorrentFormat.DvdImage, true),
    };

    /// <summary>Restricts a listing to series.</summary>
    public static readonly string SeriesFilter = $"tipus=kivalasztottak_kozott&kivalasztott_tipus={string.Join(',', SeriesCategories.Keys)}";

    public static bool IsLoginPage(IDocument page) => page.Title == "nCore";

    /// <summary>The secret that authorises downloads. It must not reach logs or exception messages.</summary>
    public static string? Passkey(IDocument page) =>
        page.QuerySelector("link[rel=alternate][href*='rss.php?key=']")?.GetAttribute("href")?.Split("key=")[1];

    public static bool HasPage(IDocument page, int number) =>
        page.QuerySelector($"#pager_bottom a[href*='oldal={number}&']") is not null;

    /// <summary>The movie torrents on a listing page; other categories are left out.</summary>
    public static List<SiteTorrent> Movies(IDocument page) => Torrents(page, MovieCategories);

    /// <summary>The same for series.</summary>
    public static List<SiteTorrent> Series(IDocument page) => Torrents(page, SeriesCategories);

    private static List<SiteTorrent> Torrents(IDocument page, Dictionary<string, (TorrentFormat Format, bool IsHungarian)> categories)
    {
        var rows = page.QuerySelectorAll("div.box_torrent");
        if (rows.Length == 0 && page.QuerySelector("div.lista_mini_error")?.TextContent.Trim() != "Nincs találat!")
            throw new SiteLayoutException(SiteId, "neither torrents nor \"Nincs találat!\" in the listing");

        var torrents = new List<SiteTorrent>();
        foreach (var row in rows)
        {
            var category = Match(CategoryPattern(), Attribute(row, ".box_alap_img a", "href"));
            if (categories.TryGetValue(category, out var kind))
                torrents.Add(Torrent(row, kind.Format, kind.IsHungarian));
        }
        return torrents;
    }

    /// <summary>The NFO or tech info as plain text; null when the torrent has none.</summary>
    public static string? NfoText(IDocument fragment)
    {
        var text = Required(fragment, "div.torrent_leiras").TextContent;
        return string.IsNullOrWhiteSpace(text) || text.Contains("nem tartozik NFO") ? null : text;
    }

    /// <summary>What the uploader wrote on the torrent's own page, line by line. Empty when that is nothing.</summary>
    public static string Description(IDocument page)
    {
        Required(page, "div.torrent_reszletek");
        if (page.QuerySelector("div.torrent_leiras.proba42") is not { } box) return "";
        // These start new lines on the screen, but leave no trace in the text. A line end in the HTML is only a space.
        const char lineEnd = '\u2028';
        foreach (var element in box.QuerySelectorAll("br, div, p, li, tr, td"))
        {
            element.Before(page.CreateTextNode($"{lineEnd}"));
            element.After(page.CreateTextNode($"{lineEnd}"));
        }
        // "Felirat: magyar, https://..." is on another site and not in the torrent. The empty lines keep the story apart from the
        // languages above it: it can begin with "Angol", too.
        return string.Join("\n\n", box.TextContent.Replace('\n', ' ').Split(lineEnd).Select(line => ElsewherePattern().IsMatch(line) ? "elsewhere" : line));
    }

    private static SiteTorrent Torrent(IElement row, TorrentFormat format, bool isHungarian)
    {
        const string nameLink = "[class^=torrent_txt] > a[title]";
        var imdbLink = row.QuerySelector("a.infolink")?.GetAttribute("href") ?? "";
        return new SiteTorrent(
            Id: Match(TorrentIdPattern(), Attribute(row, nameLink, "href")),
            Name: Attribute(row, nameLink, "title"),
            SizeBytes: Size(Text(row, ".box_meret2")),
            Seeders: Count(Text(row, ".box_s2")),
            Leechers: Count(Text(row, ".box_l2")),
            UploadedAt: UploadTime(Text(row, ".box_feltoltve2")),
            ImdbId: ImdbPattern().Match(imdbLink) is { Success: true } imdb ? imdb.Value : null,
            IsHungarian: isHungarian,
            Format: format);
    }

    private static long Size(string text)
    {
        var parts = text.Split(' ');
        var power = parts.Length == 2 ? Array.IndexOf(["B", "KiB", "MiB", "GiB", "TiB"], parts[1]) : -1;
        if (power < 0 || !double.TryParse(parts[0], CultureInfo.InvariantCulture, out var number))
            throw new SiteLayoutException(SiteId, $"size \"{text}\"");
        return (long)(number * Math.Pow(1024, power));
    }

    private static int Count(string text) =>
        int.TryParse(text, CultureInfo.InvariantCulture, out var count)
            ? count
            : throw new SiteLayoutException(SiteId, $"peer count \"{text}\"");

    // The date and the time are separated only by a <br>, which leaves no trace in the text.
    private static DateTimeOffset UploadTime(string text) =>
        DateTime.TryParseExact(text, "yyyy-MM-ddHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            ? new DateTimeOffset(local, SiteTime.GetUtcOffset(local))
            : throw new SiteLayoutException(SiteId, $"upload time \"{text}\"");

    private static IElement Required(IParentNode parent, string selector) =>
        parent.QuerySelector(selector) ?? throw new SiteLayoutException(SiteId, $"no {selector}");

    private static string Text(IElement row, string selector) => Required(row, selector).TextContent.Trim();

    private static string Attribute(IElement row, string selector, string name) =>
        Required(row, selector).GetAttribute(name) ?? throw new SiteLayoutException(SiteId, $"no {name} on {selector}");

    private static string Match(Regex pattern, string text) =>
        pattern.Match(text) is { Success: true } match
            ? match.Groups[1].Value
            : throw new SiteLayoutException(SiteId, $"\"{text}\" does not match {pattern}");

    [GeneratedRegex(@"[?&]tipus=(\w+)")]
    private static partial Regex CategoryPattern();

    [GeneratedRegex(@"[?&]id=(\d+)")]
    private static partial Regex TorrentIdPattern();

    [GeneratedRegex(@"://|www\.|letölt", RegexOptions.IgnoreCase)]
    private static partial Regex ElsewherePattern();

    [GeneratedRegex(@"tt\d+")]
    private static partial Regex ImdbPattern();
}
