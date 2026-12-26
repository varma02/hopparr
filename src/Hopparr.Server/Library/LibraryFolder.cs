using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Enumeration;

namespace Hopparr.Server.Library;

/// <summary>
/// A library on disk: the movies or the series. Everything that Hopparr deletes there is deleted here: single files and
/// links, never what a link points to, and never outside the library. Everything that it renames there is renamed here, too.
/// </summary>
/// <param name="foldersPerItem">How many folders deep a video usually is. That many are deleted with the last file in them.</param>
public sealed class LibraryFolder(string path, int foldersPerItem = 1)
{
    /// <summary>Where files and folders went that <see cref="Apply"/> has moved, by their old paths.</summary>
    private readonly ConcurrentDictionary<string, string> moved = [];

    public string Root { get; } = Path.GetFullPath(path).TrimEnd('/');

    /// <summary>False while the disk is not mounted. No links are found then, which does not mean that there are none.</summary>
    public bool HasContent => Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any();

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

    /// <summary>Why a folder is not only this movie's or series'. Null when it is.</summary>
    /// <param name="others">Where the other movies or series are.</param>
    public FolderObstacle? ObstacleOf(string folder, IReadOnlyCollection<string> others) =>
        folder == Root ? FolderObstacle.NoOwnFolder
        : LinkedFolderAbove(Path.Combine(folder, "file")) is not null ? FolderObstacle.LinkedFolder
        : others.Any(o => o == folder || o.StartsWith(folder + "/", StringComparison.Ordinal)) ? FolderObstacle.SeveralMedia
        : null;

    /// <summary>In bytes, of what a link leads to. Null for a folder, and when there is nothing.</summary>
    public static long? SizeOf(string path) =>
        (File.Exists(path) ? File.ResolveLinkTarget(path, returnFinalTarget: true) ?? new FileInfo(path) : null) is FileInfo { Exists: true } file ? file.Length : null;

    /// <exception cref="ImportException">Something in this folder would really be in a download.</exception>
    public void RefuseLinkedFolder(string folder)
    {
        if (LinkedFolderAbove(Path.Combine(folder, "file")) is { } link)
            throw new ImportException(ImportFailure.LinkedFolder, $"'{link.FullName}' is a symlink to '{link.LinkTarget}'. Remove that link first.");
    }

    /// <summary>Includes links, broken ones too.</summary>
    public static IEnumerable<string> FilesIn(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder) : [];

    public static bool IsBrokenLink(string path) => File.ResolveLinkTarget(path, returnFinalTarget: true) is { Exists: false };

    public bool Contains(string path) => Path.GetFullPath(path).StartsWith(Root + "/", StringComparison.Ordinal);

    /// <summary>What a link points to, as an absolute path; null for a real file. Links made by hand can be relative.</summary>
    public static string? TargetOf(string path) => new FileInfo(path) is { LinkTarget: { } target } link
        ? Path.GetFullPath(target, link.DirectoryName!).TrimEnd('/')
        : null;

    /// <summary>What tells later whether a path still has the same video: where a link leads, or the size of a file.</summary>
    public static string? ContentOf(string path) => TargetOf(path) ?? SizeOf(path)?.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether a downloaded file is of this release, for what Hopparr did not download itself: a torrent's folder or file is named after it.</summary>
    public static bool IsNamedAfter(string file, string release) =>
        file.Split('/').Append(Path.GetFileNameWithoutExtension(file)).Contains(release, StringComparer.OrdinalIgnoreCase);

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
        // The folder of the other library may not exist as long as that one is not used.
        if (!Directory.Exists(Root)) return [];
        var links = Entries(Root, (ref FileSystemEntry entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint));
        return links.Where(link => targets.Contains(TargetOf(link)!)).ToList();
    }

    /// <summary>Also in the folders below, but not through links.</summary>
    private static IEnumerable<string> Entries(string folder, FileSystemEnumerable<string>.FindPredicate include) =>
        new FileSystemEnumerable<string>(
            folder, (ref FileSystemEntry entry) => entry.ToFullPath(),
            new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false })
        {
            ShouldIncludePredicate = include,
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
        };

    /// <summary>Every file and link in a folder and in those below. A symlink to a folder is one of them, and what it leads to is not.</summary>
    public IEnumerable<string> AllIn(string folder) => Entries(folder, (ref FileSystemEntry entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || !entry.IsDirectory);

    /// <summary>The folders in a folder and in those below. Links are none.</summary>
    public static IEnumerable<string> FoldersIn(string folder) => Entries(folder, (ref FileSystemEntry entry) => entry.IsDirectory && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint));

    /// <summary>
    /// Makes one folder of all. Nothing is overwritten or deleted, and when it was interrupted, a new plan goes on from there.
    /// </summary>
    /// <exception cref="IOException">Or an <see cref="UnauthorizedAccessException"/>. What was moved until then stays there, and <see cref="Current"/> knows it.</exception>
    /// <exception cref="ImportException">A file would land in a download.</exception>
    public void Apply(FolderPlan plan)
    {
        var moves = plan.Moves.ToList();
        if (plan.Wrong is [var first, ..] && !Directory.Exists(plan.Folder))
        {
            // The folder itself becomes the right one, so that it keeps its date. The files come first: until all have their names,
            // the folder still looks wrong and is found again.
            foreach (var (from, to) in moves.Where(m => IsIn(first, m.Key))) Move(from, first + to[plan.Folder.Length..]);
            Directory.Move(first, plan.Folder);
            foreach (var (from, to) in moves.Where(m => IsIn(first, m.Key))) Remember(from, to);
            Remember(first, plan.Folder);
            moves.RemoveAll(m => IsIn(first, m.Key));
        }
        foreach (var (from, to) in moves) Move(from, to);
        foreach (var folder in plan.Wrong.Where(Directory.Exists)) DeleteEmpty(folder);

        foreach (var folder in plan.Wrong) Remember(folder, plan.Folder);

        static bool IsIn(string folder, string file) => file.StartsWith(folder + "/", StringComparison.Ordinal);
    }

    /// <summary>Where something is now. Jellyfin goes on reporting the old path until it has scanned the library.</summary>
    public string Current(string path)
    {
        // A path can be used again after its file was moved.
        while (moved.TryGetValue(path, out var now) && now != path && !File.Exists(path) && !Directory.Exists(path)) path = now;
        return path;
    }

    private void Remember(string from, string to)
    {
        // What is there now has not moved. Without this, something that was moved there and back would lead in a circle.
        moved.TryRemove(to, out _);
        moved[from] = to;
    }

    private void Move(string from, string to)
    {
        if (from == to) return;
        var folder = Path.GetDirectoryName(to)!;
        RefuseLinkedFolder(folder);
        Directory.CreateDirectory(folder);
        if (File.Exists(to) || Directory.Exists(to)) throw new IOException($"'{to}' exists already");
        if (new FileInfo(from).LinkTarget is { } target && !Path.IsPathRooted(target) && Path.GetDirectoryName(from) != Path.GetDirectoryName(to))
        {
            // A relative link would lead somewhere else from there.
            File.CreateSymbolicLink(to, TargetOf(from)!);
            File.Delete(from);
        }
        else if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
        // At once: if a later one fails, this one is there all the same.
        Remember(from, to);
    }

    /// <summary>Also the folders in it, as far as they have no files.</summary>
    public static void DeleteEmpty(string folder)
    {
        foreach (var below in Directory.GetDirectories(folder).Where(f => new DirectoryInfo(f).LinkTarget is null)) DeleteEmpty(below);
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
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
            left.AddRange(Directory.GetFileSystemEntries(folder));
            var empty = folder;
            for (var n = 0; n < foldersPerItem && empty != Root && !Directory.EnumerateFileSystemEntries(empty).Any(); n++)
            {
                Directory.Delete(empty);
                empty = Path.GetDirectoryName(empty)!;
            }
        }
        return left;
    }
}

/// <summary>Both libraries. A download can have links from either.</summary>
public sealed record LibraryFolders(LibraryFolder Movies, LibraryFolder Series)
{
    public IReadOnlyList<LibraryFolder> All { get; } = [Movies, Series];
}
