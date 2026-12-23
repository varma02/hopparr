using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>
/// GET /api/series?q=...&amp;lang=hu returns a list of these: series that have started, unless every season that has started is
/// <see cref="SeasonState.InLibrary"/>. An IMDb ID or address as the query finds that series.
/// </summary>
/// <param name="TvdbId">Identifies a series in this API. TVDB is the source of all series data.</param>
/// <param name="IsInLibrary">Some of its episodes are there.</param>
public sealed record SeriesResult(
    int TvdbId, string? ImdbId, string Title, string OriginalTitle, int? Year, string? Overview, string? PosterUrl, bool IsInLibrary);

/// <summary>GET /api/series/{tvdbId}?lang=hu returns any one series with its seasons, without the specials.</summary>
public sealed record SeriesView(SeriesResult Series, IReadOnlyList<SeasonView> Seasons);

/// <param name="Episodes">As far as they are announced, like <paramref name="Aired"/> and <paramref name="InLibrary"/> a count.</param>
/// <param name="State">What a request for it would lead to.</param>
/// <param name="Request">The one that a user would join, or the latest one that is finished or denied.</param>
public sealed record SeasonView(
    int Number, int Episodes, int Aired, int InLibrary, DateTimeOffset? FirstAirsAt, SeasonState State, SeasonRequestView? Request);

[JsonConverter(typeof(JsonStringEnumConverter<SeasonState>))]
public enum SeasonState
{
    /// <summary>
    /// Also when some of its episodes are in the library: a request brings the others. While the season is not over, even when every
    /// aired episode is there: a request then waits for the next ones.
    /// </summary>
    Requestable,
    /// <summary>Nothing of it has aired.</summary>
    NotAired,
    /// <summary>The season is over, every episode is there, and no request is active.</summary>
    InLibrary,
    /// <summary>A request is active. A user who has not made or joined it can join.</summary>
    Requested,
    Denied,
}

/// <summary>
/// POST /api/series/{tvdbId}/requests?lang=hu requests seasons, or joins their active requests. Answers with a list of
/// <see cref="SeasonRequestView"/>, within about 5 seconds, or with a <see cref="RequestRefusal"/> when one of the seasons cannot
/// be requested; none of them is then.
/// </summary>
public sealed record CreateSeasonRequests(IReadOnlyList<int> Seasons);

/// <summary>
/// GET /api/series/requests?lang=hu returns the season requests that the calling user made or joined, newest first; GET
/// /api/series/requests/{id} returns any one.
/// </summary>
/// <param name="Episodes">As far as they are announced, like <paramref name="Aired"/> and <paramref name="InLibrary"/> a count.</param>
/// <param name="NextAirsAt">When the next episode airs, if that is known.</param>
/// <param name="Progress">0 to 1, of everything that is downloading for this season; null when nothing is.</param>
/// <param name="EtaSeconds">Until all of that is downloaded.</param>
/// <param name="IsPaused">Everything that is downloading is paused.</param>
/// <remarks>The other values are like those of <see cref="RequestView"/>.</remarks>
public sealed record SeasonRequestView(
    Guid Id,
    int TvdbId,
    string? ImdbId,
    string Title,
    int? Year,
    string? PosterUrl,
    int Season,
    SeasonStatus Status,
    int Episodes,
    int Aired,
    int InLibrary,
    DateTimeOffset? NextAirsAt,
    double? Progress,
    long? EtaSeconds,
    DateTimeOffset CreatedAt,
    bool IsMine,
    string? DenialReason,
    RequestBlock? Block,
    bool IsPaused);

/// <summary>The single state of a season's request.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SeasonStatus>))]
public enum SeasonStatus
{
    WaitingForApproval,
    /// <summary>The first search is not finished.</summary>
    Searching,
    /// <summary>Aired episodes are missing, and nothing suitable was found for them yet. Hopparr keeps looking.</summary>
    NotFound,
    Downloading,
    /// <summary>Every aired episode is in the library, and more are to come.</summary>
    Airing,
    /// <summary>The whole season is in the library. Hopparr may still replace single episodes by the season pack.</summary>
    Ready,
    Failed,
    /// <summary>An admin stopped it. Like a failed request, it waits for an admin.</summary>
    Stopped,
    Denied,
}

/// <summary>
/// GET /api/series/downloads returns the episodes, of everybody's requests, that are watchable while they still download.
/// </summary>
/// <param name="WaitSeconds">See <see cref="RequestView"/>.</param>
public sealed record EpisodeDownload(
    int TvdbId, string? ImdbId, int Season, int Episode, double Progress, bool IsPaused, long? WaitSeconds);
