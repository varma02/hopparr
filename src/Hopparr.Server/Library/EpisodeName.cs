using System.Globalization;
using System.Text.RegularExpressions;

namespace Hopparr.Server.Library;

/// <summary>What the name of a file, folder or torrent says about the episodes in it.</summary>
/// <param name="Season">0 for specials; null when the name tells none, or several.</param>
/// <param name="Episodes">Empty when the name tells none. A file can hold more than one.</param>
public sealed partial record EpisodeName(int? Season, IReadOnlyList<int> Episodes)
{
    /// <param name="name">Without the extension.</param>
    public static EpisodeName Parse(string name)
    {
        if (SeasonAndEpisode().Match(name) is { Success: true } both)
            return new EpisodeName(Number(both.Groups["season"]), Range(both));
        if (Cross().Match(name) is { Success: true } cross)
            return new EpisodeName(Number(cross.Groups["season"]), Range(cross));
        return new EpisodeName(
            Specials().IsMatch(name) ? 0 : SeasonAlone().Match(name) is { Success: true } season ? Number(season.Groups["season"]) : null,
            EpisodeAlone().Match(name) is { Success: true } episode ? Range(episode) : []);
    }

    /// <summary>"E01-E03" and "E01E02E03" are the same three episodes.</summary>
    private static List<int> Range(Match match)
    {
        var first = Number(match.Groups["episode"]);
        var last = match.Groups["last"] is { Success: true } group ? Number(group) : first;
        return last > first ? Enumerable.Range(first, last - first + 1).ToList() : [first];
    }

    private static int Number(Group group) => int.Parse(group.ValueSpan, CultureInfo.InvariantCulture);

    // "S01E02", "s01.e02", "S01E02E03", "S01E02-E03", "S01E02-03", but not "S01E02-720p".
    [GeneratedRegex(
        @"(?<![a-z0-9])s(?<season>\d{1,4})[ ._-]*e(?<episode>\d{1,4})(?:(?:[ ._]?-?[ ._]?e(?<last>\d{1,4}))+|-(?<last>\d\d)(?![a-z0-9]))?(?!\d)",
        RegexOptions.IgnoreCase)]
    private static partial Regex SeasonAndEpisode();

    // "1x02", but not "1920x1080" or "x264".
    [GeneratedRegex(@"(?<![a-z0-9])(?<season>\d{1,2})x(?<episode>\d{2,3})(?![a-z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex Cross();

    // "S01", "Season 1", "1. évad", but neither end of "S01-S05".
    [GeneratedRegex(
        @"(?<![a-z0-9]|\d[ .]*- ?)(?:s|season[ ._]?|évad[ ._]?)(?<season>\d{1,4})(?![a-z0-9]|[ ._]?-[ ._]?s?\d{1,2}(?![a-z0-9]))"
            + @"|(?<![a-z0-9]|\d[ .]*- ?)(?<season>\d{1,2})[ ._]{0,2}(?:season|évad)(?![a-z])",
        RegexOptions.IgnoreCase)]
    private static partial Regex SeasonAlone();

    [GeneratedRegex(@"^specials?$", RegexOptions.IgnoreCase)]
    private static partial Regex Specials();

    // "E02", "Episode 2", "2. rész", for a name that leaves the season to its folder.
    [GeneratedRegex(
        @"(?<![a-z0-9])(?:e|ep|episode|epizód)[ ._]?(?<episode>\d{1,3})(?![a-z0-9])|(?<![a-z0-9])(?<episode>\d{1,3})[ ._]{0,2}(?:rész|epizód)(?![a-z])",
        RegexOptions.IgnoreCase)]
    private static partial Regex EpisodeAlone();
}
