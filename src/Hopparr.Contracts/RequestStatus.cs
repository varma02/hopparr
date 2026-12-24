using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>The single state of a request, for a movie or a season. UI text, alerts and retries all derive from it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RequestStatus>))]
public enum RequestStatus
{
    WaitingForApproval,
    /// <summary>For a season: the first search is not finished.</summary>
    Searching,
    /// <summary>Nothing suitable was found yet, for a season for some of its aired episodes. Hopparr keeps looking.</summary>
    NotFound,
    Downloading,
    /// <summary>Only for movies.</summary>
    Importing,
    /// <summary>Only for seasons: every aired episode is in the library, and more are to come.</summary>
    Airing,
    /// <summary>In the library. Of a season, Hopparr may still replace single episodes by the season pack.</summary>
    Ready,
    Failed,
    /// <summary>An admin stopped it. Like a failed request, it waits for an admin.</summary>
    Stopped,
    Denied,
}
