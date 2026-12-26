namespace Hopparr.Contracts;

/// <summary>
/// GET /api/admin/series/requests?lang=hu&amp;finished=50, like <see cref="AdminRequests"/>. POST
/// /api/admin/series/requests/{id}/approve, /deny (<see cref="DenyRequest"/>), /allow, /pause, /resume and /stop
/// (<see cref="StopDownload"/>) work as for movies and answer with an <see cref="AdminSeasonRequestView"/>. Pausing, resuming and
/// stopping are about everything that is downloading for the season; what is in the library stays there. Stopping also works while
/// the request is Airing, and ends the wait for the next episodes.
/// </summary>
/// <param name="Requests">Newest first.</param>
/// <param name="HasMore">Whether there are more finished ones.</param>
public sealed record AdminSeasonRequests(IReadOnlyList<AdminSeasonRequestView> Requests, bool HasMore);

/// <param name="Missing">Episodes that have aired and are neither in the library nor downloading.</param>
/// <param name="Downloads">What is downloading now.</param>
/// <param name="FailureDetail">Technical text for the admin, not translated.</param>
public sealed record AdminSeasonRequestView(
    SeasonRequestView Request,
    IReadOnlyList<Requester> Requesters,
    IReadOnlyList<int> Missing,
    IReadOnlyList<SeasonDownload> Downloads,
    FailureReason? Failure,
    ImportFailure? ImportFailure,
    string? FailureDetail);

/// <param name="Episodes">Of this season, that it is downloaded for.</param>
/// <param name="SizeBytes">Of the wanted files.</param>
public sealed record SeasonDownload(string Name, string? Hash, IReadOnlyList<int> Episodes, long? SizeBytes, double? Progress);

// GET /api/admin/series?q=...&lang=hu returns a list of SeriesResult: like GET /api/series, but every series that is found.

/// <summary>GET /api/admin/series/{tvdbId}/releases?season=2&amp;q=... searches like the movies' releases, for a season.</summary>
/// <param name="FirstSeason">Null when the name does not tell what the release covers, like <paramref name="LastSeason"/>.</param>
/// <param name="Episodes">Empty for whole seasons. When the site numbers the episodes in another order than TVDB's default one, all of them
/// are listed, as TVDB numbers them, and only those of one season: of the one that was asked for, if the release has something of it.</param>
/// <param name="BytesPerEpisode">Null when it is not known how many episodes the release has.</param>
/// <param name="InLibrary">How many of the season's episodes in the library come from this release.</param>
public sealed record SeriesReleaseView(
    ReleaseView Release, int? FirstSeason, int? LastSeason, IReadOnlyList<int> Episodes, long? BytesPerEpisode, int InLibrary);

/// <summary>
/// POST /api/admin/series/{tvdbId}/download?lang=hu downloads what a release has of this season, for the season's active request or
/// for a new one of the admin. Its episodes replace the links to other files of the same episodes; real files stay, and the episode
/// is then skipped. Answers with an <see cref="AdminSeasonRequestView"/>.
/// </summary>
public sealed record DownloadSeriesRelease(int Season, string TorrentId, string Name);

/// <summary>
/// GET /api/admin/series/{tvdbId}/episode-order tells in which of TVDB's orders the site numbers the episodes of a series. Everything
/// else in this API is in TVDB's default order. PUT with a <see cref="ChooseEpisodeOrder"/> sets it, for what is searched or picked after
/// that, and answers in the same way.
/// </summary>
/// <param name="Choice">The type of one of the orders; null when Hopparr finds it out.</param>
/// <param name="Automatic">The type of the order that Hopparr finds. Null when the site could not be asked yet.</param>
/// <param name="Orders">The default one first. When there is no other one, there is nothing to choose.</param>
public sealed record EpisodeOrderSetting(string? Choice, string? Automatic, IReadOnlyList<EpisodeOrderView> Orders);

/// <param name="Type">"default", or TVDB's word such as "official", "dvd", "alternate", "regional" or "altdvd".</param>
/// <param name="Name">What the order is for this series, for example "Netflix Order". Null when TVDB does not say.</param>
/// <param name="Seasons">By number, without the specials.</param>
public sealed record EpisodeOrderView(string Type, string? Name, IReadOnlyList<OrderSeason> Seasons);

/// <param name="Episodes">How many it has.</param>
public sealed record OrderSeason(int Number, int Episodes);

/// <param name="Type">Null to have Hopparr find it out.</param>
public sealed record ChooseEpisodeOrder(string? Type);

/// <summary>
/// GET /api/admin/downloads/{hash}/episodes?tvdbId=1 returns the torrent's videos with what their names say. With a series, their numbers are
/// those that they have in TVDB's default order.
/// </summary>
/// <param name="Path">In the torrent.</param>
/// <param name="Season">Null when the name does not tell it, like <paramref name="Episode"/>.</param>
public sealed record DownloadedEpisode(string Path, long SizeBytes, int? Season, int? Episode);

/// <summary>
/// POST /api/admin/series/{tvdbId}/import?lang=hu assigns files of a torrent in qBittorrent to episodes of one season, otherwise like
/// <see cref="DownloadSeriesRelease"/>.
/// </summary>
public sealed record ImportEpisodes(string Hash, int Season, IReadOnlyList<EpisodeFileChoice> Files);

/// <param name="Path">In the torrent.</param>
public sealed record EpisodeFileChoice(string Path, int Episode);

/// <summary>GET /api/admin/library/series?q=...&amp;sort=...&amp;start=0 lists the series in Jellyfin, 50 at a time, like the movies.</summary>
public sealed record LibrarySeriesPage(IReadOnlyList<LibrarySeriesView> Series, int Total);

/// <param name="Seasons">How many have an episode in the library, without the specials.</param>
/// <param name="Episodes">How many Jellyfin has, specials included. One file with two episodes counts once.</param>
/// <param name="SizeBytes">Of all their files, with every version.</param>
public sealed record LibrarySeriesView(
    Guid ItemId, string Title, int? Year, string? ImdbId, int? TvdbId, int Seasons, int Episodes, long SizeBytes);

/// <summary>GET /api/admin/library/series/{itemId} returns the seasons of one series, specials included, with every episode's file.</summary>
public sealed record LibrarySeasonView(int Number, IReadOnlyList<LibraryEpisodeView> Episodes);

/// <param name="Title">Null when Jellyfin has only the file's name.</param>
/// <param name="File">Its VersionId identifies the file for the deletion.</param>
public sealed record LibraryEpisodeView(IReadOnlyList<int> Numbers, string? Title, LibraryVersion File);

/// <summary>
/// POST /api/admin/library/series/{itemId}/deletion-preview answers with a <see cref="DeletionPreview"/> for these files together. POST
/// /api/admin/library/series/{itemId}/deletion then deletes them, on the terms of the movies' deletion, and answers with a <see cref="DeletionResult"/>.
/// </summary>
/// <param name="VersionIds">Of the <see cref="LibraryEpisodeView"/>s.</param>
public sealed record EpisodeFiles(IReadOnlyList<Guid> VersionIds);

/// <param name="Files">As the preview showed them, like the torrents and other links. Otherwise it is LibraryChanged.</param>
/// <param name="Torrents">Hashes of torrents to delete with their files; empty to keep them.</param>
public sealed record DeleteEpisodeFiles(
    IReadOnlyList<Guid> VersionIds, IReadOnlyList<string> Files, IReadOnlyList<string> Torrents, IReadOnlyList<string> OtherLinks);
