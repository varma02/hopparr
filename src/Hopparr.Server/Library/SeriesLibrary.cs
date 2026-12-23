using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Movies;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Library;

/// <summary>A video of an episode in Jellyfin.</summary>
/// <param name="ItemId">Jellyfin's page of the episode.</param>
/// <param name="Season">0 for specials, and for what Jellyfin could not assign to a season.</param>
/// <param name="Numbers">Several for a file with several episodes; empty when Jellyfin could not tell any.</param>
/// <param name="Title">Null when Jellyfin has only the file's name.</param>
public sealed record LibraryEpisode(Guid ItemId, int Season, IReadOnlyList<int> Numbers, string? Title, LibraryVersion File);

/// <summary>The series that Jellyfin has: lists them and deletes the files of their episodes.</summary>
public sealed class SeriesLibrary(
    JellyfinClient jellyfin, LibraryFolders folders, QBittorrentClient qBittorrent, ITorrentSite site, ILogger<SeriesLibrary> logger)
    : LibraryFiles(jellyfin, folders.Series, folders, qBittorrent, site, logger)
{
    public async Task<LibrarySeriesPage> GetPageAsync(string? search, LibrarySort sort, int start, CancellationToken ct)
    {
        if (ImdbId.In(search) is { } imdbId)
        {
            var found = (await Jellyfin.GetSeriesAsync(ct)).All.Where(s => s.ProviderIds.Imdb == imdbId).ToList();
            return new LibrarySeriesPage(await ShowAsync(found.Skip(start), ct), found.Count);
        }
        var page = await Jellyfin.GetSeriesAsync(search, sort, start, PageSize, ct);
        return new LibrarySeriesPage(await ShowAsync(page.Items, ct), page.TotalRecordCount);
    }

    /// <summary>
    /// The episodes that can be watched: Jellyfin has them, and their file is there. What was imported a moment ago is missing until
    /// Jellyfin has scanned it.
    /// </summary>
    public async Task<IReadOnlyList<LibraryEpisode>> GetEpisodesAsync(Series series, CancellationToken ct)
    {
        var episodes = new List<LibraryEpisode>();
        foreach (var item in (await Jellyfin.GetSeriesAsync(ct)).ItemsOf(series))
            episodes.AddRange(await GetEpisodesAsync(Guid.Parse(item.Id), ct));
        return episodes.Where(e => e.File.Kind is not (LibraryFileKind.BrokenLink or LibraryFileKind.Missing)).ToList();
    }

    /// <summary>Where Jellyfin has the series, for the <see cref="SeriesImporter"/>.</summary>
    public async Task<IReadOnlyList<string>> GetFoldersAsync(Series series, CancellationToken ct) =>
        (await Jellyfin.GetSeriesAsync(ct)).ItemsOf(series).Select(s => s.Path).OfType<string>().ToList();

    public async Task<IReadOnlyList<LibrarySeasonView>> GetSeasonsAsync(Guid itemId, CancellationToken ct)
    {
        if ((await Jellyfin.GetSeriesAsync(ct)).All.All(s => Guid.Parse(s.Id) != itemId)) throw new ApiException(ErrorCode.SeriesNotFound);
        return (await GetEpisodesAsync(itemId, ct))
            .GroupBy(e => e.Season, e => new LibraryEpisodeView(e.Numbers, e.Title, e.File))
            .OrderBy(s => s.Key)
            .Select(s => new LibrarySeasonView(s.Key, s.ToList()))
            .ToList();
    }

    /// <summary>What deleting these files together would do, as things are now.</summary>
    public async Task<DeletionPreview> PreviewDeletionAsync(Guid itemId, EpisodeFiles files, CancellationToken ct)
    {
        if (files.VersionIds.Count == 0) throw new ApiException(ErrorCode.InvalidInput);
        var present = (await GetEpisodesAsync(itemId, ct)).Select(e => e.File).DistinctBy(f => f.VersionId).ToDictionary(f => f.VersionId);
        var chosen = files.VersionIds.Distinct()
            .Select(id => present.GetValueOrDefault(id) ?? throw new ApiException(ErrorCode.SeriesNotFound))
            .ToList();
        chosen.ForEach(RequireChangeable);
        return await PreviewDeletionAsync(chosen.ConvertAll(f => f.Path), ct) with { LinkTarget = null };
    }

    /// <summary>Deletes these files, unless something is not as the admin saw it in the preview.</summary>
    public async Task<DeletionResult> DeleteAsync(Guid itemId, DeleteEpisodeFiles accepted, CancellationToken ct)
    {
        var preview = await PreviewDeletionAsync(itemId, new EpisodeFiles(accepted.VersionIds), ct);
        return preview.Files.ToHashSet().SetEquals(accepted.Files)
            ? await DeleteAsync(preview, accepted.Torrents, accepted.OtherLinks)
            : throw new ApiException(ErrorCode.LibraryChanged);
    }

    private async Task<IReadOnlyList<LibraryEpisode>> GetEpisodesAsync(Guid itemId, CancellationToken ct) =>
        (await Jellyfin.GetEpisodesAsync(itemId, ct)).SelectMany(Show).ToList();

    private IEnumerable<LibraryEpisode> Show(JellyfinEpisode episode)
    {
        IReadOnlyList<int> numbers = episode.IndexNumber is { } first
            ? Enumerable.Range(first, Math.Max(1, (episode.IndexNumberEnd ?? first) - first + 1)).ToList()
            : [];
        return Show(episode.MediaSources).Select(file => new LibraryEpisode(
            Guid.Parse(episode.Id),
            episode.ParentIndexNumber ?? 0,
            numbers,
            episode.Name == Path.GetFileNameWithoutExtension(file.Path) ? null : episode.Name,
            file));
    }

    private async Task<IReadOnlyList<LibrarySeriesView>> ShowAsync(IEnumerable<JellyfinSeries> series, CancellationToken ct) =>
        await Task.WhenAll(series.Select(async s => Show(s, await Jellyfin.GetEpisodesAsync(Guid.Parse(s.Id), ct))));

    private static LibrarySeriesView Show(JellyfinSeries series, IReadOnlyList<JellyfinEpisode> episodes) => new(
        Guid.Parse(series.Id),
        series.Name,
        series.ProductionYear,
        string.IsNullOrEmpty(series.ProviderIds.Imdb) ? null : series.ProviderIds.Imdb,
        int.TryParse(series.ProviderIds.Tvdb, out var tvdbId) ? tvdbId : null,
        episodes.Select(e => e.ParentIndexNumber).Where(season => season > 0).Distinct().Count(),
        episodes.Count,
        episodes.Sum(e => e.MediaSources.Sum(file => file.Size ?? 0)));
}
