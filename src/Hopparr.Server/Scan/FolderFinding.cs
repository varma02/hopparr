using Hopparr.Server.Library;

namespace Hopparr.Server.Scan;

/// <summary>What the scan says about the folders of a movie or series.</summary>
public static class FolderFinding
{
    /// <returns>Null when there is one folder, with the right name.</returns>
    public static ScanFinding? Of(FolderPlan plan) => plan.Wrong.Count + plan.Blocked.Count == 0 ? null : new ScanFinding([], plan.Wrong, [])
    {
        Folder = plan.Wrong.Count > 0 ? plan.Folder : null,
        Blocked = plan.Blocked,
    };

    /// <summary>For something that TMDB or TVDB does not know, so that nobody can tell the right name.</summary>
    /// <param name="paths">Of the videos, or of the folder of a series.</param>
    public static ScanFinding? OfUnknown(IEnumerable<string> paths, LibraryFolder library)
    {
        var folders = paths
            .Where(p => library.KindOf(p) is not (LibraryFileKind.OutsideLibrary or LibraryFileKind.Missing))
            .Select(p => Directory.Exists(p) || Path.GetDirectoryName(p) == library.Root ? p : Path.GetDirectoryName(p)!)
            .Distinct()
            .Select(p => new BlockedFolder(p, FolderObstacle.UnknownMedia))
            .ToList();
        return folders.Count == 0 ? null : new ScanFinding([], [], []) { Blocked = folders };
    }
}
