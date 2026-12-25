using System.Data;
using System.Text.Json;
using Hopparr.Server.Alerts;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>The requests for movies.</summary>
public sealed class MovieStore(Database database, AlertText alertText)
    : RequestStore<MovieRequest>(database, alertText, "requests", "requesters", "created_at DESC")
{
    /// <inheritdoc cref="RequestStore{TRequest}.CreateOrJoin"/>
    public MovieRequest CreateOrJoin(MovieRequest request, RequestLimit? limit) =>
        Database.InTransaction(connection => CreateOrJoin(connection, request, limit));

    /// <summary>
    /// Saves a download that an admin picked: in the movie's request that waits for one, or else as a new request. That is
    /// an extra when the movie has a request that is downloading already.
    /// </summary>
    /// <param name="picked">A new request of the admin with the download.</param>
    /// <returns>The request that has the download now. When one has it already, that one is left as it is.</returns>
    public MovieRequest Assign(MovieRequest picked, bool isInLibrary) => Database.InTransaction(connection =>
    {
        var active = Read(connection, $"WHERE tmdb_id = $tmdb AND {Active}", ("$tmdb", picked.Movie.TmdbId));
        var main = active.SingleOrDefault(r => !r.IsExtra);
        var taker = active.Find(r => r.HasDownloadOf(picked)) ?? (main is { IsRunning: false } ? main : null);
        if (taker is null)
        {
            picked = picked with { IsExtra = isInLibrary || main is not null };
            Insert(connection, picked, isCounted: !picked.IsExtra);
            return picked;
        }
        if (!taker.IsRunning) Save(connection, taker.TakeOver(picked));
        else if (picked.Replaces is not null) Save(connection, taker with { Replaces = picked.Replaces });
        return Get(connection, taker.Id);
    });

    /// <summary>The newest request for each movie, without the extras. An active one is always the newest.</summary>
    public IReadOnlyList<MovieRequest> GetLatest() =>
        Read("WHERE requests.rowid IN (SELECT max(rowid) FROM requests WHERE is_extra = 0 GROUP BY tmdb_id)");

    public IReadOnlyList<MovieRequest> GetAll() => Read("ORDER BY created_at DESC");

    /// <summary>The requests whose next step is due, longest waiting first.</summary>
    public IReadOnlyList<MovieRequest> GetDue(DateTimeOffset now) =>
        Read("WHERE next_step_at <= $now ORDER BY next_step_at", ("$now", now));

    /// <summary>Another version of a movie, which only its admin waits for, is never joined.</summary>
    protected override MovieRequest? FindActive(SqliteConnection connection, MovieRequest request) =>
        Read(connection, $"WHERE tmdb_id = $tmdb AND {Active} AND is_extra = 0", ("$tmdb", request.Movie.TmdbId)).SingleOrDefault();

    protected override MovieRequest WithPaths(MovieRequest request, IReadOnlyDictionary<string, string> moves) =>
        request.Move(moves);

    protected override (string, object?)[] FixedColumns(MovieRequest request) =>
        [("tmdb_id", request.Movie.TmdbId), ("movie", JsonSerializer.Serialize(request.Movie)), ("is_extra", request.IsExtra)];

    protected override (string, object?)[] ChangingColumns(MovieRequest request) =>
    [
        ("torrent_id", request.TorrentId), ("torrent_name", request.TorrentName), ("torrent_hash", request.TorrentHash),
        ("content_path", request.ContentPath), ("video_path", request.VideoPath), ("video_file", request.VideoFile),
        ("is_watchable", request.IsWatchable), ("replaces", request.Replaces is null ? null : JsonSerializer.Serialize(request.Replaces)),
    ];

    protected override MovieRequest ReadRow(SqliteDataReader row) => new(
        row.GetGuid("id"), row.Json<Movie>("movie"), row.Json<Requester[]>("requesters"),
        row.Time("created_at")!.Value, row.Name<RequestStatus>("status")!.Value, row.Time("next_step_at"))
    {
        IsExtra = row.GetBoolean("is_extra"),
        TorrentId = row.Text("torrent_id"),
        TorrentName = row.Text("torrent_name"),
        TorrentHash = row.Text("torrent_hash"),
        ContentPath = row.Text("content_path"),
        VideoPath = row.Text("video_path"),
        VideoFile = row.Text("video_file"),
        IsWatchable = row.GetBoolean("is_watchable"),
        Replaces = row.Text("replaces") is null ? null : row.Json<ReplacedVersions>("replaces"),
    };
}
