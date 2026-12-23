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
    /// subtitles that were missing. Broken video and subtitle links in the movie's folder hold no movie, so they are replaced.
    /// </summary>
    /// <param name="label">Tells the video apart from others of the movie, such as "BluRay-1080p".</param>
    /// <param name="knownVideos">Where Jellyfin has the movie.</param>
    public ImportedMovie Import(TorrentContent content, LibraryMovie movie, string label, IReadOnlyCollection<string> knownVideos)
    {
        try
        {
            LibraryLink.RequireOnDisk(content.Video.Path);

            var ownFolder = Path.Combine(library.Root, BaseName(movie));
            var folder = SharedFolder(knownVideos) ?? ownFolder;
            var existing = knownVideos.Concat(LibraryFolder.FilesIn(ownFolder)).Concat(LibraryFolder.FilesIn(folder)).FirstOrDefault(file =>
                TorrentContent.IsVideo(file) && library.KindOf(file) == LibraryFileKind.Link && LibraryFolder.TargetOf(file) == content.Video.Path);
            if (existing is not null) folder = Path.GetDirectoryName(existing)!;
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
            library.Delete(broken.Except(links.Select(l => l.Path)).ToList());

            return new ImportedMovie(video.Path, subtitles.Select(s => s.Path).ToList());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImportException(ImportFailure.FileSystem, e.Message, e);
        }
    }

    /// <summary>"Title (Year) [imdbid-tt1234567]", the name Jellyfin documents for both the folder and the video.</summary>
    public static string BaseName(LibraryMovie movie)
    {
        var id = movie.ImdbId is null ? $"tmdbid-{movie.TmdbId}" : $"imdbid-{movie.ImdbId}";
        return LibraryLink.LegalName($"{movie.Title} ({movie.Year}) [{id}]");
    }

    /// <summary>
    /// The folder where Jellyfin shows a new video as another version of these: it is for this movie alone, and every video in
    /// it is named after it. Otherwise Jellyfin would take it for a folder of several movies.
    /// </summary>
    private string? SharedFolder(IEnumerable<string> videos) => videos
        .Where(v => library.KindOf(v) is LibraryFileKind.Link or LibraryFileKind.BrokenLink or LibraryFileKind.RealFile)
        .Select(v => Path.GetDirectoryName(Path.GetFullPath(v))!)
        .FirstOrDefault(folder => folder != library.Root && MoviesIn(folder).All(v => IsVersionOf(Path.GetFileName(folder), v)));

    private static bool IsVersionOf(string folderName, string video)
    {
        var name = Path.GetFileNameWithoutExtension(video);
        return name.StartsWith(folderName, StringComparison.OrdinalIgnoreCase)
            && name[folderName.Length..].TrimStart() is "" or ['-' or '_' or '.' or '[', ..];
    }

    /// <summary>The folder's name for its first video, and Jellyfin's naming for versions for all others.</summary>
    private static string FreeName(string folder, string label, List<string> broken)
    {
        var name = Path.GetFileName(folder);
        var taken = MoviesIn(folder).Except(broken).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (taken.Count == 0) return name;
        var version = $"{name} - {label}";
        var free = version;
        for (var n = 2; taken.Contains(free); n++)
            free = $"{version} {n}";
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
