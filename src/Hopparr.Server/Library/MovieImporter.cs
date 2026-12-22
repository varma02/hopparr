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
    /// <summary>Characters Windows and SMB clients cannot handle in names, besides the "/" that Linux forbids.</summary>
    private static readonly char[] IllegalCharacters = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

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
            if (!IsOnDisk(content.Video.Path))
                throw new ImportException(ImportFailure.ContentMissing, $"'{content.Video.Path}' does not exist for Hopparr. Check that the downloads folder is mounted at the same path as in qBittorrent.");

            var ownFolder = Path.Combine(library.Root, BaseName(movie));
            var folder = SharedFolder(knownVideos) ?? ownFolder;
            var existing = knownVideos.Concat(FilesIn(ownFolder)).Concat(FilesIn(folder)).FirstOrDefault(file =>
                TorrentContent.IsVideo(file) && library.KindOf(file) == LibraryFileKind.Link && LibraryFolder.TargetOf(file) == content.Video.Path);
            if (existing is not null) folder = Path.GetDirectoryName(existing)!;
            RefuseLinkedFolder(folder);

            var broken = BrokenLinks(folder);
            var name = existing is null ? FreeName(folder, label, broken) : Path.GetFileNameWithoutExtension(existing);
            var video = new LibraryLink(
                existing ?? Path.Combine(folder, name + Path.GetExtension(content.Video.Path).ToLowerInvariant()), content.Video.Path);
            var subtitles = content.Subtitles
                .Where(s => IsOnDisk(s.Path))
                .Select(s => new LibraryLink(Path.Combine(folder, name + s.Suffix), s.Path))
                // A subtitle that someone else put there stays.
                .Where(l => l.IsDone() || !File.Exists(l.Path) || broken.Contains(l.Path))
                .ToList();
            // The video comes last: once it is there, the movie is complete.
            List<LibraryLink> links = [.. subtitles, video];

            CreateLinks(folder, links.Where(l => !l.IsDone()).ToList());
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
        var legal = $"{movie.Title} ({movie.Year}) [{id}]".Where(c => !char.IsControl(c) && !IllegalCharacters.Contains(c));
        return string.Join(' ', string.Concat(legal).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>A torrent can contain symbolic links, which could point anywhere, so these do not count.</summary>
    private static bool IsOnDisk(string path) => new FileInfo(path) is { Exists: true, LinkTarget: null };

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

    private void RefuseLinkedFolder(string folder)
    {
        if (library.LinkedFolderAbove(Path.Combine(folder, "file")) is { } link)
            throw new ImportException(ImportFailure.LinkedFolder, $"'{link.FullName}' is a symlink to '{link.LinkTarget}'. Remove that link first.");
    }

    private static List<string> BrokenLinks(string folder) =>
        FilesIn(folder)
            .Where(f => TorrentContent.IsVideo(f) || Subtitle.IsSubtitle(f))
            .Where(f => File.ResolveLinkTarget(f, returnFinalTarget: true) is { Exists: false })
            .ToList();

    /// <summary>Includes links, broken ones too.</summary>
    private static IEnumerable<string> FilesIn(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder) : [];

    private static IEnumerable<string> MoviesIn(string folder) =>
        FilesIn(folder).Where(f => TorrentContent.IsVideo(f) && !TorrentContent.IsExtra(Path.GetFileName(f)));

    /// <summary>Creates all links under temporary names first, so a failure leaves nothing behind.</summary>
    private static void CreateLinks(string folder, List<LibraryLink> links)
    {
        var isNewFolder = !Directory.Exists(folder);
        Directory.CreateDirectory(folder);
        var created = new List<string>();
        try
        {
            foreach (var link in links)
            {
                File.Delete(link.TemporaryPath); // Left over if Hopparr was killed during an earlier import.
                File.CreateSymbolicLink(link.TemporaryPath, link.Target);
                created.Add(link.TemporaryPath);
            }
        }
        catch
        {
            created.ForEach(File.Delete);
            if (isNewFolder)
                Directory.Delete(folder);
            throw;
        }

        foreach (var link in links)
            File.Move(link.TemporaryPath, link.Path, overwrite: true);
    }

    private sealed record LibraryLink(string Path, string Target)
    {
        public string TemporaryPath => Path + ".hopparr";

        public bool IsDone() => LibraryFolder.TargetOf(Path) == Target;
    }
}
