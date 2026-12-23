namespace Hopparr.Server.Shows;

/// <summary>A request for one season and how far it got. <see cref="SeasonWorkflow"/> moves it on.</summary>
/// <remarks>What has aired and what the library has is asked when it is needed, not stored here.</remarks>
public sealed record SeasonRequest(
    Guid Id, Series Series, int Season, IReadOnlyList<Requester> Requesters, DateTimeOffset CreatedAt, SeasonStatus Status)
{
    /// <summary>Counts the saves, so that two parties cannot overwrite each other's changes.</summary>
    public int Version { get; init; }

    /// <summary>When to look at the downloads and the air dates again. Null while nothing happens by itself.</summary>
    public DateTimeOffset? NextStepAt { get; init; }

    /// <summary>When to search the site again. Null when there is nothing to search for.</summary>
    public DateTimeOffset? NextSearchAt { get; init; }

    /// <summary>When the last search ended; null before the first one.</summary>
    public DateTimeOffset? SearchedAt { get; init; }

    /// <summary>Steps in a row that something went wrong in.</summary>
    public int Problems { get; init; }

    /// <summary>Also those that are complete: their torrents hold what the library links to.</summary>
    public IReadOnlyList<SeasonTorrent> Downloads { get; init; } = [];

    /// <summary>IDs on the site of torrents that lack episodes which their names promise. They are not picked again.</summary>
    public IReadOnlyList<string> RejectedTorrents { get; init; } = [];

    /// <summary>The missing episodes that Discord was told about.</summary>
    public IReadOnlyList<int> AlertedEpisodes { get; init; } = [];

    /// <summary>When Jellyfin was asked to scan its series library, after the latest link was made.</summary>
    public DateTimeOffset? LibraryScanAt { get; init; }

    /// <summary>When Jellyfin was asked to scan everything, because the first scan did not find an episode.</summary>
    public DateTimeOffset? FullScanAt { get; init; }

    public FailureReason? Failure { get; init; }
    public ImportFailure? ImportFailure { get; init; }
    public string? FailureDetail { get; init; }

    /// <summary>What the admin wrote for the requesters when denying it.</summary>
    public string? DenialReason { get; init; }

    /// <summary>Null when the denial does not keep anyone from requesting the season again.</summary>
    public DateTimeOffset? DeniedAt { get; init; }

    /// <summary>A season has one such request at most. One that is Ready can still wait for the season pack.</summary>
    public bool IsActive => Status is not (SeasonStatus.Ready or SeasonStatus.Denied);

    /// <summary>Nothing happens before an admin does something.</summary>
    public bool IsHalted => Status is SeasonStatus.WaitingForApproval or SeasonStatus.Failed or SeasonStatus.Stopped or SeasonStatus.Denied;

    public bool IsRequestedBy(Guid userId) => Requesters.Any(r => r.UserId == userId);

    public IEnumerable<LinkedEpisode> Links => Downloads.SelectMany(d => d.Links);

    /// <summary>What this request has brought into the library. If it is not there any more, someone wanted it so.</summary>
    public IReadOnlySet<int> Delivered => Downloads.SelectMany(d => d.Delivered).ToHashSet();

    /// <summary>The links that must not stay when the download ends before the episode is complete.</summary>
    public IEnumerable<LinkedEpisode> Unfinished => Links.Where(l => !l.IsComplete);

    /// <summary>See <see cref="Requests.MovieRequest.BlockAt"/>.</summary>
    public RequestBlock? BlockAt(DateTimeOffset now, int? days)
    {
        if (Status != SeasonStatus.Denied || DeniedAt is not { } deniedAt) return null;
        DateTimeOffset? until = days is null ? null : deniedAt.AddDays(days.Value);
        return until <= now ? null : new RequestBlock(until);
    }

    /// <summary>Starts over with a search for what is missing. What it has brought or is downloading stays.</summary>
    public SeasonRequest Start(DateTimeOffset now) => new(Id, Series, Season, Requesters, CreatedAt, SeasonStatus.Searching)
    {
        Version = Version,
        NextStepAt = now,
        // Another request may have deselected its files in the meantime.
        Downloads = Downloads.Select(d => d.Pending.Any() ? d with { IsStarted = false } : d).ToList(),
    };

    /// <summary>Goes on with a download that an admin chose, before anything is searched.</summary>
    public SeasonRequest Choose(SeasonTorrent download, DateTimeOffset now) => (IsHalted ? Start(now) : this).With(download) with
    {
        Status = SeasonStatus.Downloading, NextStepAt = now, NextSearchAt = null, Problems = 0,
    };

    /// <summary>Adds a download. When it has the torrent already, that one goes on for the new episodes as well.</summary>
    public SeasonRequest With(SeasonTorrent added)
    {
        if (Find(added.Key) is { } known)
        {
            added = added with
            {
                Hash = known.Hash,
                Links = known.Links,
                Episodes = known.Episodes.Union(added.Episodes).ToList(),
                Files = added.Files?.Concat((known.Files ?? []).Where(old => added.Files.All(f => f.Path != old.Path && f.Episode != old.Episode))).ToList(),
            };
        }
        return this with { Downloads = [.. Downloads.Where(d => d.Key != added.Key), added] };
    }

    public SeasonTorrent? Find(string key) => Downloads.SingleOrDefault(d => d.Key == key);

    /// <param name="change">Null removes the download.</param>
    public SeasonRequest Change(string key, Func<SeasonTorrent, SeasonTorrent?> change) =>
        this with { Downloads = Downloads.Select(d => d.Key == key ? change(d) : d).OfType<SeasonTorrent>().ToList() };

    /// <summary>
    /// A download has put a file into the library. Its episodes no longer come from the other downloads, except that a choice of an
    /// admin which is still on its way will replace this one.
    /// </summary>
    public SeasonRequest Link(string key, LinkedEpisode link)
    {
        var by = Find(key)!;
        return this with
        {
            LibraryScanAt = null,
            FullScanAt = null,
            Downloads = Downloads
                .Select(d => d.Key == key
                    ? d with { Links = [.. d.Links.Where(l => l.Target != link.Target), link] }
                    : !link.IsComplete ? d : d.Without(d.IsChosen && !by.IsChosen ? link.Episodes.Intersect(d.Delivered) : link.Episodes))
                .OfType<SeasonTorrent>()
                .ToList(),
        };
    }
}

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
