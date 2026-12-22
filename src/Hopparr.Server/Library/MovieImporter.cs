using System.IO.Enumeration;

namespace Hopparr.Server.Library;

/// <param name="ImdbId">Form "tt1234567"; null when the movie has none.</param>
public sealed record LibraryMovie(string Title, int Year, string? ImdbId, int TmdbId);

public sealed record ImportedMovie(string Folder, string VideoPath, IReadOnlyList<string> SubtitlePaths);

/// <summary>
/// Symlinks finished downloads into the Jellyfin library. Link targets are the paths qBittorrent reports, so the
/// downloads folder must be mounted at the same path everywhere. Every failure is an <see cref="ImportException"/>.
/// </summary>
public sealed class MovieImporter(string libraryRoot)
{
    /// <summary>Characters Windows and SMB clients cannot handle in names, besides the "/" that Linux forbids.</summary>
    private static readonly char[] IllegalCharacters = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>
    /// Adds a movie. Importing the same download again changes nothing. Broken video and subtitle links in the
    /// movie's folder hold no movie, so they are replaced.
    /// </summary>
    /// <param name="contentPath">The torrent's file or folder.</param>
    public ImportedMovie Import(string contentPath, LibraryMovie movie) => Place(contentPath, movie, oldVideoPath: null);

    /// <summary>
    /// Adds a movie in place of one video and its subtitles, which are deleted once the new links are there.
    /// Where the old files are links, only the links are deleted.
    /// </summary>
    /// <param name="oldVideoPath">A video in the library, in any folder.</param>
    public ImportedMovie Replace(string contentPath, LibraryMovie movie, string oldVideoPath)
    {
        if (Path.GetRelativePath(libraryRoot, oldVideoPath).StartsWith("../"))
            throw new ArgumentException($"'{oldVideoPath}' is not in the library", nameof(oldVideoPath));
        return Place(contentPath, movie, Path.GetFullPath(oldVideoPath));
    }

    /// <summary>The library links that point to a torrent's file or folder, or into it. Deleting its files breaks them.</summary>
    public IReadOnlyList<string> LinksInto(string contentPath)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        var links = new FileSystemEnumerable<FileSystemInfo>(libraryRoot, (ref FileSystemEntry entry) => entry.ToFileSystemInfo(), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
        };
        return links
            .Where(link =>
            {
                // Links the user made by hand can be relative.
                var target = Path.GetFullPath(link.LinkTarget!, Path.GetDirectoryName(link.FullName)!);
                return target.TrimEnd('/') == contentPath || target.StartsWith(contentPath + "/", StringComparison.Ordinal);
            })
            .Select(link => link.FullName)
            .ToList();
    }

    /// <summary>"Title (Year) [imdbid-tt1234567]", the name Jellyfin documents for both the folder and the video.</summary>
    public static string BaseName(LibraryMovie movie)
    {
        var id = movie.ImdbId is null ? $"tmdbid-{movie.TmdbId}" : $"imdbid-{movie.ImdbId}";
        var legal = $"{movie.Title} ({movie.Year}) [{id}]".Where(c => !char.IsControl(c) && !IllegalCharacters.Contains(c));
        return string.Join(' ', string.Concat(legal).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private ImportedMovie Place(string contentPath, LibraryMovie movie, string? oldVideoPath)
    {
        try
        {
            var content = TorrentContent.Read(contentPath);
            var baseName = BaseName(movie);
            var folder = Path.GetFullPath(Path.Combine(libraryRoot, baseName));
            var video = new LibraryLink(Path.Combine(folder, baseName + Path.GetExtension(content.Video).ToLowerInvariant()), content.Video);
            var subtitles = content.Subtitles.Select(s => new LibraryLink(Path.Combine(folder, baseName + s.Suffix), s.Path)).ToList();
            // The video comes last: once it is there, the movie is complete.
            List<LibraryLink> links = [.. subtitles, video];

            RefuseLinkedFolder(folder);
            var oldFiles = BrokenLinks(folder);
            if (oldVideoPath is not null)
            {
                RefuseLinkedFolder(Path.GetDirectoryName(oldVideoPath)!);
                oldFiles.AddRange(VideoWithSubtitles(oldVideoPath));
            }

            RefuseConflicts(folder, links, oldFiles);
            CreateLinks(folder, links.Where(l => !l.IsDone()).ToList());
            foreach (var file in oldFiles.Except(links.Select(l => l.Path)))
                File.Delete(file);

            return new ImportedMovie(folder, video.Path, subtitles.Select(s => s.Path).ToList());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImportException(ImportFailure.FileSystem, e.Message, e);
        }
    }

    /// <summary>Below a linked folder, "library" files are really the files of a download.</summary>
    private void RefuseLinkedFolder(string folder)
    {
        for (var current = new DirectoryInfo(folder); current.FullName.Length > Path.GetFullPath(libraryRoot).TrimEnd('/').Length; current = current.Parent!)
        {
            if (current.LinkTarget is not null)
                throw new ImportException(ImportFailure.LinkedFolder, $"'{current.FullName}' is a symlink to '{current.LinkTarget}'. Remove that link first.");
        }
    }

    private static List<string> BrokenLinks(string folder) =>
        FilesIn(folder)
            .Where(f => TorrentContent.IsVideo(f) || Subtitle.IsSubtitle(f))
            .Where(f => File.ResolveLinkTarget(f, returnFinalTarget: true) is { Exists: false })
            .ToList();

    /// <summary>A library video, if it exists, and the subtitles named after it.</summary>
    private static IEnumerable<string> VideoWithSubtitles(string videoPath)
    {
        var prefix = Path.ChangeExtension(videoPath, null) + ".";
        return FilesIn(Path.GetDirectoryName(videoPath)!)
            .Where(f => f == videoPath || (Subtitle.IsSubtitle(f) && f.StartsWith(prefix, StringComparison.Ordinal)));
    }

    /// <summary>Includes links, broken ones too.</summary>
    private static IEnumerable<string> FilesIn(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder) : [];

    private static void RefuseConflicts(string folder, List<LibraryLink> links, List<string> oldFiles)
    {
        var linksByPath = links.ToDictionary(l => l.Path);
        var conflict = FilesIn(folder).Except(oldFiles).FirstOrDefault(file =>
            linksByPath.TryGetValue(file, out var link)
                ? !link.IsDone()
                : TorrentContent.IsVideo(file) && !TorrentContent.IsExtra(Path.GetFileName(file)));
        if (conflict is not null)
            throw new ImportException(ImportFailure.AlreadyInLibrary, $"The library already has '{conflict}'");
    }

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

        public bool IsDone() => new FileInfo(Path).LinkTarget == Target;
    }
}
