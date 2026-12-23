using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using System.Text.Json;
using Hopparr.Server.Movies;
using Hopparr.Server.Shows;

namespace Hopparr.Server.Jellyfin;

/// <summary>Talks to Jellyfin 12 with an API key.</summary>
public sealed class JellyfinClient(HttpClient http, Uri url, string apiKey, TimeProvider clock)
{
    private const string Movies = "Movie", Series = "Series", Episodes = "Episode";
    private const string SeriesFields = "fields=ProviderIds,Path";

    /// <summary>Long enough for a user who is typing a search, short enough to notice a new movie or episode at once.</summary>
    private static readonly TimeSpan LibraryLifetime = TimeSpan.FromSeconds(5);

    private Loaded<LibraryIndex>? loadedMovies;
    private Loaded<SeriesIndex>? loadedSeries;
    private readonly ConcurrentDictionary<Guid, Loaded<IReadOnlyList<JellyfinEpisode>>> loadedEpisodes = [];

    /// <summary>
    /// The IDs and paths of all movies. Jellyfin's API has no filter for a certain provider ID, so they are loaded together
    /// and kept briefly.
    /// </summary>
    public async Task<LibraryIndex> GetLibraryAsync(CancellationToken ct)
    {
        if (IsRecent(loadedMovies)) return loadedMovies.Value;

        var now = clock.GetUtcNow();
        var items = (await GetItemsAsync<Item>(Movies, "fields=ProviderIds,Path&enableTotalRecordCount=false", ct)).Items;
        var index = new LibraryIndex(
            items.Where(i => i.ProviderIds.Imdb is not null).ToLookup(i => i.ProviderIds.Imdb!, i => Guid.Parse(i.Id)),
            items.Where(i => i.ProviderIds.Tmdb is not null).ToLookup(i => i.ProviderIds.Tmdb!, i => Guid.Parse(i.Id)),
            items.Select(i => i.Path).OfType<string>().ToHashSet());
        loadedMovies = new Loaded<LibraryIndex>(index, now);
        return index;
    }

    /// <summary>Movies with their media streams.</summary>
    public Task<ItemPage<JellyfinMovie>> GetMoviesAsync(string? search, LibrarySort sort, int start, int count, CancellationToken ct) =>
        GetItemsAsync<JellyfinMovie>(Movies, $"fields=ProviderIds,MediaSources&{PageOf(search, sort, start, count)}", ct);

    public async Task<IReadOnlyList<JellyfinMovie>> GetMoviesAsync(IEnumerable<Guid> itemIds, CancellationToken ct)
    {
        var ids = string.Join(',', itemIds.Select(id => id.ToString("N")));
        // Without any, Jellyfin would return all movies.
        return ids == "" ? [] : (await GetItemsAsync<JellyfinMovie>(Movies, $"fields=ProviderIds,MediaSources&ids={ids}", ct)).Items;
    }

    /// <summary>All series, kept briefly like the movies.</summary>
    public async Task<SeriesIndex> GetSeriesAsync(CancellationToken ct)
    {
        if (IsRecent(loadedSeries)) return loadedSeries.Value;

        var now = clock.GetUtcNow();
        var index = new SeriesIndex((await GetItemsAsync<JellyfinSeries>(Series, $"{SeriesFields}&enableTotalRecordCount=false", ct)).Items);
        loadedSeries = new Loaded<SeriesIndex>(index, now);
        return index;
    }

    public Task<ItemPage<JellyfinSeries>> GetSeriesAsync(string? search, LibrarySort sort, int start, int count, CancellationToken ct) =>
        GetItemsAsync<JellyfinSeries>(Series, $"{SeriesFields}&{PageOf(search, sort, start, count)}", ct);

    /// <summary>
    /// How many episodes a series has, specials included. One file with two episodes counts once. Jellyfin's own field for this,
    /// RecursiveItemCount, is empty for an API key.
    /// </summary>
    public async Task<int> CountEpisodesAsync(string seriesId, CancellationToken ct) =>
        (await GetItemsAsync<Item>(Episodes, $"parentId={seriesId}&isMissing=false&limit=0", ct)).TotalRecordCount;

    /// <summary>The episodes of a series with their media streams, by season and number, kept briefly. Missing ones that Jellyfin only knows of are left out.</summary>
    public async Task<IReadOnlyList<JellyfinEpisode>> GetEpisodesAsync(Guid seriesId, CancellationToken ct)
    {
        if (loadedEpisodes.TryGetValue(seriesId, out var recent) && IsRecent(recent)) return recent.Value;

        var now = clock.GetUtcNow();
        var episodes = (await GetItemsAsync<JellyfinEpisode>(
            Episodes, $"parentId={seriesId:N}&isMissing=false&fields=MediaSources&sortBy=ParentIndexNumber,IndexNumber&enableTotalRecordCount=false", ct)).Items;
        foreach (var old in loadedEpisodes.Where(e => !IsRecent(e.Value))) loadedEpisodes.TryRemove(old);
        loadedEpisodes[seriesId] = new Loaded<IReadOnlyList<JellyfinEpisode>>(episodes, now);
        return episodes;
    }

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

    private static string PageOf(string? search, LibrarySort sort, int start, int count)
    {
        var order = sort switch
        {
            LibrarySort.TitleDescending => "sortBy=SortName&sortOrder=Descending",
            LibrarySort.Added => "sortBy=DateCreated,SortName&sortOrder=Descending,Ascending",
            LibrarySort.Newest => "sortBy=ProductionYear,SortName&sortOrder=Descending,Ascending",
            LibrarySort.Oldest => "sortBy=ProductionYear,SortName&sortOrder=Ascending",
            _ => "sortBy=SortName&sortOrder=Ascending",
        };
        return $"{order}&searchTerm={Uri.EscapeDataString(search ?? "")}&startIndex={start}&limit={count}";
    }

    private bool IsRecent<T>([NotNullWhen(true)] Loaded<T>? loaded) => loaded is not null && clock.GetUtcNow() < loaded.At + LibraryLifetime;

    /// <param name="type">Jellyfin's name for the kind of item.</param>
    private async Task<ItemPage<T>> GetItemsAsync<T>(string type, string parameters, CancellationToken ct)
    {
        using var response = await SendAsync(
            HttpMethod.Get, $"Items?includeItemTypes={type}&recursive=true&enableImages=false&enableUserData=false&{parameters}", ct);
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

    private sealed record Loaded<T>(T Value, DateTimeOffset At);

    private sealed record Item(string Id, ProviderIds ProviderIds, string? Path);

    private sealed record Library(string ItemId, string[] Locations);

    private sealed record User(string Name);
}

/// <param name="ImdbIds">With the items that have them, like <paramref name="TmdbIds"/>.</param>
/// <param name="Paths">Of the videos. A movie with several versions has only one of them here.</param>
public sealed record LibraryIndex(ILookup<string, Guid> ImdbIds, ILookup<string, Guid> TmdbIds, IReadOnlySet<string> Paths)
{
    public bool Contains(Movie movie) => ItemsOf(movie).Any();

    public IEnumerable<Guid> ItemsOf(Movie movie) =>
        (movie.ImdbId is null ? [] : ImdbIds[movie.ImdbId]).Union(TmdbIds[$"{movie.TmdbId}"]);
}

public sealed record SeriesIndex(IReadOnlyList<JellyfinSeries> All)
{
    /// <summary>Usually one, or none. Jellyfin can have a series in several folders.</summary>
    public IReadOnlyList<JellyfinSeries> ItemsOf(Series series) => ItemsOf(series.TvdbId, series.ImdbId);

    public IReadOnlyList<JellyfinSeries> ItemsOf(int tvdbId, string? imdbId) => All
        .Where(s => (imdbId is not null && s.ProviderIds.Imdb == imdbId) || s.ProviderIds.Tvdb == $"{tvdbId}")
        .ToList();
}

// The property names below follow Jellyfin's JSON keys.

/// <param name="TotalRecordCount">Of all pages.</param>
public sealed record ItemPage<T>(T[] Items, int TotalRecordCount);

/// <param name="MediaSources">Its versions.</param>
public sealed record JellyfinMovie(string Id, string Name, int? ProductionYear, ProviderIds ProviderIds, JellyfinMediaSource[] MediaSources);

/// <param name="Path">Its folder.</param>
public sealed record JellyfinSeries(string Id, string Name, int? ProductionYear, ProviderIds ProviderIds, string? Path);

/// <param name="Name">The file's name when Jellyfin has no title for it.</param>
/// <param name="ParentIndexNumber">The season; null when Jellyfin could not tell it, like <paramref name="IndexNumber"/>.</param>
/// <param name="IndexNumberEnd">The last episode of a file with several.</param>
/// <param name="MediaSources">Its versions.</param>
public sealed record JellyfinEpisode(
    string Id, string Name, int? ParentIndexNumber, int? IndexNumber, int? IndexNumberEnd, JellyfinMediaSource[] MediaSources);

public sealed record ProviderIds(string? Imdb, string? Tmdb, string? Tvdb);

public sealed record JellyfinMediaSource(string Id, string Path, long? Size, JellyfinMediaStream[] MediaStreams);

/// <param name="Language">Three letters, such as "hun".</param>
public sealed record JellyfinMediaStream(string Type, string? Language, int? Width, int? Height, bool IsForced);
