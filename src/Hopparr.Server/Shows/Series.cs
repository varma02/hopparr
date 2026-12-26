namespace Hopparr.Server.Shows;

/// <summary>What TVDB knows about a series; TMDB fills in Hungarian texts that TVDB lacks. Requests keep a copy.</summary>
/// <param name="ImdbId">Form "tt1234567". The main identifier wherever there is one.</param>
/// <param name="HungarianTitle">The original title when there is no Hungarian one.</param>
/// <param name="EnglishTitle">The original title when there is no English one. Names the files in the library.</param>
/// <param name="OriginalLanguage">ISO 639-1 code.</param>
/// <param name="Year">Of the first episode; null when it has none.</param>
public sealed record Series(
    int TvdbId,
    string? ImdbId,
    string HungarianTitle,
    string EnglishTitle,
    string OriginalTitle,
    string OriginalLanguage,
    int? Year,
    string? PosterUrl)
{
    public string TitleIn(Movies.Language language) => language == Movies.Language.Hungarian ? HungarianTitle : EnglishTitle;
}

/// <param name="Season">In the order in which the series aired. Specials (season 0) are left out everywhere.</param>
/// <param name="AirsAt">Null when no date is announced.</param>
/// <param name="IsFinale">The last episode of its season, according to TVDB.</param>
public sealed record Episode(int Season, int Number, string? Title, DateTimeOffset? AirsAt, int? RuntimeMinutes, bool IsFinale)
{
    /// <summary>TVDB's, which is the same in each of its orders.</summary>
    public int Id { get; init; }

    public bool HasAired(DateTimeOffset now) => AirsAt <= now;
}

/// <param name="HasEnded">No more seasons will come.</param>
/// <param name="Episodes">By season and number.</param>
public sealed record SeriesDetails(
    Series Series, bool HasEnded, string? HungarianOverview, string? EnglishOverview, IReadOnlyList<Episode> Episodes)
{
    /// <summary>In English, which is all that TVDB has.</summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>The types of TVDB's other orders with their names, as in <see cref="EpisodeOrder"/>. Some of them have no episodes.</summary>
    public IReadOnlyList<(string Type, string? Name)> OtherOrders { get; init; } = [];

    public SeriesHit ShowIn(Movies.Language language) => new(
        Series.TvdbId,
        Series.ImdbId,
        Series.TitleIn(language),
        Series.OriginalTitle,
        Series.Year,
        Episodes.Min(e => e.AirsAt) is { } first ? DateOnly.FromDateTime(first.UtcDateTime) : null,
        language == Movies.Language.Hungarian ? HungarianOverview : EnglishOverview,
        Series.PosterUrl);

    public IEnumerable<IGrouping<int, Episode>> Seasons => Episodes.GroupBy(e => e.Season);

    /// <summary>How many episodes of each season have aired.</summary>
    public IReadOnlyDictionary<int, int> EpisodeCounts(DateTimeOffset now) =>
        Episodes.Where(e => e.HasAired(now)).GroupBy(e => e.Season).ToDictionary(s => s.Key, s => s.Count());

    /// <summary>TVDB does not mark every finale. No season takes a longer break without a date for its next episode.</summary>
    private static readonly TimeSpan LongestBreak = TimeSpan.FromDays(21);

    /// <summary>
    /// Every episode has aired, and no more will come: TVDB marks the last one as the finale, a later season has started, the series
    /// has ended, or nothing has been announced for weeks.
    /// </summary>
    public bool IsOver(int season, DateTimeOffset now)
    {
        var episodes = Episodes.Where(e => e.Season == season).ToList();
        return episodes.Count > 0
            && episodes.All(e => e.HasAired(now))
            && (HasEnded
                || episodes[^1].IsFinale
                || episodes.Max(e => e.AirsAt) + LongestBreak <= now
                || Episodes.Any(e => e.Season > season && e.HasAired(now)));
    }
}

/// <summary>What a search finds, in the user's language.</summary>
/// <param name="FirstAired">Null when it has no date.</param>
public sealed record SeriesHit(
    int TvdbId, string? ImdbId, string Title, string OriginalTitle, int? Year, DateOnly? FirstAired, string? Overview, string? PosterUrl);
