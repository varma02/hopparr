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

    /// <summary>The chosen release, on the site.</summary>
    public string? TorrentId { get; init; }
    public string? TorrentName { get; init; }

    /// <summary>Set once qBittorrent has the torrent.</summary>
    public string? TorrentHash { get; init; }

    /// <summary>The finished download; set from Importing on.</summary>
    public string? ContentPath { get; init; }

    /// <summary>The library video that this one takes the place of; null for a movie that is new.</summary>
    public string? Replaces { get; init; }

    /// <summary>The movie's video in the library; set once it is imported.</summary>
    public string? VideoPath { get; init; }

    /// <summary>When Jellyfin was asked to scan its movie library; set once the movie is imported.</summary>
    public DateTimeOffset? LibraryScanAt { get; init; }

    /// <summary>When Jellyfin was asked to scan everything, because the first scan did not find the movie.</summary>
    public DateTimeOffset? FullScanAt { get; init; }

    public FailureReason? Failure { get; init; }
    public ImportFailure? ImportFailure { get; init; }
    public string? FailureDetail { get; init; }

    /// <summary>What the admin wrote for the requesters when denying it.</summary>
    public string? DenialReason { get; init; }
    public DateTimeOffset? DeniedAt { get; init; }

    /// <summary>Whether it can still bring the movie into the library. A movie has one such request at most.</summary>
    public bool IsActive => Status is not (RequestStatus.Ready or RequestStatus.Denied);

    public bool IsRequestedBy(Guid userId) => Requesters.Any(r => r.UserId == userId);

    /// <summary>Whether this denied request keeps its movie from being requested now, and until when.</summary>
    /// <param name="days">See <see cref="ServerSettings.DenialDays"/>.</param>
    public RequestBlock? BlockAt(DateTimeOffset now, int? days)
    {
        if (Status != RequestStatus.Denied) return null;
        var until = days is null ? null : DeniedAt?.AddDays(days.Value);
        return until <= now ? null : new RequestBlock(until);
    }

    /// <summary>For a request that waited for approval.</summary>
    public MovieRequest Start(DateTimeOffset now) => this with { Status = RequestStatus.Searching, NextStepAt = now };

    /// <summary>Starts over with this release, whatever happened before. It still replaces what it was to replace.</summary>
    public MovieRequest Download(string torrentId, string torrentName, DateTimeOffset now) => this with
    {
        Status = RequestStatus.Downloading,
        NextStepAt = now,
        Problems = 0,
        TorrentId = torrentId,
        TorrentName = torrentName,
        TorrentHash = null,
        ContentPath = null,
        VideoPath = null,
        LibraryScanAt = null,
        FullScanAt = null,
        Failure = null,
        ImportFailure = null,
        FailureDetail = null,
    };
}
