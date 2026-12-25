using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>Why Hopparr does not rename a folder of the library.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FolderObstacle>))]
public enum FolderObstacle
{
    /// <summary>It is a symlink, or in one. What is in it is really somewhere else.</summary>
    LinkedFolder,

    /// <summary>Other movies or series are in it, too.</summary>
    SeveralMedia,

    /// <summary>The video or the episodes are directly in the library.</summary>
    NoOwnFolder,

    /// <summary>Jellyfin has no ID of it, or TMDB or TVDB does not know that ID, so the right name is not known.</summary>
    UnknownMedia,
}

/// <param name="Path">The folder, or the video that has none.</param>
public sealed record BlockedFolder(string Path, FolderObstacle Reason);
