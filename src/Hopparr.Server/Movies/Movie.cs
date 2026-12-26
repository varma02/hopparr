namespace Hopparr.Server.Movies;

/// <summary>What TMDB knows about a movie. Requests keep a copy.</summary>
/// <param name="HungarianTitle">The original title when TMDB has no Hungarian one.</param>
/// <param name="EnglishTitle">The original title when TMDB has no English one. Names the files in the library.</param>
/// <param name="OriginalLanguage">ISO 639-1 code.</param>
/// <param name="Year">Of the first release anywhere.</param>
/// <param name="RuntimeMinutes">Null when unknown.</param>
public sealed record Movie(
    int TmdbId,
    string? ImdbId,
    string HungarianTitle,
    string EnglishTitle,
    string OriginalTitle,
    string OriginalLanguage,
    int Year,
    int? RuntimeMinutes,
    string? PosterUrl)
{
    public string TitleIn(Language language) => language == Language.Hungarian ? HungarianTitle : EnglishTitle;
}

/// <summary>A language of the user interface.</summary>
/// <param name="Locale">TMDB's name for it.</param>
public sealed record Language(string Locale)
{
    public static Language Hungarian { get; } = new("hu-HU");
    public static Language English { get; } = new("en-US");

    /// <summary>Lets endpoints take the language as a parameter: ?lang=hu is Hungarian, anything else English.</summary>
    public static ValueTask<Language?> BindAsync(HttpContext context) =>
        ValueTask.FromResult<Language?>(context.Request.Query["lang"] == "hu" ? Hungarian : English);
}

/// <param name="FirstHomeRelease">The first digital or disc release in any country, also when it is in the future.</param>
/// <param name="IsStreaming">A streaming platform, shop or rental lists it in some country.</param>
/// <param name="FirstCinemaRelease">Falls back to TMDB's main release date when no country has a cinema date.</param>
/// <param name="IsErotic">What TMDB does not mark as adult, although nobody expects it among the search results.</param>
public sealed record MovieDetails(
    Movie Movie,
    DateOnly? FirstHomeRelease,
    bool IsStreaming,
    DateOnly FirstCinemaRelease,
    string? HungarianOverview,
    string? EnglishOverview,
    bool IsErotic)
{
    /// <summary>TMDB's. It has names for them in each language.</summary>
    public IReadOnlyList<int> GenreIds { get; init; } = [];

    public MovieHit ShowIn(Language language) => new(
        Movie.TmdbId, Movie.TitleIn(language), language == Language.Hungarian ? HungarianOverview : EnglishOverview, Movie.PosterUrl);

    /// <summary>
    /// Out digitally, on a streaming platform or on disc. TMDB lacks these dates for many older movies, so one year
    /// after the cinema release a movie counts as released too.
    /// </summary>
    public bool IsReleased(DateOnly today) =>
        FirstHomeRelease <= today || IsStreaming || FirstCinemaRelease.AddYears(1) <= today;
}

/// <summary>What a user sees of a movie, in their language.</summary>
public sealed record MovieHit(int TmdbId, string Title, string? Overview, string? PosterUrl);
