using System.Globalization;
using System.Text.RegularExpressions;
using Hopparr.Server.Library;
using Hopparr.Server.Shows;

namespace Hopparr.Server.Releases;

/// <summary>
/// What a downloaded file is called: the names of the folders that it is in and its own. It only tells clear mismatches with the
/// library, because releases often shorten a title or have it in two languages.
/// </summary>
public sealed partial class DownloadName
{
    /// <summary>In any language that Hopparr knows. They say too little about which movie or series it is.</summary>
    private static readonly HashSet<string> FillWords = ["a", "an", "the", "of", "and", "az", "egy", "es"];

    /// <summary>The outermost folder first.</summary>
    private readonly IReadOnlyList<string> parts;

    /// <param name="downloads">The folder of all downloads. Of a file elsewhere, only its own name counts.</param>
    public DownloadName(string file, string downloads)
    {
        var name = file.StartsWith(downloads.TrimEnd('/') + "/", StringComparison.Ordinal) ? Path.GetRelativePath(downloads, file) : Path.GetFileName(file);
        parts = (TorrentContent.IsVideo(name) ? Path.ChangeExtension(name, null) : name).Split('/');
        Release = parts.Select(ReleaseName.Parse).FirstOrDefault(r => r.Source != ReleaseSource.Unknown) ?? ReleaseName.Parse(parts[^1]);
    }

    /// <summary>What it says about the quality and the languages.</summary>
    public ReleaseName Release { get; }

    /// <summary>The release's name, or the file's when there is none.</summary>
    public override string ToString() => parts.FirstOrDefault(IsRelease) ?? parts[^1];

    /// <summary>Whether it is clearly another movie. One name that fits is enough, as in a pack of several movies.</summary>
    public bool IsOtherMovie(IReadOnlyList<string> titles, int? year) =>
        parts.Any(IsRelease) && !parts.Any(part => Fits(part, MovieTitle(part), titles, year, isSeries: false));

    /// <summary>Whether it is clearly another series, or another season of it.</summary>
    /// <param name="year">Of the first episode.</param>
    /// <param name="order">In which the site numbers the episodes; null for the same as in the library.</param>
    public bool IsOtherSeason(IReadOnlyList<string> titles, int? year, int season, EpisodeOrder? order = null)
    {
        // The file knows better than the folder of a pack.
        if (parts.Reverse().Select(EpisodeName.Parse).FirstOrDefault(name => name.Season is not null) is { } named
            && !(order is null ? named.Season == season : order.CanBeIn(season, named))) return true;
        var titled = parts.Where(part => SeriesTitle(part) != "").ToList();
        return titled.Exists(part => IsRelease(part) || EpisodeName.Parse(part).Season is not null)
            && !titled.Exists(part => Fits(part, SeriesTitle(part), titles, year, isSeries: true));
    }

    /// <summary>Has technical tags, unlike a folder such as "Movies" or a file such as "video1".</summary>
    private static bool IsRelease(string part) => ReleaseName.Parse(part) is { Source: not ReleaseSource.Unknown } or { Resolution: not null };

    private static string MovieTitle(string part)
    {
        var name = ReleaseName.Normalize(part);
        return name[..^ReleaseName.Parse(part).Tags.Length].TrimEnd();
    }

    /// <summary>Also without the "1x02" that <see cref="SeriesReleaseName"/> takes for a part of the title.</summary>
    private static string SeriesTitle(string part) => Cross().Replace(SeriesReleaseName.Parse(part).Title, "");

    /// <param name="given">The title in the name, normalized, with the year if there is one.</param>
    private static bool Fits(string part, string given, IReadOnlyList<string> titles, int? year, bool isSeries) => titles.Any(title =>
    {
        var expected = WordsOf(ReleaseName.Normalize(title));
        // The numbers of "Blade Runner 2049" and "2012" are no years.
        var years = Year().Matches(ReleaseName.Normalize(part)).Select(m => m.Value)
            .Where(y => !expected.Contains(y))
            .Select(y => int.Parse(y, CultureInfo.InvariantCulture))
            .ToList();
        var isSameYear = false;
        if (years.Count > 0 && year is { } known)
        {
            // A pack can have the years of its first and its last movie, and a later season can have its own.
            isSameYear = years.Min() - 1 <= known && known <= years.Max() + 1;
            if (!isSameYear && (!isSeries || years.Max() < known)) return false;
        }

        var words = WordsOf(given).Where(word => !years.Exists(y => word == $"{y}")).ToList();
        if (words.Count == 0 || expected.Count == 0) return false;
        if (string.Concat(words) == string.Concat(expected)) return true;
        var common = words.Distinct().Intersect(expected).ToList();
        // "Rocky 2" and "Jaws 2" have only the number in common.
        return common.Exists(word => !word.All(char.IsDigit)) && common.Count * 2 >= (isSameYear ? Math.Min(words.Count, expected.Count) : words.Count);
    });

    private static List<string> WordsOf(string normalized)
    {
        var all = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var telling = all.Where(word => !FillWords.Contains(word)).ToList();
        return telling.Count > 0 ? telling : all;
    }

    [GeneratedRegex(@"\b(19|20)\d\d\b")]
    private static partial Regex Year();

    [GeneratedRegex(@"\b\d{1,2}x\d{2,3}\b.*")]
    private static partial Regex Cross();
}
