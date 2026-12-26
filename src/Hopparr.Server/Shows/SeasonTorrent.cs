using System.Text.Json.Serialization;

namespace Hopparr.Server.Shows;

/// <summary>How far a download is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DownloadStage>))]
public enum DownloadStage
{
    /// <summary>qBittorrent still has to get the torrent, or be told which files to download.</summary>
    Queued,

    /// <summary>The files to download are chosen, and it runs or is complete.</summary>
    Started,

    /// <summary>Everything it was for comes from other downloads now. Its torrent is deleted when it has seeded for long enough.</summary>
    Replaced,
}

/// <summary>A torrent that a request downloads episodes of its season with. Other seasons' requests can use the same one.</summary>
/// <param name="Name">Of the release.</param>
/// <param name="IsPack">Has whole seasons.</param>
/// <param name="Episodes">
/// Those that the library should have from here. A choice of an admin has none until the torrent's files are known.
/// </param>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "Source")]
[JsonDerivedType(typeof(SeasonRelease), "Site")]
[JsonDerivedType(typeof(SeasonFiles), "Files")]
public abstract record SeasonTorrent(string Name, bool IsPack, IReadOnlyList<int> Episodes)
{
    /// <summary>Null until qBittorrent has the torrent.</summary>
    public string? Hash { get; init; }

    /// <summary>By an admin. It replaces other links, and is never replaced automatically.</summary>
    public bool IsChosen { get; init; }

    public DownloadStage Stage { get; init; }

    public IReadOnlyList<LinkedEpisode> Links { get; init; } = [];

    /// <summary>Identifies it in its request.</summary>
    public abstract string Key { get; }

    /// <summary>In the library, and complete.</summary>
    public IEnumerable<int> Delivered => Links.Where(l => l.IsComplete).SelectMany(l => l.Episodes).Intersect(Episodes);

    /// <summary>Still to come.</summary>
    public IEnumerable<int> Pending => Episodes.Except(Delivered);

    public bool IsDownloading => Stage == DownloadStage.Queued || (Stage == DownloadStage.Started && Pending.Any());

    /// <summary>What is left of it when nothing more is downloaded: what it has brought. Null when that is nothing.</summary>
    public SeasonTorrent? Finished => !IsDownloading ? this
        : Delivered.ToList() is { Count: > 0 } delivered ? this with { Episodes = delivered, Links = Links.Where(l => l.IsComplete).ToList() }
        : null;

    /// <summary>What is left of it when these episodes come from elsewhere. Null when nothing is, and the torrent is not Hopparr's.</summary>
    public SeasonTorrent? Without(IEnumerable<int> episodes)
    {
        var left = Episodes.Except(episodes).ToList();
        if (left.Count == Episodes.Count) return this;
        if (left.Count == 0) return this is SeasonFiles ? null : this with { Episodes = [], Links = [], Stage = DownloadStage.Replaced };
        return this with { Episodes = left, Links = Links.Where(l => l.Episodes.Intersect(left).Any()).ToList() };
    }
}

/// <summary>A release of the site. The names of its files tell their episodes.</summary>
/// <param name="TorrentId">On the site.</param>
public sealed record SeasonRelease(string TorrentId, string Name, bool IsPack, IReadOnlyList<int> Episodes) : SeasonTorrent(Name, IsPack, Episodes)
{
    /// <summary>Index in the profile's language tiers; null when an admin chose the release.</summary>
    public int? LanguageTier { get; init; }

    /// <summary>
    /// In which the names of its files number the episodes; null for the default one. All of it is kept, so that nothing which is found out
    /// or set later renumbers a download that has begun.
    /// </summary>
    public EpisodeOrder? Order { get; init; }

    /// <summary>In another order it is another download, which can replace this one.</summary>
    public override string Key => Order is null ? TorrentId : $"{TorrentId} {Order.Type}";
}

/// <summary>Files that an admin assigned to episodes, of a torrent that qBittorrent had already.</summary>
public sealed record SeasonFiles : SeasonTorrent
{
    public SeasonFiles(string hash, string name, IReadOnlyList<int> episodes, IReadOnlyList<EpisodeFileChoice> files) : base(name, IsPack: false, episodes)
    {
        Hash = hash;
        IsChosen = true;
        Files = files;
    }

    public IReadOnlyList<EpisodeFileChoice> Files { get; init; }

    /// <summary>Kept apart from a release with the same torrent.</summary>
    public override string Key => $"files of {Hash}";
}

/// <param name="Episodes">Several when one file has them.</param>
/// <param name="VideoPath">The link in the library.</param>
/// <param name="Target">The downloaded file.</param>
/// <param name="IsComplete">False for an episode that can be watched while it downloads.</param>
/// <param name="IsListed">Jellyfin has it.</param>
public sealed record LinkedEpisode(IReadOnlyList<int> Episodes, string VideoPath, string Target, bool IsComplete, bool IsListed);
