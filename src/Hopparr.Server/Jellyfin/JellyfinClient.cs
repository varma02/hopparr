using System.Net.Http.Headers;
using System.Text.Json;
using Hopparr.Server.Movies;

namespace Hopparr.Server.Jellyfin;

/// <summary>Talks to Jellyfin 12 with an API key.</summary>
public sealed class JellyfinClient(HttpClient http, Uri url, string apiKey, TimeProvider clock)
{
    /// <summary>Also the longest delay before a new movie is noticed.</summary>
    private static readonly TimeSpan LibraryLifetime = TimeSpan.FromSeconds(30);

    private LoadedLibrary? loaded;

    /// <summary>
    /// The IDs of all movies. Jellyfin's API has no filter for a certain provider ID, so they are loaded together and
    /// kept briefly.
    /// </summary>
    public async Task<LibraryIds> GetLibraryAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (loaded is { } recent && now < recent.At + LibraryLifetime) return recent.Ids;

        using var response = await SendAsync(
            HttpMethod.Get,
            "Items?includeItemTypes=Movie&recursive=true&fields=ProviderIds&enableImages=false&enableUserData=false&enableTotalRecordCount=false",
            null,
            ct);
        var items = (await ReadAsync<ItemList>(response, ct)).Items;
        var ids = new LibraryIds(
            items.Select(i => i.ProviderIds.Imdb).OfType<string>().ToHashSet(),
            items.Select(i => i.ProviderIds.Tmdb).OfType<string>().ToHashSet());
        loaded = new LoadedLibrary(ids, now);
        return ids;
    }

    /// <summary>Asks Jellyfin to scan a new folder. It starts after its own delay, one minute by default.</summary>
    public async Task ReportAddedAsync(string folder, CancellationToken ct)
    {
        // Jellyfin's own property names are upper case, unlike the web default.
        var body = JsonContent.Create(
            new { Updates = new[] { new { Path = folder, UpdateType = "Created" } } }, options: JsonSerializerOptions.Default);
        using var response = await SendAsync(HttpMethod.Post, "Library/Media/Updated", body, ct);
    }

    public async Task<string> GetUserNameAsync(Guid userId, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, $"Users/{userId}", null, ct);
        return (await ReadAsync<User>(response, ct)).Name;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string endpoint, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, $"{url.AbsoluteUri.TrimEnd('/')}/{endpoint}") { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("MediaBrowser", $"Token=\"{apiKey}\"");
        var response = await http.SendAsync(request, ct);
        return response.EnsureSuccessStatusCode();
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException("Jellyfin answered with null");

    private sealed record LoadedLibrary(LibraryIds Ids, DateTimeOffset At);

    private sealed record ItemList(Item[] Items);

    private sealed record Item(ProviderIds ProviderIds);

    private sealed record ProviderIds(string? Imdb, string? Tmdb);

    private sealed record User(string Name);
}

public sealed record LibraryIds(IReadOnlySet<string> ImdbIds, IReadOnlySet<string> TmdbIds)
{
    public bool Contains(Movie movie) =>
        (movie.ImdbId is not null && ImdbIds.Contains(movie.ImdbId)) || TmdbIds.Contains(movie.TmdbId.ToString());
}
