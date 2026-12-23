namespace Hopparr.Server.Library;

/// <summary>A symlink in a library to a file of a download. The importers make the links of a video and its subtitles together.</summary>
public sealed record LibraryLink(string Path, string Target)
{
    /// <summary>Characters Windows and SMB clients cannot handle in names, besides the "/" that Linux forbids.</summary>
    private static readonly char[] IllegalCharacters = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    private string TemporaryPath => Path + ".hopparr";

    public bool IsDone() => LibraryFolder.TargetOf(Path) == Target;

    /// <summary>
    /// Creates all links, in this order, and the folder if necessary. They replace what is at their paths in one step, so that
    /// Jellyfin never misses a file. All are made under temporary names first, so a failure leaves nothing behind.
    /// </summary>
    public static void Create(string folder, IReadOnlyCollection<LibraryLink> links)
    {
        var newFolders = new List<string>();
        for (var parent = folder; !Directory.Exists(parent); parent = System.IO.Path.GetDirectoryName(parent)!)
            newFolders.Add(parent);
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
            newFolders.ForEach(Directory.Delete);
            throw;
        }

        foreach (var link in links)
            File.Move(link.TemporaryPath, link.Path, overwrite: true);
    }

    /// <summary>A name for a file or folder, without what some systems cannot handle.</summary>
    public static string LegalName(string name)
    {
        var legal = name.Where(c => !char.IsControl(c) && !IllegalCharacters.Contains(c));
        return string.Join(' ', string.Concat(legal).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>A torrent can contain symbolic links, which could point anywhere, so these do not count.</summary>
    public static bool IsOnDisk(string download) => new FileInfo(download) is { Exists: true, LinkTarget: null };

    /// <exception cref="ImportException"/>
    public static void RequireOnDisk(string download)
    {
        if (!IsOnDisk(download))
            throw new ImportException(ImportFailure.ContentMissing, $"'{download}' does not exist for Hopparr. Check that the downloads folder is mounted at the same path as in qBittorrent.");
    }
}
