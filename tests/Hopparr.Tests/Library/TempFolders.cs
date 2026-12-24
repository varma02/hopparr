using Hopparr.Server.Downloads;
using Hopparr.Server.Library;

namespace Hopparr.Tests.Library;

/// <summary>Real downloads and library folders. Files are sparse, so "large" videos cost no disk space.</summary>
public sealed class TempFolders : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("hopparr-test-");

    public TempFolders()
    {
        Downloads = root.CreateSubdirectory("downloads").FullName;
        Library = root.CreateSubdirectory("library").FullName;
        Series = root.CreateSubdirectory("series").FullName;
    }

    public string Downloads { get; }
    public string Library { get; }
    public string Series { get; }

    public string AddDownload(string relativePath, int megabytes = 0) => Create(Path.Combine(Downloads, relativePath), megabytes);

    public string AddToLibrary(string relativePath, int megabytes = 0) => Create(Path.Combine(Library, relativePath), megabytes);

    public void LinkInLibrary(string relativePath, string target)
    {
        var path = Path.Combine(Library, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.CreateSymbolicLink(path, target);
    }

    /// <summary>A complete torrent whose own file or folder this is.</summary>
    public TorrentContent ReadTorrent(string name, string? chosen = null) => TorrentContent.Read(FilesOf(name), chosen);

    public List<TorrentFile> FilesOf(string name)
    {
        var path = Path.Combine(Downloads, name);
        return (File.Exists(path) ? [path] : Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            .Select(f => new TorrentFile(Path.GetRelativePath(Downloads, f), f, new FileInfo(f).Length, 1, FilePriority.Normal))
            .ToList();
    }

    /// <summary>Every file in the library, relative to it.</summary>
    public string[] LibraryFiles() =>
        Directory.EnumerateFiles(Library, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Library, f)).Order(StringComparer.Ordinal).ToArray();

    public void Dispose() => root.Delete(recursive: true);

    private static string Create(string path, int megabytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        file.SetLength(megabytes * 1_000_000L);
        return path;
    }
}
