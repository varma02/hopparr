namespace Hopparr.Server.Library;

/// <summary>What has to change so that a movie or series has only one folder, with the right name.</summary>
/// <param name="Folder">The right one. It may not exist yet.</param>
/// <param name="Wrong">Its other folders, which become this one. If that does not exist, the first of them is in the same folder as it.</param>
/// <param name="Moves">By its path now, where every file goes. Also one that only gets another name.</param>
/// <param name="Blocked">The folders that stay as they are.</param>
public sealed record FolderPlan(
    string Folder, IReadOnlyList<string> Wrong, IReadOnlyDictionary<string, string> Moves, IReadOnlyList<BlockedFolder> Blocked)
{
    /// <summary>Why the right folder is not only this movie's or series', so that no other folder is merged into it. Null when it is.</summary>
    public FolderObstacle? Obstacle { get; init; }
}

/// <param name="Path">Where Jellyfin has it. For a DVD or Blu-ray it is a folder.</param>
/// <param name="Resolution">As far as Jellyfin knows it.</param>
public sealed record KnownVideo(string Path, int? Resolution);
