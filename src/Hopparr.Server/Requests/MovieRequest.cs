using Hopparr.Server.Movies;

namespace Hopparr.Server.Requests;

/// <summary>One request and how far it got. <see cref="RequestWorkflow"/> moves it from status to status.</summary>
/// <param name="NextStepAt">Null while nothing happens by itself: waiting for an admin, or finished.</param>
public sealed record MovieRequest(
    Guid Id,
    Movie Movie,
    Guid UserId,
    string UserName,
    DateTimeOffset CreatedAt,
    RequestStatus Status,
    DateTimeOffset? NextStepAt)
{
    /// <summary>Counts the saves, so that two parties cannot overwrite each other's changes.</summary>
    public int Version { get; init; }

    /// <summary>Failed attempts at the current step.</summary>
    public int Problems { get; init; }

    /// <summary>The chosen release, on the site.</summary>
    public string? TorrentId { get; init; }
    public string? TorrentName { get; init; }

    /// <summary>Set once qBittorrent has the torrent.</summary>
    public string? TorrentHash { get; init; }

    /// <summary>The finished download; set from Importing on.</summary>
    public string? ContentPath { get; init; }

    /// <summary>When Jellyfin was last told about the imported movie, and how often.</summary>
    public DateTimeOffset? ReportedAt { get; init; }
    public int Reports { get; init; }

    public FailureReason? Failure { get; init; }
    public ImportFailure? ImportFailure { get; init; }
    public string? FailureDetail { get; init; }

    /// <summary>Starts over with this release, whatever happened before.</summary>
    public MovieRequest Download(string torrentId, string torrentName, DateTimeOffset now) => this with
    {
        Status = RequestStatus.Downloading,
        NextStepAt = now,
        Problems = 0,
        TorrentId = torrentId,
        TorrentName = torrentName,
        TorrentHash = null,
        ContentPath = null,
        ReportedAt = null,
        Reports = 0,
        Failure = null,
        ImportFailure = null,
        FailureDetail = null,
    };
}
