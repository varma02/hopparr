using Hopparr.Server.Library;

namespace Hopparr.Server.Shows;

/// <summary>The facts about a season, and what its request still does for it.</summary>
public sealed class SeasonProgress(
    SeriesDetails details, int season, SeasonRequest request, IEnumerable<LibraryEpisode> library, DateTimeOffset now)
    : SeasonFacts(details, season, library, request.Unfinished, now)
{
    /// <summary>The time in which single episodes can still be replaced by the season pack.</summary>
    private static readonly TimeSpan PackPatience = TimeSpan.FromDays(90);

    private IEnumerable<SeasonTorrent> Downloads => request.Downloads.Where(d => d.Stage != DownloadStage.Replaced);

    /// <summary>Jellyfin has not found these yet.</summary>
    private IEnumerable<LinkedEpisode> Unlisted => request.Links.Where(l => l is { IsComplete: true, IsListed: false });

    /// <summary>What has aired and is neither in the library nor on its way.</summary>
    public IEnumerable<Episode> Missing
    {
        get
        {
            var coming = Downloads.SelectMany(d => d.Pending).Concat(Unlisted.SelectMany(l => l.Episodes)).ToHashSet();
            return NotInLibrary.Where(e => !coming.Contains(e.Number));
        }
    }

    /// <summary>The missing episodes to search for: not those that the request has brought once and someone has deleted.</summary>
    public IReadOnlyList<Episode> Wanted
    {
        get
        {
            if (request.IsOneTime) return [];
            var delivered = request.Delivered;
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
            if (request.IsOneTime || !IsOver || LastAiredAt + PackPatience <= Now || Downloads.Any(d => d is { IsPack: true, IsDownloading: true })) return [];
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
            if (request.Status == RequestStatus.Ready && IsOver) return RequestStatus.Ready;

            var atHand = InLibrary.Union(request.Delivered).ToHashSet();
            if (Downloads.Any(d => d.IsDownloading && (d.IsChosen || d.Pending.Except(atHand).Any()))) return RequestStatus.Downloading;
            if (Wanted.Count > 0) return request.SearchedAt is null ? RequestStatus.Searching : RequestStatus.NotFound;
            if (Unlisted.Any()) return RequestStatus.Downloading;
            return IsOver || request.IsOneTime ? RequestStatus.Ready : RequestStatus.Airing;
        }
    }
}
