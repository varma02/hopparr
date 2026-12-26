using Hopparr.Server.Library;
using Hopparr.Server.Releases;

namespace Hopparr.Server.Shows;

/// <summary>
/// Another order that TVDB has for the episodes of a series. Hopparr uses the default one everywhere, but the site can number the
/// seasons by this one. Then what a name there says is translated where it is read, and only there.
/// </summary>
/// <param name="Type">TVDB's word for it, such as "dvd".</param>
/// <param name="Name">What it is for this series, such as "Netflix Order"; null when TVDB does not say.</param>
/// <param name="Episodes">By season and number, without its specials.</param>
public sealed record EpisodeOrder(string Type, string? Name, IReadOnlyList<OrderedEpisode> Episodes)
{
    /// <summary>What a release with this name has, as far as the order knows it.</summary>
    public IReadOnlyList<OrderedEpisode> Find(ReleaseCoverage named) =>
        Episodes.Where(e => named.Includes(e.Season) && (named.IsPack || named.Episodes.Contains(e.Number))).ToList();

    /// <summary>The same episodes in the default order.</summary>
    /// <returns>Null when one of the orders lacks one of them, or when the library cannot have them in one file: they must follow each other.</returns>
    public EpisodeName? Translate(EpisodeName name)
    {
        var found = Episodes.Where(e => e.Season == name.Season && name.Episodes.Contains(e.Number)).ToList();
        var numbers = found.Select(e => e.DefaultNumber).OfType<int>().Order().ToList();
        return numbers.Count > 0 && numbers.Count == name.Episodes.Count
            && found.TrueForAll(e => e.DefaultSeason == found[0].DefaultSeason) && numbers[^1] - numbers[0] == numbers.Count - 1
            ? new EpisodeName(found[0].DefaultSeason, numbers)
            : null;
    }

    /// <summary>Whether something with this name can be in that season of the default order. Nobody knows where to put what that lacks.</summary>
    public bool CanBeIn(int season, EpisodeName name)
    {
        var sameSeason = Episodes.Where(e => e.Season == name.Season).ToList();
        var same = sameSeason.Where(e => name.Episodes.Contains(e.Number)).ToList();
        return (same.Count > 0 ? same : sameSeason).Exists(e => e.DefaultSeason is null || e.DefaultSeason == season);
    }
}

/// <summary>The number of an episode in an <see cref="EpisodeOrder"/>, and in the default one.</summary>
/// <param name="DefaultSeason">
/// Null, like <paramref name="DefaultNumber"/>, when it is a special there or does not exist, as with a series that was cut into other
/// episodes for a streaming service.
/// </param>
public sealed record OrderedEpisode(int Season, int Number, int? DefaultSeason, int? DefaultNumber);
