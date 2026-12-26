using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Microsoft.Extensions.Caching.Memory;

namespace Hopparr.Server.Shows;

/// <param name="http">Sends its calls through a <see cref="TvdbLogin"/>.</param>
/// <param name="tmdb">Has some of the Hungarian texts that TVDB lacks.</param>
public sealed partial class TvdbClient(HttpClient http, TmdbClient tmdb, IMemoryCache cache)
{
    public static readonly Uri BaseAddress = new("https://api4.thetvdb.com/v4/");

    /// <summary>Air dates change, also shortly before an episode airs.</summary>
    private static readonly TimeSpan DetailsLifetime = TimeSpan.FromHours(3);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectRequiredConstructorParameters = true };

    /// <summary>The first 20 hits, most relevant first, without podcasts and series that have no first air date.</summary>
    public async Task<IReadOnlyList<SeriesHit>> SearchAsync(string query, Language language, CancellationToken ct)
    {
        var key = ("series", query.Trim().ToLowerInvariant(), language);
        if (cache.TryGetValue(key, out IReadOnlyList<SeriesHit>? cached)) return cached!;

        var results = await GetAsync<SearchResult[]>($"search?query={Uri.EscapeDataString(query)}&type=series&limit=20", ct) ?? [];
        IReadOnlyList<SeriesHit> hits = results
            .Where(r => Date(r.FirstAirTime) is not null && !IsPodcast(r))
            .Select(r =>
            {
                var texts = language == Language.Hungarian ? "hun" : "eng";
                var original = Title(r.Name)!;
                var firstAired = Date(r.FirstAirTime);
                return new SeriesHit(
                    r.TvdbId,
                    ImdbIdIn(r.RemoteIds),
                    Title(r.Translations?.GetValueOrDefault(texts)) ?? original,
                    original,
                    firstAired?.Year,
                    firstAired,
                    NullIfEmpty(r.Overviews?.GetValueOrDefault(texts)),
                    NullIfEmpty(r.Thumbnail) ?? NullIfEmpty(r.ImageUrl));
            })
            .ToList();
        return cache.Set(key, hits, CacheLifetime.Search);
    }

    /// <returns>The TVDB ID; null when TVDB does not know the IMDb ID, or knows it as a movie or an episode.</returns>
    public async Task<int?> FindAsync(string imdbId, CancellationToken ct) =>
        (await GetAsync<FoundItem[]>($"search/remoteid/{Uri.EscapeDataString(imdbId)}", ct) ?? [])
            .FirstOrDefault(i => i.Series is not null)?.Series!.Id;

    /// <summary>Null when TVDB does not know the series.</summary>
    public async Task<SeriesDetails?> GetSeriesAsync(int tvdbId, CancellationToken ct)
    {
        if (cache.TryGetValue(("series", tvdbId), out SeriesDetails? cached)) return cached;

        var series = GetAsync<SeriesAnswer>($"series/{tvdbId}/extended?meta=translations&short=true", ct);
        // In the order in which they aired, which is what TVDB calls the default order.
        var episodes = GetEpisodesAsync(tvdbId, EpisodeOrders.Default, ct);
        await Task.WhenAll(series, episodes);
        var details = await series is { } answer ? await ToDetailsAsync(answer, await episodes, ct) : null;
        return cache.Set(("series", tvdbId), details, DetailsLifetime);
    }

    /// <summary>TVDB's other orders, without those that have no episodes or number them like the default one.</summary>
    public async Task<IReadOnlyList<EpisodeOrder>> GetOrdersAsync(SeriesDetails series, CancellationToken ct)
    {
        var tvdbId = series.Series.TvdbId;
        if (cache.TryGetValue(("orders", tvdbId), out IReadOnlyList<EpisodeOrder>? cached)) return cached!;

        var orders = await Task.WhenAll(series.OtherOrders.Select(async kind => new EpisodeOrder(kind.Type, kind.Name,
            (from other in await GetEpisodesAsync(tvdbId, kind.Type, ct)
             join known in series.Episodes on other.Id equals known.Id into known
             from episode in known.DefaultIfEmpty()
             where other.SeasonNumber > 0
             group new OrderedEpisode(other.SeasonNumber, other.Number, episode?.Season, episode?.Number) by (other.SeasonNumber, other.Number) into same
             // A number that stands for two episodes tells nothing.
             where same.Count() == 1
             orderby same.Key
             select same.Single()).ToList())));
        return cache.Set<IReadOnlyList<EpisodeOrder>>(
            ("orders", tvdbId), orders.Where(o => o.Episodes.Any(e => (e.Season, e.Number) != (e.DefaultSeason, e.DefaultNumber))).ToList(), DetailsLifetime);
    }

    private async Task<List<EpisodeAnswer>> GetEpisodesAsync(int tvdbId, string order, CancellationToken ct)
    {
        var episodes = new List<EpisodeAnswer>();
        for (var page = 0; ; page++)
        {
            var answer = await AskAsync<EpisodePage>($"series/{tvdbId}/episodes/{order}?page={page}", ct);
            episodes.AddRange(answer?.Data?.Episodes ?? []);
            if (string.IsNullOrEmpty(answer?.Links?.Next)) return episodes;
        }
    }

    private async Task<T?> GetAsync<T>(string path, CancellationToken ct) where T : class => (await AskAsync<T>(path, ct))?.Data;

    /// <summary>Null when TVDB answers that there is no such thing.</summary>
    private async Task<Answer<T>?> AskAsync<T>(string path, CancellationToken ct) where T : class
    {
        using var response = await http.GetAsync(new Uri(BaseAddress, path), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<Answer<T>>(Json, ct) ?? throw new JsonException("TVDB answered with null");
    }

    private async Task<SeriesDetails> ToDetailsAsync(SeriesAnswer answer, List<EpisodeAnswer> episodes, CancellationToken ct)
    {
        var imdbId = ImdbIdIn(answer.RemoteIds);
        var hungarianTitle = TitleIn("hun");
        var hungarianOverview = OverviewIn("hun");
        if (imdbId is not null && (hungarianTitle is null || hungarianOverview is null))
        {
            var texts = await tmdb.FindSeriesTextsAsync(imdbId, ct);
            hungarianTitle ??= texts?.Title;
            hungarianOverview ??= texts?.Overview;
        }

        var original = Title(answer.Name)!;
        var series = new Series(
            answer.Id,
            imdbId,
            hungarianTitle ?? original,
            TitleIn("eng") ?? original,
            original,
            LanguageCode(answer.OriginalLanguage),
            Date(answer.FirstAired)?.Year,
            NullIfEmpty(answer.Image));
        return new SeriesDetails(
            series,
            answer.Status?.Name == "Ended",
            hungarianOverview,
            OverviewIn("eng"),
            episodes
                .Where(e => e.SeasonNumber > 0)
                .OrderBy(e => e.SeasonNumber).ThenBy(e => e.Number)
                .Select(e => new Episode(
                    e.SeasonNumber,
                    e.Number,
                    NullIfEmpty(e.Name),
                    Date(e.Aired) is { } date ? AirTime.At(date, answer.AirsTime, answer.OriginalCountry) : null,
                    e.Runtime is > 0 ? e.Runtime : null,
                    e.FinaleType is "season" or "series") { Id = e.Id })
                .ToList())
        {
            Genres = (answer.Genres ?? []).Select(g => g.Name).ToArray(),
            // The absolute order has no seasons.
            OtherOrders = (answer.SeasonTypes ?? [])
                .Where(t => t.Id != answer.DefaultSeasonType && t.Type != "absolute")
                .Select(t => (t.Type, NullIfEmpty(t.AlternateName)))
                .ToList(),
        };

        string? TitleIn(string language) => (answer.Translations?.NameTranslations ?? [])
            .Where(t => t.Language == language && !t.IsAlias)
            .Select(t => Title(t.Name))
            .FirstOrDefault(title => title is not null);

        string? OverviewIn(string language) => (answer.Translations?.OverviewTranslations ?? [])
            .Where(t => t.Language == language)
            .Select(t => NullIfEmpty(t.Overview))
            .FirstOrDefault(overview => overview is not null);
    }

    /// <summary>ISO 639-1. TVDB has codes of its own for some Chinese languages.</summary>
    private static string LanguageCode(string? code) => code switch
    {
        null => "",
        "yue" or "zhtw" => "zh",
        _ => Subtitle.LanguageCode(code) ?? code,
    };

    private static string? ImdbIdIn(RemoteId[]? ids) =>
        (ids ?? []).Where(id => id.SourceName == "IMDB").Select(id => ImdbId.In(id.Id)).FirstOrDefault(id => id is not null);

    /// <summary>TVDB files podcasts about a series as series of their own, without a network.</summary>
    private static bool IsPodcast(SearchResult result) =>
        string.IsNullOrEmpty(result.Network) && result.Name.Contains("podcast", StringComparison.OrdinalIgnoreCase);

    /// <summary>Without the year that TVDB adds to a title which several series have: "Alice in Borderland (2020)".</summary>
    private static string? Title(string? text) => NullIfEmpty(text) is { } title ? AddedYear().Replace(title, "") : null;

    private static DateOnly? Date(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    [GeneratedRegex(@"(?<=\S)\s+\((?:19|20)\d\d\)$")]
    private static partial Regex AddedYear();

    // The property names below follow TVDB's JSON keys.
    private sealed record Answer<T>(T? Data, Links? Links = null);

    private sealed record Links(string? Next = null);

    private sealed record FoundItem(FoundSeries? Series = null);

    private sealed record FoundSeries(int Id);

    /// <param name="Translations">Titles by TVDB's language codes, like the <paramref name="Overviews"/>.</param>
    private sealed record SearchResult(
        [property: JsonPropertyName("tvdb_id")] int TvdbId,
        string Name,
        [property: JsonPropertyName("first_air_time")] string? FirstAirTime = null,
        string? Network = null,
        string? Thumbnail = null,
        [property: JsonPropertyName("image_url")] string? ImageUrl = null,
        Dictionary<string, string?>? Translations = null,
        Dictionary<string, string?>? Overviews = null,
        [property: JsonPropertyName("remote_ids")] RemoteId[]? RemoteIds = null);

    private sealed record RemoteId(string? Id, string? SourceName);

    private sealed record SeriesAnswer(
        int Id,
        string Name,
        string? Image = null,
        string? FirstAired = null,
        string? AirsTime = null,
        string? OriginalCountry = null,
        string? OriginalLanguage = null,
        SeriesStatus? Status = null,
        RemoteId[]? RemoteIds = null,
        TranslationLists? Translations = null,
        Genre[]? Genres = null,
        int? DefaultSeasonType = null,
        SeasonType[]? SeasonTypes = null);

    /// <summary>An order of the episodes.</summary>
    private sealed record SeasonType(int Id, string Type, string? AlternateName = null);

    private sealed record Genre(string Name);

    private sealed record SeriesStatus(string? Name = null);

    private sealed record TranslationLists(NameTranslation[]? NameTranslations = null, OverviewTranslation[]? OverviewTranslations = null);

    private sealed record NameTranslation(string Language, string? Name = null, bool IsAlias = false);

    private sealed record OverviewTranslation(string Language, string? Overview = null);

    private sealed record EpisodePage(EpisodeAnswer[]? Episodes = null);

    /// <param name="FinaleType">"season", "midseason" or "series"; null for other episodes.</param>
    private sealed record EpisodeAnswer(
        int Id, int SeasonNumber, int Number, string? Name = null, string? Aired = null, int? Runtime = null, string? FinaleType = null);
}
