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
    /// The IDs and paths of all movies. Jellyfin's API has no filter for a certain provider ID, so they are loaded together
    /// and kept briefly.
    /// </summary>
    public async Task<LibraryIndex> GetLibraryAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (loaded is { } recent && now < recent.At + LibraryLifetime) return recent.Index;

        var items = (await GetItemsAsync<Item>("fields=ProviderIds,Path&enableTotalRecordCount=false", ct)).Items;
        var index = new LibraryIndex(
            items.Select(i => i.ProviderIds.Imdb).OfType<string>().ToHashSet(),
            items.Select(i => i.ProviderIds.Tmdb).OfType<string>().ToHashSet(),
            items.Select(i => i.Path).OfType<string>().ToHashSet());
        loaded = new LoadedLibrary(index, now);
        return index;
    }

    /// <summary>Movies by title, with their media streams.</summary>
    public Task<ItemPage<JellyfinMovie>> GetMoviesAsync(string? search, int start, int count, CancellationToken ct) =>
        GetItemsAsync<JellyfinMovie>(
            $"fields=ProviderIds,MediaSources&sortBy=SortName&searchTerm={Uri.EscapeDataString(search ?? "")}&startIndex={start}&limit={count}", ct);

    public async Task<JellyfinMovie?> FindMovieAsync(Guid itemId, CancellationToken ct) =>
        (await GetItemsAsync<JellyfinMovie>($"fields=ProviderIds,MediaSources&ids={itemId:N}", ct)).Items.SingleOrDefault();

    /// <summary>
    /// Scans the library that a new or deleted path is in, like "Scan library" in Jellyfin's menu. Reporting the change to
    /// Library/Media/Updated leads to the same scan, but a minute later.
    /// </summary>
    public async Task ScanLibraryOfAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "Library/VirtualFolders", ct);
        var library = (await ReadAsync<Library[]>(response, ct))
            .FirstOrDefault(l => l.Locations.Any(location => path.StartsWith(location.TrimEnd('/') + "/", StringComparison.Ordinal)));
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

    private async Task<ItemPage<T>> GetItemsAsync<T>(string parameters, CancellationToken ct)
    {
        using var response = await SendAsync(
            HttpMethod.Get, $"Items?includeItemTypes=Movie&recursive=true&enableImages=false&enableUserData=false&{parameters}", ct);
        return await ReadAsync<ItemPage<T>>(response, ct);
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

    private sealed record LoadedLibrary(LibraryIndex Index, DateTimeOffset At);

    private sealed record Item(ProviderIds ProviderIds, string? Path);

    private sealed record Library(string ItemId, string[] Locations);

    private sealed record User(string Name);
}

/// <param name="Paths">Of the videos. A movie with several versions has only one of them here.</param>
public sealed record LibraryIndex(IReadOnlySet<string> ImdbIds, IReadOnlySet<string> TmdbIds, IReadOnlySet<string> Paths)
{
    public bool Contains(Movie movie) =>
        (movie.ImdbId is not null && ImdbIds.Contains(movie.ImdbId)) || TmdbIds.Contains(movie.TmdbId.ToString());
}

// The property names below follow Jellyfin's JSON keys.

/// <param name="TotalRecordCount">Of all pages.</param>
public sealed record ItemPage<T>(T[] Items, int TotalRecordCount);

/// <param name="MediaSources">Its versions.</param>
public sealed record JellyfinMovie(string Id, string Name, int? ProductionYear, ProviderIds ProviderIds, JellyfinMediaSource[] MediaSources);

public sealed record ProviderIds(string? Imdb, string? Tmdb);

public sealed record JellyfinMediaSource(string Id, string Path, long? Size, JellyfinMediaStream[] MediaStreams);

/// <param name="Language">Three letters, such as "hun".</param>
public sealed record JellyfinMediaStream(string Type, string? Language, int? Height, bool IsForced);
