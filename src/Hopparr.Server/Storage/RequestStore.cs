using System.Text.Json;
using Hopparr.Server.Requests;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

public sealed class RequestStore(Database database)
{
    private const string Active = "status NOT IN ('Ready', 'Denied')";

    /// <summary>
    /// Saves a new request, unless the movie already has an active one, which is returned instead. A request over the
    /// limit is saved as waiting for approval.
    /// </summary>
    /// <param name="limit">Null means unlimited.</param>
    public MovieRequest Create(MovieRequest request, RequestLimit? limit) => database.InTransaction(connection =>
    {
        var existing = Read(connection, $"WHERE tmdb_id = $tmdb AND {Active}", ("$tmdb", request.Movie.TmdbId));
        if (existing.Count > 0) return existing[0];

        if (limit is not null)
        {
            var recent = connection.Query(
                "SELECT count(*) FROM requests WHERE user_id = $user AND created_at > $since AND status <> 'Denied'",
                r => r.GetInt32(0),
                ("$user", request.UserId), ("$since", request.CreatedAt.AddDays(-limit.Days))).Single();
            if (recent >= limit.Movies)
                request = request with { Status = RequestStatus.WaitingForApproval, NextStepAt = null };
        }

        connection.Execute(
            """
            INSERT INTO requests VALUES ($id, $version, $tmdb, $movie, $user, $userName, $created, $status, $next, $problems,
                $torrent, $torrentName, $hash, $content, $reported, $reports, $failure, $importFailure, $detail)
            """,
            [
                ("$tmdb", request.Movie.TmdbId), ("$movie", JsonSerializer.Serialize(request.Movie)),
                ("$user", request.UserId), ("$userName", request.UserName), ("$created", request.CreatedAt),
                .. Progress(request),
            ]);
        return request;
    });

    public MovieRequest? Find(Guid id) => Read("WHERE id = $id", ("$id", id)).SingleOrDefault();

    public MovieRequest? FindActive(int tmdbId) => Read($"WHERE tmdb_id = $tmdb AND {Active}", ("$tmdb", tmdbId)).SingleOrDefault();

    public IReadOnlyList<MovieRequest> GetActive() => Read($"WHERE {Active}");

    public IReadOnlyList<MovieRequest> GetAll() => Read("ORDER BY created_at DESC");

    public IReadOnlyList<MovieRequest> GetByUser(Guid userId) =>
        Read("WHERE user_id = $user ORDER BY created_at DESC", ("$user", userId));

    /// <summary>The requests whose next step is due, longest waiting first.</summary>
    public IReadOnlyList<MovieRequest> GetDue(DateTimeOffset now) =>
        Read("WHERE next_step_at <= $now ORDER BY next_step_at", ("$now", now));

    /// <summary>Saves the progress of a request, together with the alert it causes.</summary>
    /// <returns>False when someone else changed the request since it was read; nothing is saved then.</returns>
    public bool TrySave(MovieRequest request, string? alert = null) => database.InTransaction(connection =>
    {
        var saved = connection.Execute(
            """
            UPDATE requests SET version = version + 1, status = $status, next_step_at = $next, problems = $problems,
                torrent_id = $torrent, torrent_name = $torrentName, torrent_hash = $hash, content_path = $content,
                reported_at = $reported, reports = $reports, failure = $failure, import_failure = $importFailure,
                failure_detail = $detail
            WHERE id = $id AND version = $version
            """,
            Progress(request)) == 1;
        if (saved && alert is not null) AlertStore.Add(connection, alert);
        return saved;
    });

    /// <summary>The columns that change after a request was created, and its key.</summary>
    private static (string, object?)[] Progress(MovieRequest request) =>
    [
        ("$id", request.Id), ("$version", request.Version), ("$status", request.Status), ("$next", request.NextStepAt),
        ("$problems", request.Problems), ("$torrent", request.TorrentId), ("$torrentName", request.TorrentName),
        ("$hash", request.TorrentHash), ("$content", request.ContentPath), ("$reported", request.ReportedAt),
        ("$reports", request.Reports), ("$failure", request.Failure), ("$importFailure", request.ImportFailure),
        ("$detail", request.FailureDetail),
    ];

    private List<MovieRequest> Read(string filter, params (string, object?)[] parameters)
    {
        using var connection = database.Open();
        return Read(connection, filter, parameters);
    }

    private static List<MovieRequest> Read(SqliteConnection connection, string filter, params (string, object?)[] parameters)
    {
        return connection.Query($"SELECT * FROM requests {filter}", ReadRow, parameters);

        static MovieRequest ReadRow(SqliteDataReader row)
        {
            return new MovieRequest(
                row.GetGuid(row.GetOrdinal("id")),
                JsonSerializer.Deserialize<Movies.Movie>(row.GetString(row.GetOrdinal("movie")))!,
                row.GetGuid(row.GetOrdinal("user_id")),
                row.GetString(row.GetOrdinal("user_name")),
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
                ReportedAt = Time("reported_at"),
                Reports = row.GetInt32(row.GetOrdinal("reports")),
                Failure = Name<FailureReason>("failure"),
                ImportFailure = Name<ImportFailure>("import_failure"),
                FailureDetail = Text("failure_detail"),
            };

            string? Text(string column) => row[column] as string;
            T? Name<T>(string column) where T : struct, Enum => Text(column) is { } name ? Enum.Parse<T>(name) : null;
            DateTimeOffset? Time(string column) =>
                row[column] is long milliseconds ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) : null;
        }
    }
}
