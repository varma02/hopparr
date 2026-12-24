namespace Hopparr.Server.Shows;

/// <summary>A request for one season and how far it got. <see cref="SeasonWorkflow"/> moves it on.</summary>
/// <remarks>What has aired and what the library has is asked when it is needed, not stored here.</remarks>
public sealed record SeasonRequest(
    Guid Id, Series Series, int Season, IReadOnlyList<Requester> Requesters, DateTimeOffset CreatedAt, RequestStatus Status)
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
    public bool IsActive => Status is not (RequestStatus.Ready or RequestStatus.Denied);

    /// <summary>Nothing happens before an admin does something.</summary>
    public bool IsHalted => Status is RequestStatus.WaitingForApproval or RequestStatus.Failed or RequestStatus.Stopped or RequestStatus.Denied;

    public bool IsRequestedBy(Guid userId) => Requesters.Any(r => r.UserId == userId);

    public IEnumerable<LinkedEpisode> Links => Downloads.SelectMany(d => d.Links);

    /// <summary>What this request has brought into the library. If it is not there any more, someone wanted it so.</summary>
    public IReadOnlySet<int> Delivered => Downloads.SelectMany(d => d.Delivered).ToHashSet();

    /// <summary>The links that must not stay when the download ends before the episode is complete.</summary>
    public IEnumerable<LinkedEpisode> Unfinished => Links.Where(l => !l.IsComplete);

    /// <summary>See <see cref="Requests.MovieRequest.BlockAt"/>.</summary>
    public RequestBlock? BlockAt(DateTimeOffset now, int? days)
    {
        if (Status != RequestStatus.Denied || DeniedAt is not { } deniedAt) return null;
        DateTimeOffset? until = days is null ? null : deniedAt.AddDays(days.Value);
        return until <= now ? null : new RequestBlock(until);
    }

    /// <summary>Starts over with a search for what is missing. What it has brought or is downloading stays.</summary>
    public SeasonRequest Start(DateTimeOffset now) => new(Id, Series, Season, Requesters, CreatedAt, RequestStatus.Searching)
    {
        Version = Version,
        NextStepAt = now,
        // Another request may have deselected its files in the meantime.
        Downloads = Downloads.Select(d => d.Pending.Any() ? d with { Stage = DownloadStage.Queued } : d).ToList(),
    };

    /// <summary>Goes on with a download that an admin chose, before anything is searched.</summary>
    public SeasonRequest Choose(SeasonTorrent download, DateTimeOffset now) => (IsHalted ? Start(now) : this).With(download) with
    {
        Status = RequestStatus.Downloading, NextStepAt = now, NextSearchAt = null, Problems = 0,
    };

    /// <summary>Adds a download. When it has the torrent already, that one goes on for the new episodes as well.</summary>
    public SeasonRequest With(SeasonTorrent added)
    {
        if (Find(added.Key) is { } known)
        {
            added = added with { Hash = known.Hash, Links = known.Links, Episodes = known.Episodes.Union(added.Episodes).ToList() };
            if (added is SeasonFiles { Files: var files } assigned && known is SeasonFiles before)
                added = assigned with { Files = [.. files, .. before.Files.Where(old => files.All(f => f.Path != old.Path && f.Episode != old.Episode))] };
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
