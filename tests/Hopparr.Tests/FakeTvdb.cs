using System.Net;
using System.Text.Json;
using Xunit;

namespace Hopparr.Tests;

/// <summary>TVDB with the series a test puts there. Its tokens are "token-1" and so on; only the last one is valid.</summary>
public sealed class FakeTvdb
{
    private readonly List<FakeSeries> all = [];

    public int Logins { get; private set; }

    /// <summary>TVDB does not know Hopparr's API key.</summary>
    public bool RefusesLogin { get; set; }

    /// <summary>The path and query of every call.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>How many episodes are on one page.</summary>
    public int PageSize { get; set; } = 500;

    public FakeSeries Add(FakeSeries series)
    {
        all.Add(series);
        return series;
    }

    /// <summary>The token stops working, as it does after a month.</summary>
    public void ExpireToken() => Logins++;

    public HttpResponseMessage Answer(HttpRequestMessage request, string body)
    {
        var uri = request.RequestUri!;
        lock (Requests) Requests.Add(uri.PathAndQuery);
        if (uri.AbsolutePath == "/v4/login")
        {
            Assert.Equal("""{"apikey":"tvdb-key"}""", body);
            return RefusesLogin
                ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                : Json(new { status = "success", data = new { token = $"token-{++Logins}" } });
        }
        if (Logins == 0 || request.Headers.Authorization?.ToString() != $"Bearer token-{Logins}")
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);

        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        switch (uri.Segments[2..])
        {
            case ["search"]:
                Assert.Equal("series", query["type"]);
                return Data(all.Where(s => s.Titles.Values.Append(s.Name).Any(t => t.Contains(query["query"]!, StringComparison.OrdinalIgnoreCase))).Select(s => s.SearchJson));
            case ["search/", "remoteid/", var id]:
                return Data(all.Any(s => s.ImdbId == id) ? all.Where(s => s.ImdbId == id).Select(s => new { series = new { id = s.Id } }) : null);
            case ["series/", var id, "extended"] when Find(id) is { } series:
                return Data(series.ExtendedJson);
            case ["series/", var id, "episodes/", "default"] when Find(id) is { } series:
                var page = int.Parse(query["page"]!);
                return Json(new
                {
                    data = new { episodes = series.Episodes.Skip(page * PageSize).Take(PageSize) },
                    links = new { next = series.Episodes.Count > (page + 1) * PageSize ? $"page={page + 1}" : null },
                });
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private FakeSeries? Find(string segment) => all.Find(s => $"{s.Id}" == segment.TrimEnd('/'));

    private static HttpResponseMessage Data(object? data) => Json(new { status = "success", data });

    private static HttpResponseMessage Json(object value) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value)) };
}

/// <param name="Name">In the original language.</param>
/// <param name="ImdbId">Null when TVDB has none.</param>
public sealed record FakeSeries(int Id, string Name, string? ImdbId)
{
    /// <summary>By TVDB's language codes, like the overviews.</summary>
    public Dictionary<string, string> Titles { get; init; } = [];
    public Dictionary<string, string> Overviews { get; init; } = [];
    public string[] Genres { get; init; } = [];
    public string Country { get; init; } = "usa";
    public string Language { get; init; } = "eng";
    public string Status { get; init; } = "Continuing";
    public string? FirstAired { get; init; } = "2021-08-31";
    public string? AirsTime { get; init; } = "21:00";
    public string? Network { get; init; } = "Network";
    public List<object> Episodes { get; } = [];

    /// <param name="aired">Null when it is not announced.</param>
    /// <param name="finale">"season", "midseason" or "series".</param>
    public FakeSeries With(int season, int number, string? aired, string? finale = null)
    {
        Episodes.Add(new { seasonNumber = season, number, name = $"Episode {number}", aired, runtime = 40, finaleType = finale });
        return this;
    }

    private object[] RemoteIds => ImdbId is null
        ? [new { id = "1", sourceName = "TheMovieDB.com" }]
        : [new { id = "1", sourceName = "TheMovieDB.com" }, new { id = ImdbId, sourceName = "IMDB" }];

    public object SearchJson => new
    {
        tvdb_id = $"{Id}", name = Name, first_air_time = FirstAired, network = Network, translations = Titles, overviews = Overviews,
        remote_ids = RemoteIds, image_url = "https://artworks.thetvdb.com/poster.jpg", thumbnail = "https://artworks.thetvdb.com/poster_t.jpg",
    };

    public object ExtendedJson => new
    {
        id = Id, name = Name, image = "https://artworks.thetvdb.com/poster.jpg", firstAired = FirstAired, airsTime = AirsTime,
        originalCountry = Country, originalLanguage = Language, status = new { name = Status }, remoteIds = RemoteIds,
        genres = Genres.Select(name => new { name }),
        translations = new
        {
            nameTranslations = Titles.Select(t => new { language = t.Key, name = $"{t.Value} 2", isAlias = true })
                .Concat(Titles.Select(t => new { language = t.Key, name = t.Value, isAlias = false })),
            overviewTranslations = Overviews.Select(t => new { language = t.Key, overview = t.Value }),
        },
    };
}
