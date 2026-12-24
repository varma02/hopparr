namespace Hopparr.Server.Shows;

/// <summary>A torrent that a request downloads episodes of its season with. Other seasons' requests can use the same one.</summary>
/// <param name="TorrentId">On the site; null for a torrent that was in qBittorrent already.</param>
/// <param name="Name">Of the release.</param>
/// <param name="IsPack">Has whole seasons.</param>
/// <param name="Episodes">
/// Those that the library should have from here. A choice of an admin has none until the torrent's files are known.
/// </param>
public sealed record SeasonTorrent(string? TorrentId, string Name, bool IsPack, IReadOnlyList<int> Episodes)
{
    /// <summary>Set once qBittorrent has the torrent.</summary>
    public string? Hash { get; init; }

    /// <summary>Index in the profile's language tiers; null when an admin chose the release.</summary>
    public int? LanguageTier { get; init; }

    /// <summary>By an admin. It replaces other links, and is never replaced automatically.</summary>
    public bool IsChosen { get; init; }

    /// <summary>The files that an admin assigned to episodes; null when their names tell.</summary>
    public IReadOnlyList<EpisodeFileChoice>? Files { get; init; }

    /// <summary>The files to download are chosen, and it runs.</summary>
    public bool IsStarted { get; init; }

    /// <summary>Everything it was for comes from other downloads now. Its torrent is deleted when it has seeded for long enough.</summary>
    public bool IsReplaced { get; init; }

    public IReadOnlyList<LinkedEpisode> Links { get; init; } = [];

    /// <summary>Identifies it in its request. Assigned files are kept apart from what names tell about the same torrent.</summary>
    public string Key => Files is null ? TorrentId ?? Hash! : $"files of {Hash}";

    /// <summary>In the library, and complete.</summary>
    public IEnumerable<int> Delivered => Links.Where(l => l.IsComplete).SelectMany(l => l.Episodes).Intersect(Episodes);

    /// <summary>Still to come.</summary>
    public IEnumerable<int> Pending => Episodes.Except(Delivered);

    public bool IsDownloading => !IsReplaced && (!IsStarted || Pending.Any());

    /// <summary>What is left of it when nothing more is downloaded: what it has brought. Null when that is nothing.</summary>
    public SeasonTorrent? Finished => !IsDownloading ? this
        : Delivered.ToList() is { Count: > 0 } delivered ? this with { Episodes = delivered, Links = Links.Where(l => l.IsComplete).ToList() }
        : null;

    /// <summary>What is left of it when these episodes come from elsewhere. Null when nothing is, and the torrent is not Hopparr's.</summary>
    public SeasonTorrent? Without(IEnumerable<int> episodes)
    {
        var left = Episodes.Except(episodes).ToList();
        if (left.Count == Episodes.Count) return this;
        if (left.Count == 0 && TorrentId is null) return null;
        return this with { Episodes = left, Links = Links.Where(l => l.Episodes.Intersect(left).Any()).ToList(), IsReplaced = left.Count == 0 };
    }
}

/// <param name="Episodes">Several when one file has them.</param>
/// <param name="VideoPath">The link in the library.</param>
/// <param name="Target">The downloaded file.</param>
/// <param name="IsComplete">False for an episode that can be watched while it downloads.</param>
/// <param name="IsListed">Jellyfin has it.</param>
public sealed record LinkedEpisode(IReadOnlyList<int> Episodes, string VideoPath, string Target, bool IsComplete, bool IsListed);
