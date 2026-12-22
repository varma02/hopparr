using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>The single state of a request. UI text, alerts and retries all derive from it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RequestStatus>))]
public enum RequestStatus
{
    WaitingForApproval,
    Searching,
    NotFound,
    Downloading,
    Importing,
    Ready,
    Failed,
    /// <summary>An admin stopped the download. Like a failed request, it waits for an admin.</summary>
    Stopped,
    Denied,
}
