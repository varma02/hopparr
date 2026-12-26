using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hopparr.Server.Shows;
using Microsoft.Extensions.Caching.Memory;

namespace Hopparr.Server.Movies;

/// <param name="apiKey">TMDB's "API key" (v3). It is part of every address, so these are never logged.</param>
public sealed class TmdbClient(HttpClient http, string apiKey, IMemoryCache cache)
{
    /// <summary>Release dates, streaming listings and what is trending change daily at most.</summary>
    private static readonly TimeSpan DetailsLifetime = TimeSpan.FromHours(6);

    /// <summary>
    /// The keyword "softcore". Wider ones, such as "erotic" or "pornography", are also on Basic Instinct and Taxi Driver.
    /// This one is on a few well-known films too, such as Nymphomaniac and the Carry On series, but those have more votes.
    /// </summary>
    private const int SoftcoreKeyword = 155477;
    private const int WellKnownVotes = 50;

    /// <summary>How many calls for one list are made at the same time.</summary>
    private const int CallsAtOnce = 5;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>The first 20 hits, most relevant first.</summary>
    public async Task<IReadOnlyList<MovieHit>> SearchAsync(string query, Language language, CancellationToken ct)
    {
        var key = ("movies", query.Trim().ToLowerInvariant(), language);
        if (cache.TryGetValue(key, out IReadOnlyList<MovieHit>? cached)) return cached!;

        using var response = await http.GetAsync(
            Address($"search/movie?query={Uri.EscapeDataString(query)}&language={language.Locale}&include_adult=false"), ct);
        return cache.Set(key, HitsIn(await ReadAsync<SearchAnswer>(response, ct)), CacheLifetime.Search);
    }

    /// <summary>The 20 movies that are trending this week, without those for adults.</summary>
    public async Task<IReadOnlyList<MovieHit>> GetTrendingMoviesAsync(Language language, CancellationToken ct)
    {
        if (cache.TryGetValue(("trending movies", language), out IReadOnlyList<MovieHit>? cached)) return cached!;

        using var response = await http.GetAsync(Address($"trending/movie/week?language={language.Locale}"), ct);
        return cache.Set(("trending movies", language), HitsIn(await ReadAsync<SearchAnswer>(response, ct)), DetailsLifetime);
    }

    /// <summary>Those of the 20 series trending this week that TVDB has, without those for adults and obscure softcore ones.</summary>
    public async Task<IReadOnlyList<SeriesHit>> GetTrendingSeriesAsync(Language language, CancellationToken ct)
    {
        if (cache.TryGetValue(("trending series", language), out IReadOnlyList<SeriesHit>? cached)) return cached!;

        using var response = await http.GetAsync(Address($"trending/tv/week?language={language.Locale}"), ct);
        var hits = new List<SeriesHit>();
        foreach (var some in (await ReadAsync<TrendingSeries>(response, ct)).Results
            .Where(s => !s.Adult && !(s.Softcore && s.VoteCount < WellKnownVotes)).Chunk(CallsAtOnce))
        {
            hits.AddRange(some.Zip(await Task.WhenAll(some.Select(s => GetSeriesIdsAsync(s.Id, ct))))
                .Where(pair => pair.Second.TvdbId is not null)
                .Select(pair => ToHit(pair.First, pair.Second.TvdbId!.Value, NullIfEmpty(pair.Second.ImdbId))));
        }
        return cache.Set<IReadOnlyList<SeriesHit>>(("trending series", language), hits, DetailsLifetime);

        static SeriesHit ToHit(TrendingShow series, int tvdbId, string? imdbId)
        {
            DateOnly? firstAired = string.IsNullOrEmpty(series.FirstAirDate) ? null : DateOnly.Parse(series.FirstAirDate, CultureInfo.InvariantCulture);
            return new SeriesHit(
                tvdbId, imdbId, series.Name, series.OriginalName, firstAired?.Year, firstAired, NullIfEmpty(series.Overview), PosterUrl(series.PosterPath));
        }
    }

    private async Task<SeriesIds> GetSeriesIdsAsync(int tmdbId, CancellationToken ct)
    {
        if (cache.TryGetValue(("series ids", tmdbId), out SeriesIds? cached)) return cached!;

        using var response = await http.GetAsync(Address($"tv/{tmdbId}/external_ids?"), ct);
        return cache.Set(("series ids", tmdbId), await ReadAsync<SeriesIds>(response, ct), DetailsLifetime);
    }

    private static IReadOnlyList<MovieHit> HitsIn(SearchAnswer answer) => answer.Results
        .Where(r => !r.Adult)
        .Select(r => new MovieHit(r.Id, r.Title, NullIfEmpty(r.Overview), PosterUrl(r.PosterPath)))
        .ToList();

    /// <summary>Null when TMDB does not know the movie, or knows no release date for it at all.</summary>
    public async Task<MovieDetails?> GetMovieAsync(int tmdbId, CancellationToken ct)
    {
        if (cache.TryGetValue(tmdbId, out MovieDetails? cached)) return cached;

        using var response = await http.GetAsync(
            Address($"movie/{tmdbId}?language=hu-HU&append_to_response=release_dates,watch%2Fproviders,translations,keywords"), ct);
        var details = response.StatusCode == HttpStatusCode.NotFound
            ? null
            : ToDetails(await ReadAsync<MovieAnswer>(response, ct));
        return cache.Set(tmdbId, details, DetailsLifetime);
    }

    /// <summary>What the genres of a movie are called in this language.</summary>
    public async Task<IReadOnlyList<string>> GetGenresAsync(MovieDetails movie, Language language, CancellationToken ct)
    {
        if (movie.GenreIds.Count == 0) return [];
        if (!cache.TryGetValue(("genres", language), out Dictionary<int, string>? names))
        {
            using var response = await http.GetAsync(Address($"genre/movie/list?language={language.Locale}"), ct);
            names = cache.Set(("genres", language), (await ReadAsync<GenreList>(response, ct)).Genres.ToDictionary(g => g.Id, g => g.Name), DetailsLifetime);
        }
        return movie.GenreIds.Where(names!.ContainsKey).Select(id => names[id]).ToList();
    }

    /// <returns>The TMDB ID; null when TMDB does not know the IMDb ID, or not as a movie.</returns>
    public async Task<int?> FindAsync(string imdbId, CancellationToken ct)
    {
        using var response = await http.GetAsync(Address($"find/{Uri.EscapeDataString(imdbId)}?external_source=imdb_id"), ct);
        return (await ReadAsync<FindAnswer>(response, ct)).MovieResults.FirstOrDefault()?.Id;
    }

    /// <summary>The Hungarian texts of a series, for those that TVDB lacks. Null when TMDB does not know the IMDb ID as a series.</summary>
    public async Task<SeriesTexts?> FindSeriesTextsAsync(string imdbId, CancellationToken ct)
    {
        using var response = await http.GetAsync(
            Address($"find/{Uri.EscapeDataString(imdbId)}?external_source=imdb_id&language=hu-HU"), ct);
        return (await ReadAsync<FindAnswer>(response, ct)).TvResults?.FirstOrDefault() is { } series
            ? new SeriesTexts(NullIfEmpty(series.Name), NullIfEmpty(series.Overview))
            : null;
    }

    private string Address(string pathAndQuery) => $"https://api.themoviedb.org/3/{pathAndQuery}&api_key={apiKey}";

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new JsonException("TMDB answered with null");
    }

    private static MovieDetails? ToDetails(MovieAnswer answer)
    {
        if (string.IsNullOrEmpty(answer.ReleaseDate)) return null;

        var released = DateOnly.Parse(answer.ReleaseDate, CultureInfo.InvariantCulture);
        // English has a translation per country. The American title is empty when it equals the original one, and then
        // the others must not replace it: "The Avengers" is "Avengers Assemble" in Britain.
        var english = answer.Translations.Translations
            .Where(t => t.Iso6391 == "en")
            .OrderBy(t => t.Iso31661 == "US" ? 0 : 1)
            .ToList();
        var englishTitle = english
            .Where(t => t.Iso31661 == "US" || answer.OriginalLanguage != "en")
            .Select(t => NullIfEmpty(t.Data.Title))
            .FirstOrDefault(title => title is not null);
        var movie = new Movie(
            answer.Id,
            NullIfEmpty(answer.ImdbId),
            answer.Title,
            englishTitle ?? answer.OriginalTitle,
            answer.OriginalTitle,
            answer.OriginalLanguage == "cn" ? "zh" : answer.OriginalLanguage, // TMDB's own code for Cantonese.
            released.Year,
            answer.Runtime is > 0 ? answer.Runtime : null,
            PosterUrl(answer.PosterPath));

        var dates = answer.ReleaseDates.Results.SelectMany(country => country.ReleaseDates).ToList();
        return new MovieDetails(
            movie,
            First(ReleaseType.Digital, ReleaseType.Physical),
            answer.WatchProviders.Results.Count > 0,
            First(ReleaseType.LimitedCinema, ReleaseType.Cinema) ?? released,
            NullIfEmpty(answer.Overview),
            english.Select(t => NullIfEmpty(t.Data.Overview)).FirstOrDefault(overview => overview is not null),
            answer.VoteCount < WellKnownVotes && answer.Keywords.Keywords.Any(k => k.Id == SoftcoreKeyword)) { GenreIds = (answer.Genres ?? []).Select(g => g.Id).ToArray() };

        DateOnly? First(params ReleaseType[] types) => dates
            .Where(d => types.Contains(d.Type))
            .Select(d => (DateOnly?)DateOnly.FromDateTime(d.ReleaseDate.UtcDateTime))
            .Min();
    }

    private static string? PosterUrl(string? path) => path is null ? null : $"https://image.tmdb.org/t/p/w342{path}";

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    // The property names below follow TMDB's JSON keys.
    private sealed record FindAnswer(FoundMovie[] MovieResults, FoundSeries[]? TvResults = null);

    private sealed record FoundMovie(int Id);

    private sealed record FoundSeries(string? Name = null, string? Overview = null);

    private sealed record SearchAnswer(SearchResult[] Results);

    private sealed record SearchResult(int Id, string Title, string? Overview, string? PosterPath, bool Adult = false);

    private sealed record TrendingSeries(TrendingShow[] Results);

    private sealed record TrendingShow(
        int Id, string Name, string OriginalName, string? Overview, string? PosterPath, string? FirstAirDate = null, int VoteCount = 0,
        bool Adult = false, bool Softcore = false);

    private sealed record SeriesIds(int? TvdbId = null, string? ImdbId = null);

    private sealed record MovieAnswer(
        int Id,
        string? ImdbId,
        string Title,
        string OriginalTitle,
        string OriginalLanguage,
        string? Overview,
        string? ReleaseDate,
        int? Runtime,
        string? PosterPath,
        int VoteCount,
        CountryList ReleaseDates,
        [property: JsonPropertyName("watch/providers")] ProviderList WatchProviders,
        TranslationList Translations,
        KeywordList Keywords,
        Genre[]? Genres = null);

    private sealed record GenreList(Genre[] Genres);

    private sealed record Genre(int Id, string Name);

    private sealed record CountryList(Country[] Results);

    private sealed record Country(CountryRelease[] ReleaseDates);

    private sealed record CountryRelease(DateTimeOffset ReleaseDate, ReleaseType Type);

    /// <summary>A festival premiere (1) and a TV broadcast (6) are neither a cinema nor a home release.</summary>
    private enum ReleaseType { Premiere = 1, LimitedCinema, Cinema, Digital, Physical, Tv }

    /// <param name="Results">By country code. A country without any offer is not listed.</param>
    private sealed record ProviderList(Dictionary<string, JsonElement> Results);

    private sealed record KeywordList(Keyword[] Keywords);

    private sealed record Keyword(int Id);

    private sealed record TranslationList(Translation[] Translations);

    private sealed record Translation(
        [property: JsonPropertyName("iso_639_1")] string Iso6391,
        [property: JsonPropertyName("iso_3166_1")] string Iso31661,
        TranslationData Data);

    private sealed record TranslationData(string? Title, string? Overview = null);
}

/// <param name="Title">In another language when TMDB has no Hungarian one either.</param>
public sealed record SeriesTexts(string? Title, string? Overview);
