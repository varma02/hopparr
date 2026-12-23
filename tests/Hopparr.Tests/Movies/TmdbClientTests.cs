using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Hopparr.Server.Movies;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace Hopparr.Tests.Movies;

public sealed class TmdbClientTests
{
    private static readonly DateOnly Today = new(2026, 1, 10);

    private readonly FakeServices services = new();
    private readonly TmdbClient client;

    public TmdbClientTests() => client = new TmdbClient(new HttpClient(services), "key", new MemoryCache(new MemoryCacheOptions()));

    [Theory]
    [InlineData("2026-01-10", false, "2025-12-01", true)]   // Digital or disc release today.
    [InlineData("2026-01-11", false, "2025-12-01", false)]  // Announced for tomorrow.
    [InlineData(null, true, "2025-12-01", true)]            // On a streaming platform.
    [InlineData(null, false, "2025-12-01", false)]          // Only in cinemas.
    [InlineData(null, false, "2025-01-10", true)]           // One year after the cinema release.
    [InlineData(null, false, "2025-01-11", false)]
    public void Released_means_at_home_or_a_year_after_the_cinema(string? home, bool isStreaming, string cinema, bool expected)
    {
        var movie = new Movie(1, null, "a", "b", "c", "en", 2025, null, null);
        var details = new MovieDetails(movie, home is null ? null : DateOnly.Parse(home), isStreaming, DateOnly.Parse(cinema), null, null, IsErotic: false);

        Assert.Equal(expected, details.IsReleased(Today));
    }

    [Fact]
    public async Task Reads_a_movie_once()
    {
        services.AddMovie(7, "Vasrét", "Iron Meadow", cinema: "2025-03-01", homeRelease: "2025-05-01");

        var details = await client.GetMovieAsync(7, default);
        await client.GetMovieAsync(7, default);

        Assert.Equal(
            new MovieDetails(
                new Movie(7, "tt0000007", "Vasrét", "Iron Meadow", "Eredeti cím", "en", 2025, 100, "https://image.tmdb.org/t/p/w342/poster.jpg"),
                new DateOnly(2025, 5, 1), IsStreaming: false, new DateOnly(2025, 3, 1), HungarianOverview: null, EnglishOverview: "In English.", IsErotic: false),
            details);
        Assert.Single(services.Calls);
        Assert.Null(await client.GetMovieAsync(8, default));
    }

    [Fact]
    public async Task Remembers_a_search_in_each_language()
    {
        services.AddMovie(7, "Vasrét");

        var hits = await client.SearchAsync("vas", Language.Hungarian, default);
        Assert.Equal(hits, await client.SearchAsync(" Vas", Language.Hungarian, default));
        Assert.Single(services.Calls);

        await client.SearchAsync("vas", Language.English, default);
        Assert.Equal(2, services.Calls.Count);
    }

    [Theory]
    [InlineData("en", "", "Meadow Assemble", "Eredeti cím")]          // American title empty: the same as the original.
    [InlineData("hu", "", "Meadow Assemble", "Meadow Assemble")]
    [InlineData("hu", "Iron Meadow", "Meadow Assemble", "Iron Meadow")]
    [InlineData("hu", "", "", "Eredeti cím")]
    public async Task English_title_prefers_the_american_one(string originalLanguage, string american, string british, string expected)
    {
        services.AddMovie(7, "Vasrét", "Iron Meadow", cinema: "2025-03-01", homeRelease: null);
        var answer = JsonNode.Parse(await new HttpClient(services).GetStringAsync("https://api.themoviedb.org/3/movie/7?"))!;
        answer["original_language"] = originalLanguage;
        answer["translations"] = JsonNode.Parse($$$"""
            {"translations": [
                {"iso_639_1": "en", "iso_3166_1": "GB", "data": {"title": "{{{british}}}"}},
                {"iso_639_1": "en", "iso_3166_1": "US", "data": {"title": "{{{american}}}"}}]}
            """);
        services.AddMovieJson(7, answer.ToJsonString());

        Assert.Equal(expected, (await client.GetMovieAsync(7, default))!.Movie.EnglishTitle);
    }

    /// <summary>Real TMDB answers. They stay private, because they are not ours to publish.</summary>
    [SampleTheory]
    [InlineData(40987, "tt0065067", "A tanú", "A tanú", "hu", 1979, null, "1979-06-06")]
    [InlineData(496243, "tt6751668", "Élősködők", "기생충", "ko", 2019, "2019-08-06", "2019-05-30")]
    [InlineData(693134, "tt15239678", "Dűne: Második rész", "Dune: Part Two", "en", 2024, "2024-04-15", "2024-02-27")]
    public async Task Reads_real_answers(
        int id, string imdbId, string title, string original, string language, int year, string? home, string cinema)
    {
        // The samples were saved without the translations and keywords that Hopparr also asks for.
        var sample = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(SampleDirectory(), $"movie-{id}-hu.json")))!;
        sample["translations"] = JsonNode.Parse("""{"translations": []}""");
        sample["keywords"] = JsonNode.Parse("""{"keywords": []}""");
        services.AddMovieJson(id, sample.ToJsonString());

        var details = (await client.GetMovieAsync(id, default))!;

        Assert.Equal(
            (imdbId, title, original, language, year),
            (details.Movie.ImdbId, details.Movie.HungarianTitle, details.Movie.OriginalTitle, details.Movie.OriginalLanguage, details.Movie.Year));
        Assert.Equal(home is null ? null : DateOnly.Parse(home), details.FirstHomeRelease);
        Assert.Equal(DateOnly.Parse(cinema), details.FirstCinemaRelease);
        Assert.True(details.IsStreaming);
        // Without its one listing, "A tanú" still counts, because its cinema release is long ago.
        Assert.True((details with { IsStreaming = false }).IsReleased(Today));
    }

    [Theory]
    [InlineData(155477, 16, true)]
    [InlineData(155477, 50, false)]  // Well known, like Nymphomaniac.
    [InlineData(445, 16, false)]     // "pornography" is also on films about it.
    public async Task Obscure_softcore_films_count_as_erotic(int keyword, int votes, bool expected)
    {
        services.AddMovie(7, "Vasrét");
        var answer = JsonNode.Parse(await new HttpClient(services).GetStringAsync("https://api.themoviedb.org/3/movie/7?"))!;
        answer["vote_count"] = votes;
        answer["keywords"] = JsonNode.Parse($$"""{"keywords": [{"id": 9951, "name": "alien"}, {"id": {{keyword}}, "name": "x"}]}""");
        services.AddMovieJson(7, answer.ToJsonString());

        Assert.Equal(expected, (await client.GetMovieAsync(7, default))!.IsErotic);
    }

    [Theory]
    [InlineData("tt0065067", "tt0065067")]
    [InlineData(" TT15239678 ", "tt15239678")]
    [InlineData("https://www.imdb.com/title/tt0065067/?ref_=nv_sr_1", "tt0065067")]
    [InlineData("m.imdb.com/title/tt0065067", "tt0065067")]
    [InlineData("tt123", null)]
    [InlineData("the tt0065067 affair", null)]
    [InlineData("Dűne", null)]
    [InlineData(null, null)]
    public void Recognizes_IMDb_IDs(string? text, string? expected) => Assert.Equal(expected, ImdbId.In(text));

    private static string SampleDirectory([CallerFilePath] string thisFile = "") =>
        Path.Combine(Path.GetDirectoryName(thisFile)!, "../../../.private/tmdb-samples");

    private sealed class SampleTheoryAttribute : TheoryAttribute
    {
        public SampleTheoryAttribute()
        {
            if (!Directory.Exists(SampleDirectory())) Skip = "Private TMDB samples are not on this machine.";
        }
    }
}
