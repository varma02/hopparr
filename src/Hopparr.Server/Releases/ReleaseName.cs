using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Hopparr.Server.Releases;

/// <summary>What a torrent name says about the release. Every value is only a hint; tech info is more reliable.</summary>
/// <param name="Tags">The normalized part after the title, so words of the title are never read as tags.</param>
/// <param name="Resolution">2160, 1080, 720, 576 or 480; null when the name has none.</param>
/// <param name="IsDualLanguage">Has the original audio next to the named language ("German.DL").</param>
/// <param name="IsProper">PROPER, REPACK or RERIP.</param>
/// <param name="IsExtras">Holds bonus material instead of the movie.</param>
public sealed partial record ReleaseName(
    string Tags,
    ReleaseSource Source,
    int? Resolution,
    IReadOnlySet<string> AudioLanguages,
    IReadOnlySet<string> SubtitleLanguages,
    bool IsDualLanguage,
    bool IsProper,
    bool IsExtras)
{
    // All patterns run on normalized text: lower case, no accents, single spaces instead of punctuation.
    // The first match wins, so discs and remuxes come before the plain sources their names also contain.
    private static readonly (ReleaseSource Source, Regex Pattern)[] Sources =
    [
        (ReleaseSource.Workprint, Tag("workprint")),
        (ReleaseSource.Cam, Tag("(hd ?)?cam(rip)?")),
        (ReleaseSource.Telesync, Tag("(hd ?)?ts(rip)?|telesync")),
        (ReleaseSource.Telecine, Tag("(hd ?)?tc|telecine")),
        (ReleaseSource.Screener, Tag("(dvd ?|bd ?|web ?)?scr|screener")),
        (ReleaseSource.DvdDisc, Tag("dvd ?[59r]")),
        (ReleaseSource.BluRayDisc, Tag("bd ?(25|50|66|100)|bdmv|complete (uhd )?blu ?ray")),
        // A disc's own codec name without an encoder or REMUX also means an untouched disc.
        (ReleaseSource.BluRayDisc, new Regex(
            @"^(?!.*\b(remux|[xh] ?26[45]|1080p.*hevc)\b).*\bblu ?ray\b.*\b(avc|hevc|vc ?1|mpeg ?2)\b")),
        (ReleaseSource.Remux, Tag("(bd ?)?remux")),
        (ReleaseSource.BluRay, Tag("blu ?ray|b[dr] ?rip")),
        (ReleaseSource.WebRip, Tag("web ?rip|web ?dl ?rip")),
        (ReleaseSource.WebDl, Tag("web ?dl|web")),
        (ReleaseSource.Tv, Tag("[hsp]dtv(rip)?|tv ?rip")),
        (ReleaseSource.Dvd, Tag("dvd|dvd ?rip")),
    ];

    private static readonly (string Language, Regex Pattern)[] Audio =
    [
        ("hu", Tag("(hun|hungarian|magyar)(?! ?(sub|felirat))|hun ?dub")),
        ("en", Tag("(eng|english|angol)(?! ?(sub|felirat))")),
        ("de", Tag("german(?! ?sub)")),
    ];

    public static ReleaseName Parse(string name) => FromTags(TagsOf(Normalize(name)));

    /// <param name="tags">Normalized, without the title.</param>
    public static ReleaseName FromTags(string tags) => new(
        tags,
        Sources.FirstOrDefault(s => s.Pattern.IsMatch(tags)).Source,
        ResolutionIn(tags),
        Audio.Where(a => a.Pattern.IsMatch(tags)).Select(a => a.Language).ToHashSet(),
        HungarianSubtitles().IsMatch(tags) ? new HashSet<string> { "hu" } : [],
        DualLanguage().IsMatch(tags),
        Proper().IsMatch(tags),
        Extras().IsMatch(tags));

    /// <param name="word">Or a phrase, as an admin typed it.</param>
    public bool HasWord(string word) => $" {Tags} ".Contains($" {Normalize(word)} ");

    /// <summary>Makes titles, names and words comparable: "Élősködők" and "Eloskodok" become equal.</summary>
    public static string Normalize(string text)
    {
        var characters = text.Normalize(NormalizationForm.FormD)
            .Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c is not ('\'' or '’'))
            .Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        return string.Join(' ', string.Concat(characters).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Tags start after the last year, or at the first word that no title contains, such as "1080p".</summary>
    private static string TagsOf(string normalizedName)
    {
        var year = LastYear().Match(normalizedName);
        var afterYear = year.Success ? year.Index + year.Length : normalizedName.Length;
        var technical = TechnicalTag().Match(normalizedName);
        var start = technical.Success ? Math.Min(technical.Index, afterYear) : afterYear;
        return normalizedName[start..].Trim();
    }

    private static int? ResolutionIn(string tags)
    {
        var lines = Lines().Match(tags);
        if (lines.Success) return int.Parse(lines.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
        return UltraHd().IsMatch(tags) ? 2160 : null;
    }

    private static Regex Tag(string pattern) => new($@"\b({pattern})\b");

    // Needs a word before it: in "2012 1080p" the year is the title.
    [GeneratedRegex(@"(?<=\w )(19|20)\d\d\b", RegexOptions.RightToLeft)]
    private static partial Regex LastYear();

    [GeneratedRegex(@"\b(\d{3,4}[pi]|4k|uhd|blu ?ray|b[dr]rip|web ?(dl|rip)|hdtv|dvdrip|bd ?(25|50)|dvd ?[59]|[xh] ?26[45]|xvid)\b")]
    private static partial Regex TechnicalTag();

    [GeneratedRegex(@"\b(2160|1080|720|576|480)[pi]\b")]
    private static partial Regex Lines();

    [GeneratedRegex(@"\b(4k|uhd)\b")]
    private static partial Regex UltraHd();

    [GeneratedRegex(@"\b(hun ?sub(s|bed)?|magyar felirat\w*)\b")]
    private static partial Regex HungarianSubtitles();

    [GeneratedRegex(@"\b((?<!web )dl|dual)\b")]
    private static partial Regex DualLanguage();

    [GeneratedRegex(@"\b(proper|repack|rerip)\b")]
    private static partial Regex Proper();

    [GeneratedRegex(@"\b(special features|bonus dis[ck]|extras)\b")]
    private static partial Regex Extras();
}
