using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Releases;

/// <param name="FirstSeason">Null, like <paramref name="LastSeason"/>, for a whole series ("COMPLETE").</param>
/// <param name="Episodes">In order; empty for whole seasons.</param>
public sealed record ReleaseCoverage(int? FirstSeason, int? LastSeason, IReadOnlyList<int> Episodes)
{
    /// <summary>Named after whole seasons. When the site numbers them in another order, they can be only a part of ours.</summary>
    public bool IsPack { get; init; } = Episodes.Count == 0;

    public bool Includes(int season) => FirstSeason is null || (FirstSeason <= season && season <= LastSeason);

    /// <param name="episode">Of a season that it includes.</param>
    public bool Has(int episode) => Episodes.Count == 0 || Episodes.Contains(episode);
}

/// <summary>What the name of a series torrent says. The part that tells the season separates the title from the tags.</summary>
/// <param name="Title">Normalized, with the year if the name has one there.</param>
/// <param name="Release">The tags, read as for movies.</param>
/// <param name="Coverage">Null when the name does not tell, and for specials, extras, half seasons and daily shows.</param>
public sealed partial record SeriesReleaseName(string Title, ReleaseName Release, ReleaseCoverage? Coverage)
{
    public static SeriesReleaseName Parse(string name)
    {
        name = name.Normalize(NormalizationForm.FormC).Replace('_', ' ');

        if (EpisodePattern().Match(name) is { Success: true } episode)
        {
            var rest = ReleaseName.Normalize(name[(episode.Index + episode.Length)..]);
            // Otherwise the episode's title follows, whose words are not tags.
            var release = FirstTag().IsMatch(rest) ? ReleaseName.FromTags(rest) : ReleaseName.Parse(rest);
            return new SeriesReleaseName(TitleBefore(episode), release with { IsExtras = false }, EpisodesIn(name, episode));
        }

        if (SeasonPattern().Match(name) is { Success: true } season)
            return Pack(season, name[(season.Index + season.Length)..], SeasonsIn(season));

        // "The Complete First Season" is not the whole series, and "S01D02.COMPLETE" is one disc.
        if (CompletePattern().Match(name) is { Success: true } complete && !MentionsSeason().IsMatch(name))
            return Pack(complete, name[complete.Index..], new ReleaseCoverage(null, null, []));

        var unknown = ReleaseName.Parse(name);
        var normalized = ReleaseName.Normalize(name);
        return new SeriesReleaseName(
            normalized[..^unknown.Tags.Length].TrimEnd(),
            unknown with { IsExtras = unknown.IsExtras || BonusTitle().IsMatch(normalized) },
            Coverage: null);

        string TitleBefore(Match marker) => ReleaseName.Normalize(name[..marker.Index]);

        SeriesReleaseName Pack(Match marker, string rest, ReleaseCoverage? coverage)
        {
            var tags = ReleaseName.Normalize(rest);
            // "COMPLETE.BluRay" is a disc, unless an encoder follows: then all seasons or episodes are meant.
            if (Encoder().IsMatch(tags)) tags = Complete().Replace(tags, "");
            var title = TitleBefore(marker);
            var isExtras = ExtrasTag().IsMatch(tags) || title.EndsWith(" bonus", StringComparison.Ordinal);
            return new SeriesReleaseName(
                title,
                ReleaseName.FromTags(tags) with { IsExtras = isExtras },
                isExtras || PartOfSeason().IsMatch(rest) ? null : coverage);
        }
    }

    /// <summary>Named after exactly this series: "Tower S01" and "Tower 2019 S01", but not "Tower of London S01".</summary>
    public bool IsNamedAfter(SeriesQuery series) =>
        new[] { series.HungarianTitle, series.EnglishTitle, series.OriginalTitle }
            .Select(ReleaseName.Normalize)
            .Where(title => title != "")
            .Any(title => Title == title
                || (series.Year is { } first && Enumerable.Range(first - 1, 3).Any(year => Title == $"{title} {year}")));

    private static ReleaseCoverage? EpisodesIn(string name, Match match)
    {
        var season = Numbers(match, "season")[0];
        var numbers = Numbers(match, "episode");
        // "S01E09-S02E03" crosses seasons.
        var isOneSeason = EpisodePattern().Matches(name).All(m => Numbers(m, "season")[0] == season);
        if (season == 0 || numbers.Contains(0) || !isOneSeason) return null;
        return new ReleaseCoverage(season, season, HasDash(match) ? Range(numbers) : numbers.Distinct().Order().ToList());
    }

    private static ReleaseCoverage? SeasonsIn(Match match)
    {
        var seasons = Numbers(match, "season");
        var range = Range(seasons);
        // "S01 S03" is not S02.
        var hasGap = !HasDash(match) && range.Count != seasons.Distinct().Count();
        return seasons.Contains(0) || hasGap ? null : new ReleaseCoverage(range[0], range[^1], []);
    }

    private static List<int> Range(List<int> numbers) => Enumerable.Range(numbers.Min(), numbers.Max() - numbers.Min() + 1).ToList();

    private static bool HasDash(Match match) => match.Value.AsSpan().ContainsAny('-', '–');

    private static List<int> Numbers(Match match, string group) =>
        match.Groups[group].Captures.Select(c => int.Parse(c.ValueSpan, CultureInfo.InvariantCulture)).ToList();

    /// <summary>S01E02, S01E01E02, S01E01-E03, S01E01-03 and S01E01-S01E03.</summary>
    [GeneratedRegex(
        @"\bS(?<season>\d{1,2})\W?E(?<episode>\d{1,4})(?!\d)(?:\W{0,3}(?:S\k<season>\W?)?E(?<episode>\d{1,4})(?!\d)|[-–](?<episode>\d{2,3})\b)*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EpisodePattern();

    /// <summary>S01, S01-S05, S01-05, "Season 1-5", "The Complete 1st Season", "3. évad" and "1-3. évad".</summary>
    [GeneratedRegex(
        """
        (?:(?:\bthe\W+)?\bcomplete\W+)?
        (?: \bS(?<season>\d{1,2})(?:\W{0,3}S(?<season>\d{1,2})|[-–](?<season>\d{1,2}))*\b
          | \bseasons?\W?(?<season>\d{1,2})\b(?:\W?[-–]\W?(?<season>\d{1,2})\b)?
          | \b(?<season>\d{1,2})(?:st|nd|rd|th)(?:\W+and\W+final)?\W+season\b
          | \b(?:(?<season>\d{1,2})\.?\W?(?:[-–]|[ée]s)\W?)?(?<season>\d{1,2})\.?\W?[ée]vad\w* )
        """,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex SeasonPattern();

    /// <summary>In capitals, or before a word that no title goes on with: "The Complete Guide" is a title.</summary>
    [GeneratedRegex(@"\b(?:COMPLETE\b|(?i:complete\W+(?:series|\d{3,4}p|b[dr]\W?rip|blu\W?ray|web|dvd|hdtv))\b)", RegexOptions.CultureInvariant)]
    private static partial Regex CompletePattern();

    [GeneratedRegex(@"season|[ée]vad|\bS\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MentionsSeason();

    /// <summary>What follows the season when it is only a part of it: "Part 1", "Vol. 2", "1-8. rész", "Episode 3".</summary>
    [GeneratedRegex(
        @"^\W*(?:(?:part|vol(?:ume)?|dis[ck]|cour)\b|(?:pt|e|ep|episodes?)\W?\d|\d{1,3}\W*r[ée]sz|\d{1,2}\W?[-–]\W?\d{1,2}\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PartOfSeason();

    // These run on normalized text, like those of ReleaseName.

    [GeneratedRegex(@"^(?:proper|repack|rerip|internal|hun|hungarian|magyar|hun ?sub|hun ?dub|eng|english|german (?:dl|dubbed)|web)\b")]
    private static partial Regex FirstTag();

    [GeneratedRegex(@"\b[xh] ?26[45]\b")]
    private static partial Regex Encoder();

    [GeneratedRegex(@"\bcomplete ")]
    private static partial Regex Complete();

    [GeneratedRegex(@"\b(?:extras?|extrak|bonus|special features|specials)\b")]
    private static partial Regex ExtrasTag();

    [GeneratedRegex(@"(?<=\w )bonus dis[ck]\b")]
    private static partial Regex BonusTitle();
}
