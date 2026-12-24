using Hopparr.Server.Library;

namespace Hopparr.Server.Shows;

/// <summary>How things are with a season at one moment: what has aired, what the library has, and what a request still does for it.</summary>
public sealed class SeasonProgress
{
    /// <summary>The time in which single episodes can still be replaced by the season pack.</summary>
    private static readonly TimeSpan PackPatience = TimeSpan.FromDays(90);

    private readonly SeasonRequest? request;
    private readonly DateTimeOffset now;

    /// <param name="request">The season's latest one; null when there is none.</param>
    /// <param name="library">All episodes of the series that can be watched.</param>
    public SeasonProgress(SeriesDetails details, int season, SeasonRequest? request, IEnumerable<LibraryEpisode> library, DateTimeOffset now)
    {
        this.request = request;
        this.now = now;
        Season = season;
        Episodes = details.Episodes.Where(e => e.Season == season).ToList();
        Aired = Episodes.Where(e => e.HasAired(now)).ToList();
        IsOver = details.IsOver(season, now);

        var files = library.Where(e => e.Season == season).ToList();
        // What can be watched early may still fail or be stopped.
        var unfinished = (request?.Unfinished ?? []).Select(l => l.VideoPath).ToHashSet();
        InLibrary = files.Where(e => !unfinished.Contains(e.File.Path)).SelectMany(e => e.Numbers).ToHashSet();
        LibraryPaths = files.Select(e => e.File.Path).ToHashSet();
    }

    public int Season { get; }

    /// <summary>As far as they are announced.</summary>
    public IReadOnlyList<Episode> Episodes { get; }

    public IReadOnlyList<Episode> Aired { get; }

    /// <summary>See <see cref="SeriesDetails.IsOver"/>.</summary>
    public bool IsOver { get; }

    /// <summary>The numbers of the complete episodes that Jellyfin has.</summary>
    public IReadOnlySet<int> InLibrary { get; }

    /// <summary>All videos of the season in Jellyfin.</summary>
    public IReadOnlySet<string> LibraryPaths { get; }

    public DateTimeOffset? LastAiredAt => Aired.Max(e => e.AirsAt);

    public DateTimeOffset? NextAirsAt => Episodes.Where(e => !e.HasAired(now)).Min(e => e.AirsAt);

    /// <summary>Nothing is left to request.</summary>
    public bool IsComplete => IsOver && Aired.All(e => InLibrary.Contains(e.Number));

    private IEnumerable<SeasonTorrent> Downloads => (request?.Downloads ?? []).Where(d => d.Stage != DownloadStage.Replaced);

    /// <summary>Jellyfin has not found these yet.</summary>
    private IEnumerable<LinkedEpisode> Unlisted => (request?.Links ?? []).Where(l => l is { IsComplete: true, IsListed: false });

    /// <summary>What has aired and is neither in the library nor on its way.</summary>
    public IEnumerable<Episode> Missing
    {
        get
        {
            var coming = Downloads.SelectMany(d => d.Pending).Concat(Unlisted.SelectMany(l => l.Episodes)).ToHashSet();
            return Aired.Where(e => !InLibrary.Contains(e.Number) && !coming.Contains(e.Number));
        }
    }

    /// <summary>The missing episodes to search for: not those that the request has brought once and someone has deleted.</summary>
    public IReadOnlyList<Episode> Wanted
    {
        get
        {
            var delivered = request?.Delivered ?? new HashSet<int>();
            return Missing.Where(e => !delivered.Contains(e.Number)).ToList();
        }
    }

    /// <summary>
    /// The episodes that a pack should replace, with the language tiers of their downloads: single ones that Hopparr picked itself,
    /// unless someone has deleted them since. Also those that are not complete, because the site drops their torrents.
    /// </summary>
    public IReadOnlyList<(int Episode, int LanguageTier)> Replaceable
    {
        get
        {
            if (!IsOver || LastAiredAt + PackPatience <= now || Downloads.Any(d => d is { IsPack: true, IsDownloading: true })) return [];
            return (
                from download in Downloads.OfType<SeasonRelease>()
                where download is { IsPack: false, IsChosen: false, LanguageTier: not null }
                from episode in download.Episodes
                where download.Links.All(l => !l.Episodes.Contains(episode) || LibraryPaths.Contains(l.VideoPath))
                select (episode, download.LanguageTier!.Value)).ToList();
        }
    }

    public RequestStatus Status
    {
        get
        {
            // Whatever a pack still replaces.
            if (request!.Status == RequestStatus.Ready && IsOver) return RequestStatus.Ready;

            var atHand = InLibrary.Union(request.Delivered).ToHashSet();
            if (Downloads.Any(d => d.IsDownloading && (d.IsChosen || d.Pending.Except(atHand).Any()))) return RequestStatus.Downloading;
            if (Wanted.Count > 0) return request.SearchedAt is null ? RequestStatus.Searching : RequestStatus.NotFound;
            if (Unlisted.Any()) return RequestStatus.Downloading;
            return IsOver ? RequestStatus.Ready : RequestStatus.Airing;
        }
    }
}
