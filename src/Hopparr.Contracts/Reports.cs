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
/// <param name="ItemId">For a season that the scan reports, that of its series.</param>
/// <param name="Season">For a season or an episode, if Jellyfin knows its number, like <paramref name="Episode"/>.</param>
/// <param name="EpisodeTitle">Only for an episode.</param>
/// <param name="PosterItemId">The Jellyfin item whose poster stands for it: the movie or the series.</param>
/// <param name="TmdbId">Only for a movie, like <paramref name="ImdbId"/>.</param>
/// <param name="TvdbId">Only for what the scan found of a series.</param>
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
    string? ImdbId,
    int? TvdbId = null);

[JsonConverter(typeof(JsonStringEnumConverter<ReportedKind>))]
public enum ReportedKind { Movie, Series, Season, Episode }

[JsonConverter(typeof(JsonStringEnumConverter<ReportProblem>))]
public enum ReportProblem
{
    Video, Audio, Subtitles, Other,

    // Only the scan reports the ones below.

    /// <summary>None of a movie's files can be played, because they are gone.</summary>
    NoMedia,

    /// <summary>No version of a movie fits the quality profile, whatever its size.</summary>
    Quality,

    /// <summary>Of a season that the library has.</summary>
    MissingEpisodes,

    /// <summary>The library has a later season.</summary>
    MissingSeasons,

    /// <summary>The names of the download are those of something else.</summary>
    WrongTitle,

    /// <summary>The folder of a movie or series has the wrong name, or there are several.</summary>
    Folder,
}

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
/// <param name="Reporter">Null for what the scan found.</param>
/// <param name="Finding">Only for what the scan found.</param>
public sealed record AdminReportView(ReportView Report, Requester? Reporter, ScanFinding? Finding = null)
{
    /// <summary>How the latest <see cref="FixProblems"/> for it is going; null when there was none.</summary>
    public FixStatus? Fix { get; init; }
}

/// <summary>What exactly the scan found. Once an admin ignores it, a later scan only reports what is not in here.</summary>
/// <param name="Numbers">Of the missing episodes or seasons.</param>
/// <param name="Files">The names of the downloads, or the paths of files that do not come from one.</param>
/// <param name="Rejections">Why the quality profile does not allow the movie.</param>
public sealed record ScanFinding(IReadOnlyList<int> Numbers, IReadOnlyList<string> Files, IReadOnlyList<RejectionReason> Rejections)
{
    /// <summary>What the folders in <see cref="Files"/> should become. Null when the problem is not about folders, or none can be renamed.</summary>
    public string? Folder { get; init; }

    /// <summary>Folders that Hopparr does not rename.</summary>
    public IReadOnlyList<BlockedFolder> Blocked { get; init; } = [];
}

/// <summary>
/// POST /api/admin/reports/fix has Hopparr solve problems that the scan found, one after the other in the background. It answers with
/// these reports, each an <see cref="AdminReportView"/>. A report that is closed or being fixed already is left as it is. It is InvalidInput
/// when one of them is of a kind that Hopparr cannot fix: what users reported, a wrong title, or folders that are all blocked.
/// </summary>
/// <remarks>
/// Folders are renamed and merged. For the other problems, the best release that the profile allows is downloaded, which is a normal request
/// of the admin then. The problem is resolved once the library has it.
/// </remarks>
/// <param name="OldVersions">Only for <see cref="ReportProblem.Quality"/>.</param>
public sealed record FixProblems(IReadOnlyList<Guid> Reports, OldVersions OldVersions = OldVersions.DeleteTorrents);

/// <summary>What happens to the versions that a movie has, once the better one is in the library.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OldVersions>))]
public enum OldVersions
{
    /// <summary>They are removed, and their torrents are deleted with the data when they have seeded for as long as the site requires.</summary>
    DeleteTorrents,

    /// <summary>They are removed, and their torrents go on seeding.</summary>
    KeepTorrents,

    Keep,
}

[JsonConverter(typeof(JsonStringEnumConverter<FixStatus>))]
public enum FixStatus
{
    /// <summary>Others come first.</summary>
    Waiting,

    /// <summary>Something is downloading for it, or Jellyfin has not noticed the change yet.</summary>
    Running,

    /// <summary>The site has nothing that fits, at least not for what is left of the problem.</summary>
    NothingFound,

    /// <summary>The request has failed or was stopped, or a folder could not be renamed.</summary>
    Failed,

    /// <summary>Everything went well, but the scan would still find the problem.</summary>
    NotSolved,
}

/// <summary>GET /api/admin/reports/{id}/fix tells what a fix would change, as things are now. It changes nothing.</summary>
/// <param name="Moves">For folders: every file that gets another path.</param>
/// <param name="RealFiles">
/// For a movie outside the profile: those of its files that are no links to a download. They are lost when the old versions are removed.
/// </param>
/// <param name="Staying">For such a movie: files that Hopparr cannot remove.</param>
public sealed record FixPreview(IReadOnlyList<FileMove> Moves, IReadOnlyList<string> RealFiles, IReadOnlyList<string> Staying);

public sealed record FileMove(string From, string To);

/// <summary>GET /api/admin/reports?closed=50 returns every open report, and this many of the closed ones.</summary>
/// <param name="Reports">Newest first.</param>
/// <param name="HasMore">Whether there are more closed ones.</param>
public sealed record AdminReports(IReadOnlyList<AdminReportView> Reports, bool HasMore);

/// <summary>
/// POST /api/admin/scan looks for problems in the whole library, and joins a scan that is running already. GET /api/admin/scan tells
/// how it is going. What it finds is among the reports.
/// </summary>
/// <param name="Checked">How many of the <paramref name="Total"/> movies and series are done. Both are 0 before they are counted.</param>
/// <param name="Last">The scan before, since Hopparr was started.</param>
public sealed record ScanView(bool IsRunning, int Checked, int Total, ScanResult? Last);

/// <param name="Found">New problems. Those that were reported or ignored before do not count.</param>
/// <param name="Resolved">Problems of an earlier scan that are gone now.</param>
/// <param name="Unchecked">Movies and series that could not be checked. What an earlier scan found about them stays.</param>
public sealed record ScanResult(ScanOutcome Outcome, DateTimeOffset FinishedAt, int Found, int Resolved, int Unchecked);

/// <summary>Nothing is changed when a scan does not finish.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ScanOutcome>))]
public enum ScanOutcome
{
    Finished,

    /// <summary>Jellyfin, TMDB or TVDB did not answer.</summary>
    ServiceUnavailable,

    /// <summary>A library or the downloads folder is not mounted or not usable, so that everything would seem to be missing.</summary>
    LibraryUnavailable,

    Failed,
}
