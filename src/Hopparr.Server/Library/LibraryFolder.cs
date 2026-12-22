using System.IO.Enumeration;

namespace Hopparr.Server.Library;

/// <summary>
/// The movie library on disk. Everything that Hopparr deletes there is deleted here: single files and links, never what
/// a link points to, and never outside the library.
/// </summary>
public sealed class LibraryFolder(string path)
{
    public string Root { get; } = Path.GetFullPath(path).TrimEnd('/');

    /// <param name="path">Any path, such as one that Jellyfin reports.</param>
    public LibraryFileKind KindOf(string path)
    {
        if (!Contains(path)) return LibraryFileKind.OutsideLibrary;
        if (LinkedFolderAbove(path) is not null) return LibraryFileKind.InLinkedFolder;
        if (Directory.Exists(path)) return LibraryFileKind.Folder;
        // File.Exists says yes to a broken link, too.
        if (!File.Exists(path)) return LibraryFileKind.Missing;
        return File.ResolveLinkTarget(path, returnFinalTarget: true) switch
        {
            null => LibraryFileKind.RealFile,
            { Exists: true } => LibraryFileKind.Link,
            _ => LibraryFileKind.BrokenLink,
        };
    }

    /// <summary>The first symlink among the folders between the library's root and this file. Below it, "library" files are really the files of a download.</summary>
    /// <param name="path">In the library.</param>
    public DirectoryInfo? LinkedFolderAbove(string path)
    {
        for (var folder = new FileInfo(path).Directory!; folder.FullName != Root; folder = folder.Parent!)
        {
            if (folder.LinkTarget is not null) return folder;
        }
        return null;
    }

    public bool Contains(string path) => Path.GetFullPath(path).StartsWith(Root + "/", StringComparison.Ordinal);

    /// <summary>What a link points to, as an absolute path; null for a real file. Links made by hand can be relative.</summary>
    public static string? TargetOf(string path) => new FileInfo(path) is { LinkTarget: { } target } link
        ? Path.GetFullPath(target, link.DirectoryName!).TrimEnd('/')
        : null;

    /// <summary>A library video, if it exists, and the subtitles named after it.</summary>
    public IReadOnlyList<string> WithSubtitles(string videoPath)
    {
        videoPath = Path.GetFullPath(videoPath);
        var folder = Path.GetDirectoryName(videoPath)!;
        if (!Directory.Exists(folder)) return [];
        var files = Directory.GetFiles(folder);
        // "film.extended.srt" belongs to "film.extended.mkv" when there is one, and else to "film.mkv".
        var longerNames = files.Where(f => TorrentContent.IsVideo(f) && Prefix(f).Length > Prefix(videoPath).Length).Select(Prefix).ToList();
        return files
            .Where(f => f == videoPath
                || (Subtitle.IsSubtitle(f) && f.StartsWith(Prefix(videoPath), StringComparison.Ordinal) && !longerNames.Any(f.StartsWith)))
            .ToList();

        static string Prefix(string video) => Path.ChangeExtension(video, null) + ".";
    }

    /// <summary>The library links that point to one of these files or folders.</summary>
    public IReadOnlyList<string> LinksTo(IReadOnlySet<string> targets)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        var links = new FileSystemEnumerable<string>(Root, (ref FileSystemEntry entry) => entry.ToFullPath(), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
        };
        return links.Where(link => targets.Contains(TargetOf(link)!)).ToList();
    }

    /// <summary>
    /// Deletes files and links, and then their folders where nothing else is left. Files that are gone already are fine.
    /// </summary>
    /// <returns>What is left in the folders that were not empty.</returns>
    /// <exception cref="ArgumentException">One of them is not a file or link of the library. Nothing was deleted.</exception>
    public IReadOnlyList<string> Delete(IReadOnlyCollection<string> paths)
    {
        var files = paths.Select(Path.GetFullPath).ToList();
        if (files.Find(f => !Contains(f) || LinkedFolderAbove(f) is not null || (Directory.Exists(f) && TargetOf(f) is null)) is { } wrong)
            throw new ArgumentException($"'{wrong}' is not a file of the library", nameof(paths));

        files.ForEach(File.Delete);

        List<string> left = [];
        foreach (var folder in files.Select(f => Path.GetDirectoryName(f)!).Distinct().Where(f => f != Root && Directory.Exists(f)))
        {
            var rest = Directory.GetFileSystemEntries(folder);
            if (rest.Length == 0)
                Directory.Delete(folder);
            left.AddRange(rest);
        }
        return left;
    }
}
