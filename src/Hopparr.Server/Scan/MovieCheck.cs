using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Scan;

/// <summary>Looks for problems with a movie of the library: no file, a quality that the profile does not allow, the wrong movie, or wrong folders.</summary>
public sealed class MovieCheck(
    TmdbClient tmdb, MovieStore requests, SettingsStore settings, LibraryService library, LibraryRenamer renamer, LibraryFolders folders, AppConfig config)
{
    /// <summary>Nothing for a movie that is requested: Hopparr is working on it.</summary>
    public async Task<IReadOnlyList<FoundProblem>> FindProblemsAsync(LibraryMovieView movie, CancellationToken ct)
    {
        var tmdbId = movie.TmdbId ?? (movie.ImdbId is null ? null : await tmdb.FindAsync(movie.ImdbId, ct));
        if (tmdbId is not null && requests.GetActive().Any(r => r.Movie.TmdbId == tmdbId)) return [];

        var known = tmdbId is null ? null : (await tmdb.GetMovieAsync(tmdbId.Value, ct))?.Movie;
        var all = known is null ? [] : await library.GetVersionsAsync(known, ct);
        // Jellyfin has a movie several times when it is in several folders. All of them are checked together, once.
        if (all.Any(v => v.ItemId == movie.ItemId))
        {
            if (all.Min(v => v.ItemId) != movie.ItemId) return [];
            movie = movie with { Versions = all.Select(v => v.Version).ToList() };
        }

        var item = ItemOf(movie, tmdbId);
        var folder = known is null ? FolderFinding.OfUnknown(movie.Versions.Select(v => v.Path), folders.Movies) : FolderFinding.Of(await renamer.PlanAsync(known, ct));
        List<FoundProblem> problems = folder is null ? [] : [new FoundProblem(item, ReportProblem.Folder, folder)];

        var playable = movie.Versions.Where(v => v.Kind is not (LibraryFileKind.BrokenLink or LibraryFileKind.Missing)).ToList();
        if (playable.Count == 0)
            return [.. problems, new FoundProblem(item, ReportProblem.NoMedia, new ScanFinding([], movie.Versions.Select(v => v.Path).ToList(), []))];

        var profile = settings.Get().Profile;
        var versions = playable.Select(version =>
        {
            var download = LibraryFolder.TargetOf(version.Path);
            var name = new DownloadName(download ?? version.Path, config.DownloadsPath);
            return (
                Name: name,
                IsDownload: download is not null,
                File: download is null ? version.Path : $"{name}",
                Rejections: Judge(version, name.Release, profile, known?.OriginalLanguage ?? LanguageTier.Original));
        }).ToList();

        // One good version is enough.
        if (versions.TrueForAll(v => v.Rejections.Count > 0))
        {
            problems.Add(new FoundProblem(item, ReportProblem.Quality, new ScanFinding(
                [], versions.Select(v => v.File).Distinct().ToList(), versions.SelectMany(v => v.Rejections).Distinct().ToList())));
        }
        List<string> titles = known is null ? [movie.Title] : [movie.Title, known.HungarianTitle, known.EnglishTitle, known.OriginalTitle];
        var others = versions.Where(v => v.IsDownload && v.Name.IsOtherMovie(titles, known?.Year ?? movie.Year)).Select(v => v.File).Distinct().ToList();
        if (others.Count > 0) problems.Add(new FoundProblem(item, ReportProblem.WrongTitle, new ScanFinding([], others, [])));
        return problems;
    }

    public static ReportedItem ItemOf(LibraryMovieView movie, int? tmdbId) => new(
        movie.ItemId, ReportedKind.Movie, movie.Title, movie.Year, Season: null, Episode: null, EpisodeTitle: null, movie.ItemId, tmdbId, movie.ImdbId);

    /// <summary>By the rules of the automatic search, except the size and the seeders. What nobody can tell is no reason.</summary>
    /// <param name="originalLanguage"><see cref="LanguageTier.Original"/> when it is not known.</param>
    private static List<RejectionReason> Judge(LibraryVersion version, ReleaseName name, QualityProfile profile, string originalLanguage)
    {
        List<RejectionReason> rejections = [];
        if (!IsAllowed(name.Source, version.Resolution ?? name.Resolution, profile)) rejections.Add(RejectionReason.QualityNotAllowed);
        if (profile.BlockedWords.Any(name.HasWord)) rejections.Add(RejectionReason.BlockedWord);

        // Like tech info of the site, what Jellyfin knows is better than the name.
        var audio = version.AudioLanguages.Count > 0 ? version.AudioLanguages
            : name.IsDualLanguage ? [.. name.AudioLanguages, originalLanguage]
            : name.AudioLanguages.ToList();
        var subtitles = version.SubtitleLanguages.Count > 0 ? version.SubtitleLanguages : [.. name.SubtitleLanguages];
        var tier = ReleaseRanker.TierOf(profile, originalLanguage, language => language == LanguageTier.Original || audio.Contains(language), subtitles.Contains);
        if (audio.Count > 0 && tier < 0) rejections.Add(RejectionReason.LanguageNotAccepted);
        return rejections;
    }

    /// <summary>When the source is not known, it is enough that some source is allowed with this resolution.</summary>
    private static bool IsAllowed(ReleaseSource source, int? resolution, QualityProfile profile)
    {
        ReleaseSource[] possible = source == ReleaseSource.Unknown ? Enum.GetValues<ReleaseSource>() : [source];
        var qualities = possible.Select(s => QualityResolver.Resolve(s, resolution)).ToList();
        return qualities.Contains(Quality.Unknown) || qualities.Exists(quality => profile.Qualities.Any(q => q.Quality == quality));
    }
}
