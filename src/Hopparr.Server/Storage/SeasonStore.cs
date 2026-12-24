using System.Text.Json;
using Hopparr.Server.Alerts;
using Hopparr.Server.Shows;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>The requests for seasons, like <see cref="RequestStore"/> for movies.</summary>
public sealed class SeasonStore(Database database, AlertText alertText)
{
    private const string Active = "status NOT IN ('Ready', 'Denied')";

    /// <summary>What can be calculated is not saved.</summary>
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    /// <summary>
    /// Saves new requests of one user, or none of them. Where a season already has an active one, the user joins that instead. Those
    /// over the user's limit wait for approval, until someone joins who could have made them.
    /// </summary>
    /// <param name="wanted">Of one series, for different seasons. Each has the same single requester.</param>
    /// <param name="limit">Of that requester; null means unlimited.</param>
    /// <returns>For each of them the request that the user has now.</returns>
    public IReadOnlyList<SeasonRequest> CreateOrJoin(IReadOnlyList<SeasonRequest> wanted, RequestLimit? limit) => database.InTransaction(connection =>
        wanted.Select(request => CreateOrJoin(connection, request, limit)).ToList());

    private SeasonRequest CreateOrJoin(SqliteConnection connection, SeasonRequest request, RequestLimit? limit)
    {
        var requester = request.Requesters.Single();
        var existing = FindActive(connection, request);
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
            AlertStore.Add(connection, request.Id, request.Status, alertText.WaitingForApproval(request));
        }
        Insert(connection, request);
        return request;
    }

    /// <summary>Gives a download that an admin chose to the season's active request, or else saves a new one with it.</summary>
    /// <param name="request">A new request of the admin.</param>
    /// <returns>The request that has the download now.</returns>
    public SeasonRequest Assign(SeasonRequest request, SeasonTorrent download) => database.InTransaction(connection =>
    {
        var now = request.CreatedAt;
        if (FindActive(connection, request) is not { } existing)
        {
            request = request.Choose(download, now);
            Insert(connection, request);
            return request;
        }
        Save(connection, existing.Choose(download, now));
        return Read(connection, "WHERE id = $id", ("$id", existing.Id)).Single();
    });

    private static SeasonRequest? FindActive(SqliteConnection connection, SeasonRequest request) => Read(
        connection, $"WHERE tvdb_id = $tvdb AND season = $season AND {Active}",
        ("$tvdb", request.Series.TvdbId), ("$season", request.Season)).SingleOrDefault();

    /// <summary>It is taken from its requester's limit.</summary>
    private static void Insert(SqliteConnection connection, SeasonRequest request)
    {
        connection.Execute(
            """
            INSERT INTO season_requests VALUES ($id, $version, $tvdb, $season, $series, $created, $status, $next, $nextSearch, $searched,
                $problems, $downloads, $rejected, $alerted, $libraryScan, $fullScan, $failure, $importFailure, $detail, $denial, $deniedAt)
            """,
            [
                ("$tvdb", request.Series.TvdbId), ("$season", request.Season), ("$series", JsonSerializer.Serialize(request.Series)),
                ("$created", request.CreatedAt), .. Progress(request),
            ]);
        AddRequester(connection, request.Id, request.Requesters.Single(), countedAt: request.CreatedAt);
    }

    private static void AddRequester(SqliteConnection connection, Guid requestId, Requester requester, DateTimeOffset? countedAt) =>
        connection.Execute(
            "INSERT INTO season_requesters VALUES ($request, $user, $name, $counted)",
            ("$request", requestId), ("$user", requester.UserId), ("$name", requester.UserName), ("$counted", countedAt));

    private static int CountRecent(SqliteConnection connection, Requester requester, DateTimeOffset since) => connection.Query(
        """
        SELECT count(*) FROM season_requesters JOIN season_requests ON season_requests.id = request_id
        WHERE user_id = $user AND counted_at > $since AND status <> 'Denied'
        """,
        r => r.GetInt32(0),
        ("$user", requester.UserId), ("$since", since)).Single();

    public SeasonRequest? Find(Guid id) => Read("WHERE id = $id", ("$id", id)).SingleOrDefault();

    /// <summary>All requests of a series, oldest first.</summary>
    public IReadOnlyList<SeasonRequest> GetBySeries(int tvdbId) => Read("WHERE tvdb_id = $tvdb ORDER BY rowid", ("$tvdb", tvdbId));

    public IReadOnlyList<SeasonRequest> GetActive() => Read($"WHERE {Active}");

    public IReadOnlyList<SeasonRequest> GetByUser(Guid userId) => Read(
        "WHERE id IN (SELECT request_id FROM season_requesters WHERE user_id = $user) ORDER BY created_at DESC, season DESC", ("$user", userId));

    /// <summary>See <see cref="RequestStore.GetNewest"/>.</summary>
    public (IReadOnlyList<SeasonRequest> Requests, bool HasMore) GetNewest(DateTimeOffset deniedAfter, int finished)
    {
        const string Open = $"({Active} OR (denied_at IS NOT NULL AND denied_at > $deniedAfter))";
        var open = Read($"WHERE {Open}", ("$deniedAfter", deniedAfter));
        var others = Read(
            $"WHERE NOT {Open} ORDER BY created_at DESC, season DESC LIMIT $limit", ("$deniedAfter", deniedAfter), ("$limit", finished + 1));
        return (
            open.Concat(others.Take(finished)).OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Season).ToList(),
            others.Count > finished);
    }

    /// <summary>The requests whose next step is due, longest waiting first.</summary>
    /// <param name="searches">Or whose next search is due.</param>
    public IReadOnlyList<SeasonRequest> GetDue(DateTimeOffset now, bool searches)
    {
        var column = searches ? "next_search_at" : "next_step_at";
        return Read($"WHERE {column} <= $now ORDER BY {column}, season", ("$now", now));
    }

    /// <summary>Saves the progress of a request, together with the alert it causes.</summary>
    /// <returns>False when someone else changed the request since it was read; nothing is saved then.</returns>
    public bool TrySave(SeasonRequest request, SeasonAlert? alert = null) => database.InTransaction(connection =>
    {
        var saved = Save(connection, request);
        if (saved && alert is not null) AlertStore.Add(connection, alert.Source, alert.Status, alert.Text);
        return saved;
    });

    private static bool Save(SqliteConnection connection, SeasonRequest request) => connection.Execute(
        """
        UPDATE season_requests SET version = version + 1, status = $status, next_step_at = $next, next_search_at = $nextSearch,
            searched_at = $searched, problems = $problems, downloads = $downloads, rejected_torrents = $rejected,
            alerted_episodes = $alerted, library_scan_at = $libraryScan, full_scan_at = $fullScan, failure = $failure,
            import_failure = $importFailure, failure_detail = $detail, denial_reason = $denial, denied_at = $deniedAt
        WHERE id = $id AND version = $version
        """,
        Progress(request)) == 1;

    /// <summary>The columns that change after a request was created, and its key.</summary>
    private static (string, object?)[] Progress(SeasonRequest request) =>
    [
        ("$id", request.Id), ("$version", request.Version), ("$status", request.Status), ("$next", request.NextStepAt),
        ("$nextSearch", request.NextSearchAt), ("$searched", request.SearchedAt), ("$problems", request.Problems),
        ("$downloads", JsonSerializer.Serialize(request.Downloads, Json)), ("$rejected", JsonSerializer.Serialize(request.RejectedTorrents)),
        ("$alerted", JsonSerializer.Serialize(request.AlertedEpisodes)), ("$libraryScan", request.LibraryScanAt),
        ("$fullScan", request.FullScanAt), ("$failure", request.Failure), ("$importFailure", request.ImportFailure),
        ("$detail", request.FailureDetail), ("$denial", request.DenialReason), ("$deniedAt", request.DeniedAt),
    ];

    private List<SeasonRequest> Read(string filter, params (string, object?)[] parameters)
    {
        using var connection = database.Open();
        return Read(connection, filter, parameters);
    }

    private static List<SeasonRequest> Read(SqliteConnection connection, string filter, params (string, object?)[] parameters)
    {
        return connection.Query(
            $"""
            SELECT *, (
                SELECT json_group_array(json_object('UserId', user_id, 'UserName', user_name) ORDER BY rowid)
                FROM season_requesters WHERE request_id = season_requests.id
            ) AS requesters
            FROM season_requests {filter}
            """,
            ReadRow,
            parameters);

        static SeasonRequest ReadRow(SqliteDataReader row)
        {
            return new SeasonRequest(
                row.GetGuid(row.GetOrdinal("id")),
                Parsed<Series>("series"),
                row.GetInt32(row.GetOrdinal("season")),
                Parsed<Requester[]>("requesters"),
                Time("created_at")!.Value,
                Enum.Parse<RequestStatus>(row.GetString(row.GetOrdinal("status"))))
            {
                Version = row.GetInt32(row.GetOrdinal("version")),
                NextStepAt = Time("next_step_at"),
                NextSearchAt = Time("next_search_at"),
                SearchedAt = Time("searched_at"),
                Problems = row.GetInt32(row.GetOrdinal("problems")),
                Downloads = Parsed<SeasonTorrent[]>("downloads"),
                RejectedTorrents = Parsed<string[]>("rejected_torrents"),
                AlertedEpisodes = Parsed<int[]>("alerted_episodes"),
                LibraryScanAt = Time("library_scan_at"),
                FullScanAt = Time("full_scan_at"),
                Failure = Name<FailureReason>("failure"),
                ImportFailure = Name<ImportFailure>("import_failure"),
                FailureDetail = Text("failure_detail"),
                DenialReason = Text("denial_reason"),
                DeniedAt = Time("denied_at"),
            };

            T Parsed<T>(string column) => JsonSerializer.Deserialize<T>(row.GetString(row.GetOrdinal(column)))!;
            string? Text(string column) => row[column] as string;
            T? Name<T>(string column) where T : struct, Enum => Text(column) is { } name ? Enum.Parse<T>(name) : null;
            DateTimeOffset? Time(string column) =>
                row[column] is long milliseconds ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) : null;
        }
    }
}

/// <param name="Source">See <see cref="AlertStore.Add"/>, like <paramref name="Status"/>.</param>
public sealed record SeasonAlert(object Source, RequestStatus Status, string Text);
