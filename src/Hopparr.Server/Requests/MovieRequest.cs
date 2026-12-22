using Hopparr.Server.Downloads;
using Hopparr.Server.Movies;

namespace Hopparr.Server.Requests;

/// <summary>One request and how far it got. <see cref="RequestWorkflow"/> moves it from status to status.</summary>
/// <param name="NextStepAt">Null while nothing happens by itself: waiting for an admin, or finished.</param>
public sealed record MovieRequest(
    Guid Id,
    Movie Movie,
    IReadOnlyList<Requester> Requesters,
    DateTimeOffset CreatedAt,
    RequestStatus Status,
    DateTimeOffset? NextStepAt)
{
    /// <summary>Counts the saves, so that two parties cannot overwrite each other's changes.</summary>
    public int Version { get; init; }

    /// <summary>Failed attempts at the current step.</summary>
    public int Problems { get; init; }

    /// <summary>Another version of a movie that is in the library or downloading already. Nobody can join it.</summary>
    public bool IsExtra { get; init; }

    /// <summary>The chosen release, on the site; null for a torrent that was in qBittorrent already.</summary>
    public string? TorrentId { get; init; }
    public string? TorrentName { get; init; }

    /// <summary>Set once qBittorrent has the torrent.</summary>
    public string? TorrentHash { get; init; }

    /// <summary>The file in the torrent that an admin chose; null when Hopparr finds the movie itself.</summary>
    public string? VideoFile { get; init; }

    /// <summary>The downloaded video, set together with its link. Older requests have the torrent's folder here.</summary>
    public string? ContentPath { get; init; }

    /// <summary>The movie's video in the library, a link; set before the download is complete when it can be watched by then.</summary>
    public string? VideoPath { get; init; }

    /// <summary>When Jellyfin was asked to scan its movie library, after the video was linked.</summary>
    public DateTimeOffset? LibraryScanAt { get; init; }

    /// <summary>When Jellyfin was asked to scan everything, because the first scan did not find the movie.</summary>
    public DateTimeOffset? FullScanAt { get; init; }

    /// <summary>Jellyfin has the video, although it is still downloading.</summary>
    public bool IsWatchable { get; init; }

    public FailureReason? Failure { get; init; }
    public ImportFailure? ImportFailure { get; init; }
    public string? FailureDetail { get; init; }

    /// <summary>What the admin wrote for the requesters when denying it.</summary>
    public string? DenialReason { get; init; }

    /// <summary>Null when the denial does not keep anyone from requesting the movie again.</summary>
    public DateTimeOffset? DeniedAt { get; init; }

    /// <summary>Whether it can still bring the movie into the library. A movie has one such request at most, besides extras.</summary>
    public bool IsActive => Status is not (RequestStatus.Ready or RequestStatus.Denied);

    public bool IsRunning => Status is RequestStatus.Downloading or RequestStatus.Importing;

    public bool IsRequestedBy(Guid userId) => Requesters.Any(r => r.UserId == userId);

    /// <summary>Whether this denied request keeps its movie from being requested now, and until when.</summary>
    /// <param name="days">See <see cref="ServerSettings.DenialDays"/>.</param>
    public RequestBlock? BlockAt(DateTimeOffset now, int? days)
    {
        if (Status != RequestStatus.Denied || DeniedAt is not { } deniedAt) return null;
        DateTimeOffset? until = days is null ? null : deniedAt.AddDays(days.Value);
        return until <= now ? null : new RequestBlock(until);
    }

    /// <summary>Starts over with a search, whatever happened before.</summary>
    public MovieRequest Start(DateTimeOffset now) =>
        new(Id, Movie, Requesters, CreatedAt, RequestStatus.Searching, now) { Version = Version, IsExtra = IsExtra };

    /// <summary>Starts over with this release.</summary>
    public MovieRequest Download(string torrentId, string torrentName, DateTimeOffset now) => Start(now) with
    {
        Status = RequestStatus.Downloading,
        TorrentId = torrentId,
        TorrentName = torrentName,
    };

    /// <summary>Starts over with a file of a torrent that qBittorrent has.</summary>
    public MovieRequest Import(TorrentStatus torrent, string videoFile, DateTimeOffset now) => Start(now) with
    {
        Status = torrent.State == TorrentState.Complete ? RequestStatus.Importing : RequestStatus.Downloading,
        TorrentName = torrent.Name,
        TorrentHash = torrent.Hash,
        VideoFile = videoFile,
    };

    /// <summary>Starts over with the download of a new request.</summary>
    public MovieRequest TakeOver(MovieRequest picked) =>
        picked with { Id = Id, Requesters = Requesters, CreatedAt = CreatedAt, Version = Version, IsExtra = IsExtra };

    /// <summary>Whether this request is, or was, about the same release or file as a new one.</summary>
    public bool HasDownloadOf(MovieRequest picked) => picked.TorrentId is not null
        ? TorrentId == picked.TorrentId
        : TorrentHash == picked.TorrentHash && (!IsRunning || VideoFile == picked.VideoFile);
}
