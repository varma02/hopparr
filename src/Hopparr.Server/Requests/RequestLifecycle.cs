using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Requests;

/// <summary>What admins can do with a request, and the limits of users: the same for movies and for seasons.</summary>
/// <remarks>What cannot be done is thrown as <see cref="RequestRefusedException"/> or <see cref="ApiException"/>.</remarks>
public abstract class RequestLifecycle<TRequest>(
    RequestStore<TRequest> store,
    SettingsStore settings,
    JellyfinClient jellyfin,
    QBittorrentClient qBittorrent,
    IHostApplicationLifetime lifetime,
    TimeProvider clock)
    where TRequest : Request
{
    /// <summary>How long an answer waits for the search. The search itself goes on after that.</summary>
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(5);

    private const int MaxReasonLength = 500;

    protected JellyfinClient Jellyfin { get; } = jellyfin;
    protected QBittorrentClient QBittorrent { get; } = qBittorrent;

    protected DateTimeOffset Now => clock.GetUtcNow();
    protected int? DenialDays => settings.Get().DenialDays;

    /// <summary>For work that goes on even if nobody waits for the answer.</summary>
    protected CancellationToken Stopping => lifetime.ApplicationStopping;

    /// <summary>The part of the limits that is about these requests.</summary>
    protected abstract KindLimits LimitsIn(RequestLimits limits);

    /// <summary>Does what is due for a request.</summary>
    protected abstract Task RunAsync(TRequest request, CancellationToken ct);

    /// <inheritdoc cref="StopAsync(Guid, bool)"/>
    protected abstract Task StopAsync(TRequest request, bool deleteFiles, CancellationToken ct);

    /// <summary>What admins see: see <see cref="AdminRequests"/>.</summary>
    public (IReadOnlyList<TRequest> Requests, bool HasMore) GetNewest(int finished) => finished < 0
        ? throw new ApiException(ErrorCode.InvalidInput)
        : store.GetNewest(DenialDays is { } days ? Now.AddDays(-days) : DateTimeOffset.UnixEpoch, finished);

    public async Task<TRequest> ApproveAsync(Guid id, CancellationToken ct)
    {
        var request = Get(id);
        if (request.Status is not (RequestStatus.WaitingForApproval or RequestStatus.Stopped or RequestStatus.Failed))
            throw new ApiException(ErrorCode.WrongStatus);
        Save(request.Start(Now));
        return await StartAsync(request, ct);
    }

    /// <param name="reason">For the requesters; may be empty.</param>
    public TRequest Deny(Guid id, string? reason)
    {
        if (reason?.Length > MaxReasonLength) throw new ApiException(ErrorCode.InvalidInput);
        var request = Get(id);
        if (request.Status is not (RequestStatus.WaitingForApproval or RequestStatus.NotFound or RequestStatus.Stopped or RequestStatus.Failed))
            throw new ApiException(ErrorCode.WrongStatus);
        Save(request.Deny(string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), Now));
        return Get(id);
    }

    /// <summary>Lets the same be requested again, although this request was denied.</summary>
    public TRequest Allow(Guid id)
    {
        var request = Get(id);
        if (request.Status != RequestStatus.Denied) throw new ApiException(ErrorCode.WrongStatus);
        Save(request with { DeniedAt = null });
        return Get(id);
    }

    public async Task<TRequest> SetPausedAsync(Guid id, bool isPaused, CancellationToken ct)
    {
        var request = Get(id);
        if (request.RunningTorrents.Count == 0) throw new ApiException(ErrorCode.WrongStatus);
        foreach (var hash in request.RunningTorrents) await QBittorrent.SetPausedAsync(hash, isPaused, ct);
        return request;
    }

    /// <summary>Ends what is downloading, even if the admin does not wait for the answer.</summary>
    /// <param name="deleteFiles">See <see cref="StopDownload"/>.</param>
    public async Task<TRequest> StopAsync(Guid id, bool deleteFiles)
    {
        await StopAsync(Get(id), deleteFiles, Stopping);
        return Get(id);
    }

    /// <returns>Null when the user may request any number.</returns>
    protected RequestLimit? LimitFor(Caller caller)
    {
        if (caller.IsAdmin) return null;
        var limits = LimitsIn(settings.GetLimits());
        var own = limits.Users.SingleOrDefault(l => l.UserId == caller.UserId);
        return own?.Mode switch
        {
            UserLimitMode.Blocked => throw new RequestRefusedException(RefusalReason.UserBlocked),
            UserLimitMode.Unlimited => null,
            UserLimitMode.Custom => own.Limit,
            _ => limits.Global,
        };
    }

    /// <summary>What a user can still request without an approval.</summary>
    public RequestQuota GetQuota(Caller caller)
    {
        try
        {
            var limit = LimitFor(caller);
            return new RequestQuota(IsBlocked: false, limit, limit is null ? 0 : Math.Max(0, limit.Count - store.CountRecent(caller.UserId, limit, Now)));
        }
        catch (RequestRefusedException)
        {
            return new RequestQuota(IsBlocked: true, Limit: null, Left: 0);
        }
    }

    protected async Task<Requester> RequesterAsync(Caller caller, CancellationToken ct) =>
        new(caller.UserId, await Jellyfin.GetUserNameAsync(caller.UserId, ct));

    protected async Task<TorrentStatus> GetTorrentAsync(string hash, CancellationToken ct) =>
        (await QBittorrent.GetAllAsync(ct)).SingleOrDefault(t => t.Hash == hash) ?? throw new ApiException(ErrorCode.InvalidInput);

    protected Task AnswerTime(CancellationToken ct) => Task.Delay(AnswerWithin, clock, ct);

    /// <summary>Starts the work on requests in the background, one after the other, and returns what they reached by the time of the answer.</summary>
    protected async Task<IReadOnlyList<TRequest>> StartAsync(IReadOnlyList<TRequest> requests, Task answerTime)
    {
        await Task.WhenAny(RunAllAsync(), answerTime);
        return requests.Select(r => Get(r.Id)).ToList();

        async Task RunAllAsync()
        {
            foreach (var request in requests) await RunAsync(request, Stopping);
        }
    }

    protected async Task<TRequest> StartAsync(TRequest request, CancellationToken ct) => (await StartAsync([request], AnswerTime(ct)))[0];

    private TRequest Get(Guid id) => store.Find(id) ?? throw new ApiException(ErrorCode.RequestNotFound);

    private void Save(Request request)
    {
        if (!store.TrySave((TRequest)request)) throw new ApiException(ErrorCode.WrongStatus);
    }
}
