using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>
/// POST /api/reports tells the admin about a problem with something in the library. Answers with a <see cref="ReportView"/>.
/// </summary>
/// <param name="Item">Filled in by the plugin, from what Jellyfin shows this user.</param>
/// <param name="Message">Up to 1000 characters; needed when the problem is Other.</param>
public sealed record CreateReport(ReportedItem Item, ReportProblem Problem, string? Message);

/// <summary>As it was when it was reported: it may have been deleted since.</summary>
/// <param name="Title">Of the movie or the series, as Jellyfin shows it.</param>
/// <param name="Season">For a season or an episode, if Jellyfin knows its number, like <paramref name="Episode"/>.</param>
/// <param name="EpisodeTitle">Only for an episode.</param>
/// <param name="PosterItemId">The Jellyfin item whose poster stands for it: the movie or the series.</param>
/// <param name="TmdbId">Only for a movie, like <paramref name="ImdbId"/>.</param>
public sealed record ReportedItem(
    Guid ItemId,
    ReportedKind Kind,
    string Title,
    int? Year,
    int? Season,
    int? Episode,
    string? EpisodeTitle,
    Guid PosterItemId,
    int? TmdbId,
    string? ImdbId);

[JsonConverter(typeof(JsonStringEnumConverter<ReportedKind>))]
public enum ReportedKind { Movie, Series, Season, Episode }

[JsonConverter(typeof(JsonStringEnumConverter<ReportProblem>))]
public enum ReportProblem { Video, Audio, Subtitles, Other }

/// <summary>An admin closes an open report in one of two ways.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReportStatus>))]
public enum ReportStatus { Open, Resolved, Ignored }

/// <summary>GET /api/reports returns the calling user's own reports, newest first.</summary>
public sealed record ReportView(
    Guid Id, ReportedItem Item, ReportProblem Problem, string? Message, ReportStatus Status, DateTimeOffset CreatedAt);

/// <summary>
/// POST /api/admin/reports/{id}/resolve and /ignore close an open report and answer with this type. They are WrongStatus when it
/// is closed already.
/// </summary>
public sealed record AdminReportView(ReportView Report, Requester Reporter);

/// <summary>GET /api/admin/reports?closed=50 returns every open report, and this many of the closed ones.</summary>
/// <param name="Reports">Newest first.</param>
/// <param name="HasMore">Whether there are more closed ones.</param>
public sealed record AdminReports(IReadOnlyList<AdminReportView> Reports, bool HasMore);
