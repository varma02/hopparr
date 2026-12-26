using Hopparr.Server.Api;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Releases;
using Hopparr.Server.Shows;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Scan;

/// <summary>Looks for problems with a series of the library: missing episodes and seasons, episodes of something else, or wrong folders.</summary>
public sealed class SeriesCheck(
    TvdbClient tvdb, SeasonService seasons, EpisodeOrders orders, SeriesLibrary library, LibraryRenamer renamer, LibraryFolders folders, JellyfinClient jellyfin,
    SettingsStore settings, AppConfig config, TimeProvider clock)
{
    /// <summary>What is missing is only known of a series that TVDB knows.</summary>
    /// <returns>Null when Jellyfin has the series several times, and it is checked as another one of them.</returns>
    public async Task<IReadOnlyList<FoundProblem>?> FindProblemsAsync(JellyfinSeries series, CancellationToken ct)
    {
        var tvdbId = int.TryParse(series.ProviderIds.Tvdb, out var id) ? id
            : string.IsNullOrEmpty(series.ProviderIds.Imdb) ? (int?)null
            : await tvdb.FindAsync(series.ProviderIds.Imdb, ct);
        var itemId = Guid.Parse(series.Id);
        var (details, overviews) = tvdbId is null ? (null, []) : await FindAsync(tvdbId.Value, ct);
        var requested = overviews.Where(o => o.State == SeasonState.Requested).Select(o => o.Facts.Season).ToHashSet();
        // Jellyfin has a series several times when it is in several folders. All of them are checked together, once.
        var items = details is null ? [itemId] : (await jellyfin.GetSeriesAsync(ct)).ItemsOf(details.Series).Select(s => Guid.Parse(s.Id)).Append(itemId).Distinct().ToList();
        if (items.Min() != itemId) return null;

        // Also those whose files are gone. Specials are left out everywhere.
        var present = (await Task.WhenAll(items.Select(id => library.GetSeasonsAsync(id, ct))))
            .SelectMany(all => all)
            .Where(s => s.Number > 0)
            .GroupBy(s => s.Number, (number, same) => new LibrarySeasonView(number, same.SelectMany(s => s.Episodes).ToList()))
            .OrderBy(s => s.Number)
            .ToList();

        // New episodes take a while to appear.
        var latest = clock.GetUtcNow().AddDays(-settings.Get().MissingEpisodeDays);
        var missing = overviews
            .Select(o => (o.Facts.Season, Episodes: o.Facts.NotInLibrary.Where(e => e.AirsAt <= latest).Select(e => e.Number).ToList()))
            .Where(s => s.Episodes.Count > 0)
            .ToLookup(s => present.Exists(p => p.Number == s.Season));

        List<FoundProblem> problems = [];
        var folder = details is null ? FolderFinding.OfUnknown([series.Path ?? ""], folders.Series) : FolderFinding.Of(await renamer.PlanAsync(details.Series, ct));
        // A request renames the folder itself.
        if (folder is not null) problems.Add(new FoundProblem(Item(ReportedKind.Series, season: null), ReportProblem.Folder, folder) { IsRequested = requested.Count > 0 });

        // One that is requested was missing before, and is until all of it has come.
        var comingSeasons = missing.SelectMany(all => all).Select(s => s.Season).Where(requested.Contains).ToList();
        var gaps = missing[false].Select(s => s.Season).Where(season => present.Exists(p => p.Number > season)).Union(comingSeasons).Order().ToList();
        if (gaps.Count > 0)
        {
            problems.Add(new FoundProblem(Item(ReportedKind.Series, season: null), ReportProblem.MissingSeasons, new ScanFinding(gaps, [], []))
            {
                RequestedSeasons = comingSeasons,
            });
        }
        problems.AddRange(missing[true].Select(s =>
            new FoundProblem(Item(ReportedKind.Season, s.Season), ReportProblem.MissingEpisodes, new ScanFinding(s.Episodes, [], [])) { IsRequested = requested.Contains(s.Season) }));

        var order = details is null ? null : await orders.GetAsync(details, ct);
        List<string> titles = details is null ? [series.Name] : [series.Name, details.Series.HungarianTitle, details.Series.EnglishTitle, details.Series.OriginalTitle];
        foreach (var season in present)
        {
            var others = season.Episodes
                .Where(e => e.File.Kind == LibraryFileKind.Link)
                .Select(e => new DownloadName(LibraryFolder.TargetOf(e.File.Path)!, config.DownloadsPath))
                .Where(name => name.IsOtherSeason(titles, details?.Series.Year ?? series.ProductionYear, season.Number, order))
                .Select(name => $"{name}")
                .Distinct()
                .ToList();
            if (others.Count == 0) continue;
            problems.Add(new FoundProblem(Item(ReportedKind.Season, season.Number), ReportProblem.WrongTitle, new ScanFinding([], others, [])) { IsRequested = requested.Contains(season.Number) });
        }
        return problems;

        ReportedItem Item(ReportedKind kind, int? season) => ItemOf(series) with { Kind = kind, Season = season, TvdbId = tvdbId };
    }

    public static ReportedItem ItemOf(JellyfinSeries series)
    {
        var id = Guid.Parse(series.Id);
        return new ReportedItem(
            id, ReportedKind.Series, series.Name, series.ProductionYear, Season: null, Episode: null, EpisodeTitle: null, id, TmdbId: null,
            string.IsNullOrEmpty(series.ProviderIds.Imdb) ? null : series.ProviderIds.Imdb,
            int.TryParse(series.ProviderIds.Tvdb, out var tvdbId) ? tvdbId : null);
    }

    private async Task<(SeriesDetails? Details, IReadOnlyList<SeasonOverview> Seasons)> FindAsync(int tvdbId, CancellationToken ct)
    {
        try
        {
            return await seasons.GetSeriesAsync(tvdbId, ct);
        }
        catch (ApiException e) when (e.Code == ErrorCode.SeriesNotFound)
        {
            return (null, []);
        }
    }
}
