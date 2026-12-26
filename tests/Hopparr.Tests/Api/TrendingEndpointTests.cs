using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Hopparr.Server.Api;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Api;

/// <summary>What the home screen shows as trending. Today is 2026-01-10.</summary>
public sealed class TrendingEndpointTests : IAsyncLifetime
{
    private readonly TestServer server = new();

    public Task InitializeAsync() => server.App.StartAsync();

    public Task DisposeAsync() => server.DisposeAsync().AsTask();

    [Fact]
    public async Task Trending_movies_are_those_in_the_library_and_those_that_can_be_requested()
    {
        AddTrendingMovie(1, "Vasrét");
        AddTrendingMovie(2, "Csak a mozikban", cinema: "2025-12-20", home: null);
        AddTrendingMovie(3, "Mozikban, de már megvan", cinema: "2025-12-20", home: null);
        AddTrendingMovie(4, "Felnőtteknek");
        await ChangeAsync(4, "adult", "true");
        AddTrendingMovie(5, "Kevesen látták");
        await ChangeAsync(5, "keywords", """{"keywords": [{"id": 155477}]}""");
        AddTrendingMovie(6, "Dátum nélkül");
        await ChangeAsync(6, "release_date", "\"\"");
        AddTrendingMovie(7, "Régi", cinema: "2024-12-01", home: null);
        server.Services.Library.Add(3);
        using var client = Client(User);

        var trending = (await client.GetFromJsonAsync<TrendingMovie[]>("/api/movies/trending?lang=hu"))!;

        Assert.Equal([("Vasrét", false), ("Mozikban, de már megvan", true), ("Régi", false)], trending.Select(t => (t.Movie.Title, t.IsInLibrary)));
        Assert.Equal(
            new MovieResult(1, FakeServices.ImdbId(1), "Vasrét", "Eredeti cím", 2020, null, "https://image.tmdb.org/t/p/w342/poster.jpg", null),
            trending[0].Movie);
    }

    [Fact]
    public async Task A_trending_movie_has_its_request()
    {
        AddTrendingMovie(1, "Vasrét");
        using var user = Client(User);
        using var other = Client(OtherUser);
        await user.PostAsJsonAsync("/api/requests?lang=hu", new CreateRequest(1));

        var own = Assert.Single((await user.GetFromJsonAsync<TrendingMovie[]>("/api/movies/trending?lang=hu"))!).Movie.Request;
        var seen = Assert.Single((await other.GetFromJsonAsync<TrendingMovie[]>("/api/movies/trending?lang=hu"))!).Movie.Request;

        Assert.Equal((RequestStatus.NotFound, true), (own!.Status, own.IsMine));
        Assert.Equal(own with { IsMine = false }, seen);
    }

    [Fact]
    public async Task Trending_series_are_known_by_their_TVDB_ID()
    {
        server.Services.TrendingSeries.AddRange(
        [
            new(901, "The Show", 42, "tt0000200") { HungarianName = "A sorozat" },
            new(902, "Not on TVDB", null, "tt0000201"),
            new(903, "By its IMDb ID", 43, "tt0000202"),
            new(904, "By its TVDB ID", 44, null),
            new(905, "Not started", 45, null) { FirstAired = "2026-01-11" },
            new(906, "Without a date", 46, null) { FirstAired = "" },
            new(907, "For adults", 47, null) { IsAdult = true },
            new(908, "Obscure", 48, null) { IsSoftcore = true, Votes = 49 },
            new(909, "Well known", 49, null) { IsSoftcore = true, Votes = 50 },
        ]);
        server.Services.Series.Add(new SeriesItem(Guid.NewGuid(), "x", "tt0000202", null, "/media/x"));
        server.Services.Series.Add(new SeriesItem(Guid.NewGuid(), "y", null, "44", "/media/y"));
        using var client = Client(User);

        var trending = (await client.GetFromJsonAsync<SeriesResult[]>("/api/series/trending?lang=hu"))!;

        Assert.Equal(
            [("A sorozat", 42, false), ("By its IMDb ID", 43, true), ("By its TVDB ID", 44, true), ("Well known", 49, false)],
            trending.Select(s => (s.Title, s.TvdbId, s.IsInLibrary)));
        Assert.Equal(new SeriesResult(42, "tt0000200", "A sorozat", "The Show", 2021, "About it.", "https://image.tmdb.org/t/p/w342/show.jpg", false), trending[0]);
        Assert.Equal("The Show", (await client.GetFromJsonAsync<SeriesResult[]>("/api/series/trending?lang=en"))![0].Title);
    }

    [Theory]
    [InlineData("movies")]
    [InlineData("series")]
    public async Task Trending_is_remembered_but_the_library_is_not(string kind)
    {
        AddTrendingMovie(1, "Vasrét");
        server.Services.TrendingSeries.Add(new(901, "The Show", 42, "tt0000200"));
        using var client = Client(User);
        await client.GetAsync($"/api/{kind}/trending?lang=hu");
        server.Services.Calls.Clear();
        server.Services.Library.Add(1);
        server.Services.Series.Add(new SeriesItem(Guid.NewGuid(), "x", "tt0000200", null, "/media/x"));
        server.Clock.Advance(TimeSpan.FromSeconds(6));

        var again = await client.GetStringAsync($"/api/{kind}/trending?lang=hu");

        Assert.Contains("\"isInLibrary\":true", again);
        Assert.DoesNotContain("api.themoviedb.org", server.Services.Calls);

        // What does not depend on the language is not asked for again.
        await client.GetAsync($"/api/{kind}/trending?lang=en");
        Assert.Single(server.Services.Calls, "api.themoviedb.org");
    }

    [Theory]
    [InlineData("movies", "api.themoviedb.org")]
    [InlineData("series", "api.themoviedb.org")]
    [InlineData("movies", "jellyfin")]
    [InlineData("series", "jellyfin")]
    public async Task A_service_that_is_away_is_asked_again(string kind, string service)
    {
        AddTrendingMovie(1, "Vasrét");
        server.Services.TrendingSeries.Add(new(901, "The Show", 42, "tt0000200"));
        server.Services.Down.Add(service);
        using var client = Client(User);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync($"/api/{kind}/trending?lang=hu")).StatusCode);

        server.Services.Down.Clear();
        Assert.Single((await client.GetFromJsonAsync<JsonNode[]>($"/api/{kind}/trending?lang=hu"))!);
    }

    private void AddTrendingMovie(int id, string title, string cinema = "2020-01-01", string? home = "2020-06-01")
    {
        server.Services.AddMovie(id, title, cinema: cinema, homeRelease: home);
        server.Services.TrendingMovies.Add(id);
    }

    /// <summary>Changes what TMDB answers about a movie.</summary>
    private async Task ChangeAsync(int id, string key, string json)
    {
        var answer = JsonNode.Parse(await new HttpClient(server.Services).GetStringAsync($"https://api.themoviedb.org/3/movie/{id}?"))!;
        answer[key] = JsonNode.Parse(json);
        server.Services.AddMovieJson(id, answer.ToJsonString());
    }

    private HttpClient Client(Caller caller)
    {
        var client = new HttpClient { BaseAddress = new Uri(server.App.Urls.Single()) };
        client.DefaultRequestHeaders.Add(HopparrHeaders.Secret, "secret");
        client.DefaultRequestHeaders.Add(HopparrHeaders.UserId, caller.UserId.ToString());
        client.DefaultRequestHeaders.Add(HopparrHeaders.IsAdmin, caller.IsAdmin.ToString());
        return client;
    }
}
