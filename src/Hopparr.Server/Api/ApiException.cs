namespace Hopparr.Server.Api;

/// <summary>A call that cannot be carried out, for a reason that the UI explains.</summary>
public sealed class ApiException(ErrorCode code) : Exception($"error: {code}")
{
    public ErrorCode Code { get; } = code;
}

/// <summary>This movie cannot be requested, or not by this user.</summary>
public sealed class RequestRefusedException(RefusalReason reason) : Exception($"refused: {reason}")
{
    public RefusalReason Reason { get; } = reason;
}
