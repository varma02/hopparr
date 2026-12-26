namespace Hopparr.Server.Library;

/// <param name="ImdbId">Form "tt1234567"; null when the movie has none.</param>
public sealed record LibraryMovie(string Title, int Year, string? ImdbId, int TmdbId);

public sealed record ImportedMovie(string VideoPath, IReadOnlyList<string> SubtitlePaths);

/// <summary>
/// Symlinks downloads into the Jellyfin library. Link targets are the paths qBittorrent reports, so the
/// downloads folder must be mounted at the same path everywhere. Every failure is an <see cref="ImportException"/>.
/// </summary>
public sealed class MovieImporter(LibraryFolder library)
{
    /// <summary>
    /// Adds a movie, beside the videos that the library has of it already. Importing the same download again only adds the
    /// subtitles that were missing. Broken video and subtitle links in the movie's own folder hold no movie, so they are replaced.
    /// </summary>
    /// <param name="folder">Of the movie. It may not exist yet.</param>
    /// <param name="label">Its quality, such as "BluRay-1080p"; null when that is not known.</param>
    /// <param name="knownVideos">Where Jellyfin has the movie.</param>
    /// <param name="isShared">Whether other movies are in the folder, too. Broken links can be theirs.</param>
    public ImportedMovie Import(TorrentContent content, string folder, string? label, IReadOnlyCollection<string> knownVideos, bool isShared)
    {
        try
        {
            LibraryLink.RequireOnDisk(content.Video.Path);

            var existing = knownVideos.Concat(LibraryFolder.FilesIn(folder)).FirstOrDefault(file =>
                TorrentContent.IsVideo(file) && library.KindOf(file) == LibraryFileKind.Link && LibraryFolder.TargetOf(file) == content.Video.Path);
            if (existing is not null && Path.GetDirectoryName(existing) != folder)
            {
                // It could not be moved into the movie's folder, so nobody knows whose the others there are.
                folder = Path.GetDirectoryName(existing)!;
                isShared = true;
            }
            library.RefuseLinkedFolder(folder);

            var broken = BrokenLinks(folder);
            var name = existing is null ? FreeName(folder, label, broken) : Path.GetFileNameWithoutExtension(existing);
            var video = new LibraryLink(
                existing ?? Path.Combine(folder, name + Path.GetExtension(content.Video.Path).ToLowerInvariant()), content.Video.Path);
            var subtitles = content.Subtitles
                .Where(s => LibraryLink.IsOnDisk(s.Path))
                .Select(s => new LibraryLink(Path.Combine(folder, name + s.Suffix), s.Path))
                // A subtitle that someone else put there stays.
                .Where(l => l.IsDone() || !File.Exists(l.Path) || broken.Contains(l.Path))
                .ToList();
            // The video comes last: once it is there, the movie is complete.
            List<LibraryLink> links = [.. subtitles, video];

            LibraryLink.Create(folder, links.Where(l => !l.IsDone()).ToList());
            if (!isShared) library.Delete(broken.Except(links.Select(l => l.Path)).ToList());

            return new ImportedMovie(video.Path, subtitles.Select(s => s.Path).ToList());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImportException(ImportFailure.FileSystem, e.Message, e);
        }
    }

    /// <summary>"Title (Year) [imdbid-tt1234567]", the name Jellyfin documents for the folder. Its videos start with the same.</summary>
    public static string FolderName(LibraryMovie movie)
    {
        var id = movie.ImdbId is null ? $"tmdbid-{movie.TmdbId}" : $"imdbid-{movie.ImdbId}";
        return LibraryLink.LegalName($"{movie.Title} ({movie.Year}) [{id}]");
    }

    /// <summary>Named after the folder, as Jellyfin wants it for versions.</summary>
    private static string FreeName(string folder, string? label, List<string> broken)
    {
        var taken = MoviesIn(folder).Except(broken).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = Path.GetFileName(folder) + FolderPlanner.LabelSuffix(label);
        var free = name;
        for (var n = 2; taken.Contains(free); n++)
            free = label is null ? $"{name} - {n}" : $"{name} {n}";
        return free;
    }

    private static List<string> BrokenLinks(string folder) =>
        LibraryFolder.FilesIn(folder)
            .Where(f => TorrentContent.IsVideo(f) || Subtitle.IsSubtitle(f))
            .Where(LibraryFolder.IsBrokenLink)
            .ToList();

    private static IEnumerable<string> MoviesIn(string folder) =>
        LibraryFolder.FilesIn(folder).Where(f => TorrentContent.IsVideo(f) && !TorrentContent.IsExtra(Path.GetFileName(f)));
}
