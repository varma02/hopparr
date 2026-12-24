using System.Text.Json;
using Hopparr.Server.Alerts;
using Hopparr.Server.Requests;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

public sealed class RequestStore(Database database, AlertText alertText)
{
    private const string Active = "status NOT IN ('Ready', 'Denied')";

    /// <summary>The one that others join. Another version of a movie, which only its admin waits for, is never that.</summary>
    private const string Main = $"{Active} AND is_extra = 0";

    /// <summary>
    /// Saves a new request. If the movie already has an active one, its requester joins that one instead. A request over
    /// its requester's limit waits for approval, until someone joins who could have made it.
    /// </summary>
    /// <param name="request">Has one requester.</param>
    /// <param name="limit">Of that requester; null means unlimited.</param>
    public MovieRequest CreateOrJoin(MovieRequest request, RequestLimit? limit) => database.InTransaction(connection =>
    {
        var requester = request.Requesters.Single();
        var existing = Read(connection, $"WHERE tmdb_id = $tmdb AND {Main}", ("$tmdb", request.Movie.TmdbId)).SingleOrDefault();
        if (existing is not null && existing.IsRequestedBy(requester.UserId)) return existing;

        var now = request.CreatedAt;
        var isWithinLimit = limit is null || CountRecent(connection, requester, now.AddDays(-limit.Days)) < limit.Count;
        if (existing is not null)
        {
            var starts = existing.Status == RequestStatus.WaitingForApproval && isWithinLimit;
            if (starts) Save(connection, existing.Start(now));
            AddRequester(connection, existing.Id, requester, countedAt: starts ? now : null);
            return Read(connection, "WHERE id = $id", ("$id", existing.Id)).Single();
        }

        if (!isWithinLimit)
        {
            request = request with { Status = RequestStatus.WaitingForApproval, NextStepAt = null };
            AlertStore.Add(connection, request.Id, [request.Status], alertText.WaitingForApproval(request));
        }
        Insert(connection, request);
        return request;
    });

    /// <summary>
    /// Saves a download that an admin picked: in the movie's request that waits for one, or else as a new request. That is
    /// an extra when the movie has a request that is downloading already.
    /// </summary>
    /// <param name="picked">A new request of the admin with the download.</param>
    /// <returns>The request that has the download now. When one has it already, that one is left as it is.</returns>
    public MovieRequest Assign(MovieRequest picked, bool isInLibrary) => database.InTransaction(connection =>
    {
        var active = Read(connection, $"WHERE tmdb_id = $tmdb AND {Active}", ("$tmdb", picked.Movie.TmdbId));
        var main = active.SingleOrDefault(r => !r.IsExtra);
        var taker = active.Find(r => r.HasDownloadOf(picked)) ?? (main is { IsRunning: false } ? main : null);
        if (taker is null)
        {
            picked = picked with { IsExtra = isInLibrary || main is not null };
            Insert(connection, picked);
            return picked;
        }
        if (!taker.IsRunning) Save(connection, taker.TakeOver(picked));
        return Read(connection, "WHERE id = $id", ("$id", taker.Id)).Single();
    });

    /// <summary>It is taken from its requester's limit, unless it is an extra.</summary>
    private static void Insert(SqliteConnection connection, MovieRequest request)
    {
        connection.Execute(
            """
            INSERT INTO requests VALUES ($id, $version, $tmdb, $movie, $created, $status, $next, $problems,
                $torrent, $torrentName, $hash, $content, $libraryScan, $fullScan, $failure, $importFailure, $detail,
                $video, $denial, $deniedAt, $extra, $videoFile, $watchable)
            """,
            [
                ("$tmdb", request.Movie.TmdbId), ("$movie", JsonSerializer.Serialize(request.Movie)),
                ("$created", request.CreatedAt), ("$extra", request.IsExtra), .. Progress(request),
            ]);
        AddRequester(connection, request.Id, request.Requesters.Single(), countedAt: request.IsExtra ? null : request.CreatedAt);
    }

    private static void AddRequester(SqliteConnection connection, Guid requestId, Requester requester, DateTimeOffset? countedAt) =>
        connection.Execute(
            "INSERT INTO requesters VALUES ($request, $user, $name, $counted)",
            ("$request", requestId), ("$user", requester.UserId), ("$name", requester.UserName), ("$counted", countedAt));

    private static int CountRecent(SqliteConnection connection, Requester requester, DateTimeOffset since) => connection.Query(
        """
        SELECT count(*) FROM requesters JOIN requests ON requests.id = request_id
        WHERE user_id = $user AND counted_at > $since AND status <> 'Denied'
        """,
        r => r.GetInt32(0),
        ("$user", requester.UserId), ("$since", since)).Single();

    public MovieRequest? Find(Guid id) => Read("WHERE id = $id", ("$id", id)).SingleOrDefault();

    public IReadOnlyList<MovieRequest> GetActive() => Read($"WHERE {Active}");

    /// <summary>The newest request for each movie, without the extras. An active one is always the newest.</summary>
    public IReadOnlyList<MovieRequest> GetLatest() =>
        Read("WHERE requests.rowid IN (SELECT max(rowid) FROM requests WHERE is_extra = 0 GROUP BY tmdb_id)");

    public IReadOnlyList<MovieRequest> GetAll() => Read("ORDER BY created_at DESC");

    /// <summary>All requests that are active or were denied after this time, and the newest of the others. Newest first.</summary>
    /// <param name="finished">How many of the others.</param>
    /// <returns>Also whether there are more of them.</returns>
    public (IReadOnlyList<MovieRequest> Requests, bool HasMore) GetNewest(DateTimeOffset deniedAfter, int finished)
    {
        const string Open = $"({Active} OR (denied_at IS NOT NULL AND denied_at > $deniedAfter))";
        var open = Read($"WHERE {Open}", ("$deniedAfter", deniedAfter));
        var others = Read($"WHERE NOT {Open} ORDER BY created_at DESC LIMIT $limit", ("$deniedAfter", deniedAfter), ("$limit", finished + 1));
        return (open.Concat(others.Take(finished)).OrderByDescending(r => r.CreatedAt).ToList(), others.Count > finished);
    }

    public IReadOnlyList<MovieRequest> GetByUser(Guid userId) =>
        Read("WHERE id IN (SELECT request_id FROM requesters WHERE user_id = $user) ORDER BY created_at DESC", ("$user", userId));

    /// <summary>The requests whose next step is due, longest waiting first.</summary>
    public IReadOnlyList<MovieRequest> GetDue(DateTimeOffset now) =>
        Read("WHERE next_step_at <= $now ORDER BY next_step_at", ("$now", now));

    /// <summary>Saves the progress of a request, together with the alert it causes.</summary>
    /// <returns>False when someone else changed the request since it was read; nothing is saved then.</returns>
    public bool TrySave(MovieRequest request, RequestAlert? alert = null) => database.InTransaction(connection =>
    {
        var saved = Save(connection, request);
        if (saved && alert is not null) AlertStore.Add(connection, request.Id, alert.HoldsWhile, alert.Text, alert.Episodes);
        return saved;
    });

    private static bool Save(SqliteConnection connection, MovieRequest request) => connection.Execute(
        """
        UPDATE requests SET version = version + 1, status = $status, next_step_at = $next, problems = $problems,
            torrent_id = $torrent, torrent_name = $torrentName, torrent_hash = $hash, content_path = $content,
            library_scan_at = $libraryScan, full_scan_at = $fullScan, failure = $failure,
            import_failure = $importFailure, failure_detail = $detail, video_path = $video,
            denial_reason = $denial, denied_at = $deniedAt, video_file = $videoFile, is_watchable = $watchable
        WHERE id = $id AND version = $version
        """,
        Progress(request)) == 1;

    /// <summary>The columns that change after a request was created, and its key.</summary>
    private static (string, object?)[] Progress(MovieRequest request) =>
    [
        ("$id", request.Id), ("$version", request.Version), ("$status", request.Status), ("$next", request.NextStepAt),
        ("$problems", request.Problems), ("$torrent", request.TorrentId), ("$torrentName", request.TorrentName),
        ("$hash", request.TorrentHash), ("$content", request.ContentPath), ("$libraryScan", request.LibraryScanAt),
        ("$fullScan", request.FullScanAt), ("$failure", request.Failure), ("$importFailure", request.ImportFailure),
        ("$detail", request.FailureDetail), ("$video", request.VideoPath), ("$denial", request.DenialReason),
        ("$deniedAt", request.DeniedAt), ("$videoFile", request.VideoFile), ("$watchable", request.IsWatchable),
    ];

    private List<MovieRequest> Read(string filter, params (string, object?)[] parameters)
    {
        using var connection = database.Open();
        return Read(connection, filter, parameters);
    }

    private static List<MovieRequest> Read(SqliteConnection connection, string filter, params (string, object?)[] parameters)
    {
        return connection.Query(
            $"""
            SELECT *, (
                SELECT json_group_array(json_object('UserId', user_id, 'UserName', user_name) ORDER BY rowid)
                FROM requesters WHERE request_id = requests.id
            ) AS requesters
            FROM requests {filter}
            """,
            ReadRow,
            parameters);

        static MovieRequest ReadRow(SqliteDataReader row)
        {
            return new MovieRequest(
                row.GetGuid(row.GetOrdinal("id")),
                JsonSerializer.Deserialize<Movies.Movie>(row.GetString(row.GetOrdinal("movie")))!,
                JsonSerializer.Deserialize<Requester[]>(row.GetString(row.GetOrdinal("requesters")))!,
                Time("created_at")!.Value,
                Enum.Parse<RequestStatus>(row.GetString(row.GetOrdinal("status"))),
                Time("next_step_at"))
            {
                Version = row.GetInt32(row.GetOrdinal("version")),
                Problems = row.GetInt32(row.GetOrdinal("problems")),
                TorrentId = Text("torrent_id"),
                TorrentName = Text("torrent_name"),
                TorrentHash = Text("torrent_hash"),
                ContentPath = Text("content_path"),
                LibraryScanAt = Time("library_scan_at"),
                FullScanAt = Time("full_scan_at"),
                Failure = Name<FailureReason>("failure"),
                ImportFailure = Name<ImportFailure>("import_failure"),
                FailureDetail = Text("failure_detail"),
                VideoPath = Text("video_path"),
                IsExtra = row.GetBoolean(row.GetOrdinal("is_extra")),
                VideoFile = Text("video_file"),
                IsWatchable = row.GetBoolean(row.GetOrdinal("is_watchable")),
                DenialReason = Text("denial_reason"),
                DeniedAt = Time("denied_at"),
            };

            string? Text(string column) => row[column] as string;
            T? Name<T>(string column) where T : struct, Enum => Text(column) is { } name ? Enum.Parse<T>(name) : null;
            DateTimeOffset? Time(string column) =>
                row[column] is long milliseconds ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) : null;
        }
    }
}
