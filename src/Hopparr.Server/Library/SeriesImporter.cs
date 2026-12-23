using System.Globalization;
using Hopparr.Server.Shows;

namespace Hopparr.Server.Library;

/// <param name="VideoPath">The link, or the real file that was there and stays.</param>
/// <param name="IsSkipped">Nothing was linked, because the library holds the episode's data itself.</param>
public sealed record ImportedEpisode(string VideoPath, bool IsSkipped);

/// <summary>
/// Symlinks episodes into the series library, like <see cref="MovieImporter"/> does with movies. An episode has only one video
/// there, and keeps its path when that is replaced, so Jellyfin takes it for the same episode.
/// </summary>
public sealed class SeriesImporter(LibraryFolder library)
{
    /// <summary>
    /// Links an episode, in place of any other link to it. Importing the same download again only adds the subtitles that were
    /// missing. Real files are never touched.
    /// </summary>
    /// <param name="knownFolders">Where Jellyfin has the series.</param>
    /// <exception cref="ImportException"/>
    public ImportedEpisode Import(EpisodeVideo episode, Series series, IReadOnlyCollection<string> knownFolders)
    {
        try
        {
            LibraryLink.RequireOnDisk(episode.Video.Path);

            var folders = SeriesFolders(series, knownFolders);
            var present = folders.SelectMany(VideosIn).Where(v => v.Season == episode.Season).ToList();
            var realFiles = present.Where(v => LibraryFolder.TargetOf(v.Path) is null).ToList();
            if (realFiles.Find(v => v.Episodes.Intersect(episode.Episodes).Any()) is { } real
                && episode.Episodes.All(e => realFiles.Any(v => v.Episodes.Contains(e))))
            {
                return new ImportedEpisode(real.Path, IsSkipped: true);
            }

            var folder = SeasonFolder(folders[0], episode.Season);
            library.RefuseLinkedFolder(folder);
            var name = Path.Combine(folder, FileName(series, episode));
            var video = new LibraryLink(name + Path.GetExtension(episode.Video.Path).ToLowerInvariant(), episode.Video.Path);
            var replaced = LinksReplacedBy(video, episode, present);
            var subtitles = episode.Subtitles
                .Where(s => LibraryLink.IsOnDisk(s.Path))
                .Select(s => new LibraryLink(name + s.Suffix, s.Path))
                // A subtitle that someone else put there stays.
                .Where(l => l.IsDone() || !File.Exists(l.Path) || replaced.Contains(l.Path) || LibraryFolder.IsBrokenLink(l.Path))
                .ToList();
            // The video comes last: once it is there, the episode is complete.
            List<LibraryLink> links = [.. subtitles, video];

            LibraryLink.Create(folder, links.Where(l => !l.IsDone()).ToList());
            library.Delete(replaced.Except(links.Select(l => l.Path)).ToList());

            return new ImportedEpisode(video.Path, IsSkipped: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImportException(ImportFailure.FileSystem, e.Message, e);
        }
    }

    /// <summary>"Title (2021) [imdbid-tt1234567]", the name Jellyfin documents for a series.</summary>
    public static string FolderName(Series series)
    {
        var year = series.Year is null ? "" : $" ({series.Year})";
        var id = series.ImdbId is null ? $"tvdbid-{series.TvdbId}" : $"imdbid-{series.ImdbId}";
        return LibraryLink.LegalName($"{series.EnglishTitle}{year} [{id}]");
    }

    /// <summary>"Title S01E02", or "Title S01E01-E02" for a file with both.</summary>
    private static string FileName(Series series, EpisodeVideo episode)
    {
        var last = episode.Episodes.Count > 1 ? $"-E{episode.Episodes[^1]:00}" : "";
        return LibraryLink.LegalName(string.Create(
            CultureInfo.InvariantCulture, $"{series.EnglishTitle} S{episode.Season:00}E{episode.Episodes[0]:00}{last}"));
    }

    /// <summary>
    /// The folders of the series that exist, or else only the one to create. New episodes go into the first: Hopparr's own if it
    /// is there, so that a season is not spread over two, and else the one that Sonarr or someone else has made.
    /// </summary>
    private List<string> SeriesFolders(Series series, IEnumerable<string> knownFolders)
    {
        var own = Path.Combine(library.Root, FolderName(series));
        var existing = knownFolders
            .Select(f => Path.GetFullPath(f).TrimEnd('/'))
            .Where(library.Contains)
            .Prepend(own)
            .Where(Directory.Exists)
            .Distinct()
            .ToList();
        return existing.Count > 0 ? existing : [own];
    }

    private static string SeasonFolder(string seriesFolder, int season) =>
        SubfoldersOf(seriesFolder).Where(f => EpisodeName.Parse(Path.GetFileName(f)).Season == season).Order(StringComparer.Ordinal).FirstOrDefault()
            ?? Path.Combine(seriesFolder, string.Create(CultureInfo.InvariantCulture, $"Season {season:00}"));

    /// <summary>The episodes that a series folder has, directly or in a season's folder. What is in a linked folder belongs to a download.</summary>
    private IEnumerable<LibraryVideo> VideosIn(string seriesFolder) => SubfoldersOf(seriesFolder)
        .Prepend(seriesFolder)
        .SelectMany(folder => LibraryFolder.FilesIn(folder), (folder, file) => (Folder: folder, File: file))
        .Where(f => TorrentContent.IsVideo(f.File) && !TorrentContent.IsExtra(Path.GetFileName(f.File)) && library.LinkedFolderAbove(f.File) is null)
        .Select(f =>
        {
            var name = EpisodeName.Parse(Path.GetFileNameWithoutExtension(f.File));
            return new LibraryVideo(f.File, name.Season ?? EpisodeName.Parse(Path.GetFileName(f.Folder)).Season, name.Episodes);
        });

    private static IEnumerable<string> SubfoldersOf(string folder) => Directory.Exists(folder) ? Directory.EnumerateDirectories(folder) : [];

    /// <summary>
    /// The other links to these episodes, with the linked subtitles that belong to them. A link to two episodes stays as long as
    /// one of them would be missing without it.
    /// </summary>
    private IReadOnlyList<string> LinksReplacedBy(LibraryLink video, EpisodeVideo episode, List<LibraryVideo> present)
    {
        var replaced = new List<LibraryVideo>();
        foreach (var old in present.Where(v => LibraryFolder.TargetOf(v.Path) is not null && v.Episodes.Intersect(episode.Episodes).Any()))
        {
            var others = present.Where(v => v != old && !replaced.Contains(v) && !LibraryFolder.IsBrokenLink(v.Path));
            if (LibraryFolder.IsBrokenLink(old.Path) || old.Episodes.Except(episode.Episodes).All(e => others.Any(v => v.Episodes.Contains(e))))
                replaced.Add(old);
        }
        return replaced
            // The same download again: its subtitles can have been added by someone else.
            .Where(old => !(old.Path == video.Path && video.IsDone()))
            .SelectMany(old => library.WithSubtitles(old.Path))
            .Where(file => LibraryFolder.TargetOf(file) is not null)
            .ToList();
    }

    private sealed record LibraryVideo(string Path, int? Season, IReadOnlyList<int> Episodes);
}
