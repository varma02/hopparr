namespace Hopparr.Contracts;

/// <summary>The single state of a request. UI text, alerts and retries all derive from it.</summary>
public enum RequestStatus
{
    WaitingForApproval,
    Searching,
    NotFound,
    Downloading,
    Importing,
    Ready,
    Failed,
    Denied,
}
