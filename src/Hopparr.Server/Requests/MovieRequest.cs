using Hopparr.Server.Downloads;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;

namespace Hopparr.Server.Requests;

/// <summary>A request for a movie and how far it got. <see cref="RequestWorkflow"/> moves it from status to status.</summary>
public sealed record MovieRequest(
    Guid Id,
    Movie Movie,
    IReadOnlyList<Requester> Requesters,
    DateTimeOffset CreatedAt,
    RequestStatus Status,
    DateTimeOffset? NextStepAt) : Request(Id, Requesters, CreatedAt, Status, NextStepAt)
{
    /// <summary>Another version of a movie that is in the library or downloading already. Nobody can join it.</summary>
    public bool IsExtra { get; init; }

    /// <summary>The chosen release, on the site; null for a torrent that was in qBittorrent already.</summary>
    public string? TorrentId { get; init; }
    public string? TorrentName { get; init; }

    /// <summary>Set once qBittorrent has the torrent.</summary>
    public string? TorrentHash { get; init; }

    /// <summary>The file in the torrent that an admin chose; null when Hopparr finds the movie itself.</summary>
    public string? VideoFile { get; init; }

    /// <summary>The downloaded video, set together with its link. Older requests have the torrent's folder here.</summary>
    public string? ContentPath { get; init; }

    /// <summary>The movie's video in the library, a link; set before the download is complete when it can be watched by then.</summary>
    public string? VideoPath { get; init; }

    /// <summary>Jellyfin has the video, although it is still downloading.</summary>
    public bool IsWatchable { get; init; }

    /// <summary>The versions that go once this one is in the library.</summary>
    public ReplacedVersions? Replaces { get; init; }

    public bool IsRunning => Status is RequestStatus.Downloading or RequestStatus.Importing;

    public override IReadOnlyList<string> RunningTorrents => this is { Status: RequestStatus.Downloading, TorrentHash: { } hash } ? [hash] : [];

    public override MovieRequest Start(DateTimeOffset now) =>
        new(Id, Movie, Requesters, CreatedAt, RequestStatus.Searching, now) { Version = Version, IsExtra = IsExtra, Replaces = Replaces };

    /// <summary>For an extra, the movie itself was not denied.</summary>
    public override MovieRequest Deny(string? reason, DateTimeOffset now) =>
        (MovieRequest)base.Deny(reason, now) with { DeniedAt = IsExtra ? null : now };

    /// <summary>Starts over with this release.</summary>
    public MovieRequest Download(string torrentId, string torrentName, DateTimeOffset now) => Start(now) with
    {
        Status = RequestStatus.Downloading,
        TorrentId = torrentId,
        TorrentName = torrentName,
    };

    /// <summary>Starts over with a file of a torrent that qBittorrent has.</summary>
    public MovieRequest Import(TorrentStatus torrent, string videoFile, DateTimeOffset now) => Start(now) with
    {
        Status = torrent.State == TorrentState.Complete ? RequestStatus.Importing : RequestStatus.Downloading,
        TorrentName = torrent.Name,
        TorrentHash = torrent.Hash,
        VideoFile = videoFile,
    };

    /// <summary>Starts over with the download of a new request.</summary>
    public MovieRequest TakeOver(MovieRequest picked) =>
        picked with { Id = Id, Requesters = Requesters, CreatedAt = CreatedAt, Version = Version, IsExtra = IsExtra };

    /// <summary>Whether this request is, or was, about the same release or file as a new one.</summary>
    public bool HasDownloadOf(MovieRequest picked) => picked.TorrentId is not null
        ? TorrentId == picked.TorrentId
        : TorrentHash == picked.TorrentHash && (!IsRunning || VideoFile == picked.VideoFile);

    /// <summary>
    /// As it is after files were moved. That is saved at once, with a new version, so a step that goes on from here can be saved, and
    /// one that fails before is taken again with the new paths.
    /// </summary>
    /// <param name="moves">New paths in the library by the old ones.</param>
    public MovieRequest Move(IReadOnlyDictionary<string, string> moves)
    {
        var replaced = Replaces?.Videos ?? [];
        if (!moves.ContainsKey(VideoPath ?? "") && !replaced.Any(moves.ContainsKey)) return this;
        return this with
        {
            Version = Version + 1,
            VideoPath = VideoPath is null ? null : moves.GetValueOrDefault(VideoPath, VideoPath),
            Replaces = Replaces is null ? null : Replaces with { Videos = replaced.Select(v => moves.GetValueOrDefault(v, v)).ToList() },
        };
    }
}

/// <param name="Videos">Their paths in the library. They stay until the new version is there, and are not looked at again after that.</param>
/// <param name="Torrents">The hashes of those that are deleted with their data, each when it has seeded for long enough.</param>
public sealed record ReplacedVersions(IReadOnlyList<string> Videos, IReadOnlyList<string> Torrents)
{
    /// <summary>
    /// The <see cref="LibraryFolder.ContentOf"/> of each video when it was chosen: its path can be used again for one that has to stay.
    /// Null for older requests.
    /// </summary>
    public IReadOnlyList<string?>? Contents { get; init; }
}
