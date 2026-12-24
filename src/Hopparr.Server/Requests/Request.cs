namespace Hopparr.Server.Requests;

/// <summary>What the requests for movies and for seasons have in common. The workflow of each kind moves it from status to status.</summary>
/// <param name="NextStepAt">Null while nothing happens by itself: waiting for an admin, or finished.</param>
public abstract record Request(
    Guid Id, IReadOnlyList<Requester> Requesters, DateTimeOffset CreatedAt, RequestStatus Status, DateTimeOffset? NextStepAt)
{
    /// <summary>Counts the saves, so that two parties cannot overwrite each other's changes.</summary>
    public int Version { get; init; }

    /// <summary>Failed attempts at the current step.</summary>
    public int Problems { get; init; }

    /// <summary>When Jellyfin was asked to scan the library of movies or of series, after the latest link was made.</summary>
    public DateTimeOffset? LibraryScanAt { get; init; }

    /// <summary>When Jellyfin was asked to scan everything, because the first scan did not find what was linked.</summary>
    public DateTimeOffset? FullScanAt { get; init; }

    public FailureReason? Failure { get; init; }
    public ImportFailure? ImportFailure { get; init; }
    public string? FailureDetail { get; init; }

    /// <summary>What the admin wrote for the requesters when denying it.</summary>
    public string? DenialReason { get; init; }

    /// <summary>Null when the denial does not keep anyone from requesting the same again.</summary>
    public DateTimeOffset? DeniedAt { get; init; }

    /// <summary>
    /// Whether it can still bring something new into the library. A movie or season has one such request at most, besides the extras
    /// of a movie.
    /// </summary>
    public bool IsActive => Status is not (RequestStatus.Ready or RequestStatus.Denied);

    /// <summary>The hashes of the torrents that an admin can pause now.</summary>
    public abstract IReadOnlyList<string> RunningTorrents { get; }

    public bool IsRequestedBy(Guid userId) => Requesters.Any(r => r.UserId == userId);

    /// <summary>Whether this denied request keeps the same from being requested now, and until when.</summary>
    /// <param name="days">See <see cref="ServerSettings.DenialDays"/>.</param>
    public RequestBlock? BlockAt(DateTimeOffset now, int? days)
    {
        if (Status != RequestStatus.Denied || DeniedAt is not { } deniedAt) return null;
        DateTimeOffset? until = days is null ? null : deniedAt.AddDays(days.Value);
        return until <= now ? null : new RequestBlock(until);
    }

    /// <summary>Starts over with a search, whatever happened before.</summary>
    public abstract Request Start(DateTimeOffset now);

    /// <param name="reason">See <see cref="DenialReason"/>.</param>
    public virtual Request Deny(string? reason, DateTimeOffset now) => this with
    {
        Status = RequestStatus.Denied, NextStepAt = null, Failure = null, ImportFailure = null, FailureDetail = null,
        DenialReason = reason, DeniedAt = now,
    };
}
