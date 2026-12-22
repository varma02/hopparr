using System.Net.Http.Headers;
using System.Text.Json;
using Hopparr.Server.Movies;

namespace Hopparr.Server.Jellyfin;

/// <summary>Talks to Jellyfin 12 with an API key.</summary>
public sealed class JellyfinClient(HttpClient http, Uri url, string apiKey, TimeProvider clock)
{
    /// <summary>Long enough for a user who is typing a search, short enough to notice a new movie at once.</summary>
    private static readonly TimeSpan LibraryLifetime = TimeSpan.FromSeconds(5);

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
            ct);
        var items = (await ReadAsync<ItemList>(response, ct)).Items;
        var ids = new LibraryIds(
            items.Select(i => i.ProviderIds.Imdb).OfType<string>().ToHashSet(),
            items.Select(i => i.ProviderIds.Tmdb).OfType<string>().ToHashSet());
        loaded = new LoadedLibrary(ids, now);
        return ids;
    }

    /// <summary>
    /// Scans the library that a new folder is in, like "Scan library" in Jellyfin's menu. Reporting the change to
    /// Library/Media/Updated leads to the same scan, but a minute later.
    /// </summary>
    public async Task ScanLibraryOfAsync(string folder, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "Library/VirtualFolders", ct);
        var library = (await ReadAsync<Library[]>(response, ct))
            .FirstOrDefault(l => l.Locations.Any(location => folder.StartsWith(location.TrimEnd('/') + "/", StringComparison.Ordinal)));
        if (library is null)
            await ScanEverythingAsync(ct);
        else
            (await SendAsync(HttpMethod.Post, $"Items/{library.ItemId}/Refresh?metadataRefreshMode=Default&imageRefreshMode=Default", ct)).Dispose();
    }

    /// <summary>The only scan that finds the first movie of a library that was empty until now.</summary>
    public async Task ScanEverythingAsync(CancellationToken ct) =>
        (await SendAsync(HttpMethod.Post, "Library/Refresh", ct)).Dispose();

    public async Task<string> GetUserNameAsync(Guid userId, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, $"Users/{userId}", ct);
        return (await ReadAsync<User>(response, ct)).Name;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string endpoint, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, $"{url.AbsoluteUri.TrimEnd('/')}/{endpoint}");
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

    private sealed record Library(string ItemId, string[] Locations);

    private sealed record User(string Name);
}

public sealed record LibraryIds(IReadOnlySet<string> ImdbIds, IReadOnlySet<string> TmdbIds)
{
    public bool Contains(Movie movie) =>
        (movie.ImdbId is not null && ImdbIds.Contains(movie.ImdbId)) || TmdbIds.Contains(movie.TmdbId.ToString());
}
