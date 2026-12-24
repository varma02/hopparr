using Hopparr.Server.Api;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Releases;
using Hopparr.Server.Shows;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Scan;

/// <summary>Looks for problems with a series of the library: missing episodes and seasons, and episodes of something else.</summary>
public sealed class SeriesCheck(
    TvdbClient tvdb, SeasonService seasons, SeriesLibrary library, SettingsStore settings, AppConfig config, TimeProvider clock)
{
    /// <summary>
    /// Nothing for a season that is requested: Hopparr is working on it. What is missing is only known of a series that TVDB knows.
    /// </summary>
    public async Task<IReadOnlyList<FoundProblem>> FindProblemsAsync(JellyfinSeries series, CancellationToken ct)
    {
        var tvdbId = int.TryParse(series.ProviderIds.Tvdb, out var id) ? id
            : string.IsNullOrEmpty(series.ProviderIds.Imdb) ? (int?)null
            : await tvdb.FindAsync(series.ProviderIds.Imdb, ct);
        var itemId = Guid.Parse(series.Id);
        var (details, overviews) = tvdbId is null ? (null, []) : await FindAsync(tvdbId.Value, ct);
        var requested = overviews.Where(o => o.State == SeasonState.Requested).Select(o => o.Facts.Season).ToHashSet();
        // Also those whose files are gone. Specials are left out everywhere.
        var present = (await library.GetSeasonsAsync(itemId, ct)).Where(s => s.Number > 0).ToList();

        // New episodes take a while to appear.
        var latest = clock.GetUtcNow().AddDays(-settings.Get().MissingEpisodeDays);
        var missing = overviews
            .Where(o => !requested.Contains(o.Facts.Season))
            .Select(o => (o.Facts.Season, Episodes: o.Facts.NotInLibrary.Where(e => e.AirsAt <= latest).Select(e => e.Number).ToList()))
            .Where(s => s.Episodes.Count > 0)
            .ToLookup(s => present.Exists(p => p.Number == s.Season));

        List<FoundProblem> problems = [];
        var gaps = missing[false].Select(s => s.Season).Where(season => present.Exists(p => p.Number > season)).ToList();
        if (gaps.Count > 0) problems.Add(new FoundProblem(Item(ReportedKind.Series, season: null), ReportProblem.MissingSeasons, new ScanFinding(gaps, [], [])));
        problems.AddRange(missing[true].Select(s =>
            new FoundProblem(Item(ReportedKind.Season, s.Season), ReportProblem.MissingEpisodes, new ScanFinding(s.Episodes, [], []))));

        List<string> titles = details is null ? [series.Name] : [series.Name, details.Series.HungarianTitle, details.Series.EnglishTitle, details.Series.OriginalTitle];
        foreach (var season in present.Where(s => !requested.Contains(s.Number)))
        {
            var others = season.Episodes
                .Where(e => e.File.Kind == LibraryFileKind.Link)
                .Select(e => new DownloadName(LibraryFolder.TargetOf(e.File.Path)!, config.DownloadsPath))
                .Where(name => name.IsOtherSeason(titles, details?.Series.Year ?? series.ProductionYear, season.Number))
                .Select(name => $"{name}")
                .Distinct()
                .ToList();
            if (others.Count > 0) problems.Add(new FoundProblem(Item(ReportedKind.Season, season.Number), ReportProblem.WrongTitle, new ScanFinding([], others, [])));
        }
        return problems;

        ReportedItem Item(ReportedKind kind, int? season) => new(
            itemId, kind, series.Name, series.ProductionYear, season, Episode: null, EpisodeTitle: null, itemId, TmdbId: null, series.ProviderIds.Imdb, tvdbId);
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
