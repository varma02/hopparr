using System.Text.RegularExpressions;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Releases;

public enum MovieMatch
{
    Same,
    /// <summary>The title fits, but the name has no year, so it may be another movie with the same title.</summary>
    YearUnknown,
    Other,
}

/// <summary>Tells whether a torrent is a movie: by the IMDb ID when both have one, else by the title and the year.</summary>
public static partial class MovieMatcher
{
    /// <summary>
    /// The same movie is "Title 2019...", also one year off. The year is unknown for "Title" and "Title 1080p...". Something
    /// else after the title means another movie, such as a sequel.
    /// </summary>
    public static MovieMatch Match(SiteTorrent torrent, MovieQuery movie)
    {
        if (torrent.ImdbId is not null && movie.ImdbId is not null)
            return torrent.ImdbId == movie.ImdbId ? MovieMatch.Same : MovieMatch.Other;

        var name = ReleaseName.Normalize(torrent.Name) + " ";
        var afterTitle = new[] { movie.HungarianTitle, movie.OriginalTitle }
            .OfType<string>()
            // "Ocean's Eleven" is "Oceans.Eleven" or "Ocean.s.Eleven".
            .SelectMany(title => new[] { title, title.Replace('\'', ' ').Replace('’', ' ') })
            .Select(title => ReleaseName.Normalize(title) + " ")
            .Where(title => title != " " && name.StartsWith(title, StringComparison.Ordinal))
            .Select(title => name[title.Length..])
            .ToList();
        if (afterTitle.Any(rest => Enumerable.Range(movie.Year - 1, 3).Any(year => rest.StartsWith($"{year} ", StringComparison.Ordinal))))
            return MovieMatch.Same;
        return afterTitle.Any(rest => rest == "" || StartsWithResolution().IsMatch(rest)) ? MovieMatch.YearUnknown : MovieMatch.Other;
    }

    [GeneratedRegex(@"^\d{3,4}[ip] ")]
    private static partial Regex StartsWithResolution();
}
