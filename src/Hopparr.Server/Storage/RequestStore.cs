using System.Data;
using Hopparr.Server.Alerts;
using Hopparr.Server.Requests;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>Saves the requests of one kind, for movies or for seasons, together with who made and who joined them.</summary>
/// <param name="table">Has a column for each property that all requests have, and those of the kind.</param>
/// <param name="requesters">The table of who made and who joined them.</param>
/// <param name="newestFirst">Their order in lists, in SQL.</param>
public abstract class RequestStore<TRequest>(Database database, AlertText alertText, string table, string requesters, string newestFirst)
    where TRequest : Request
{
    protected Database Database { get; } = database;

    protected const string Active = "status NOT IN ('Ready', 'Denied')";

    /// <summary>The columns of the kind that never change after a request was created.</summary>
    protected abstract (string Column, object? Value)[] FixedColumns(TRequest request);

    /// <summary>The columns of the kind that change.</summary>
    protected abstract (string Column, object? Value)[] ChangingColumns(TRequest request);

    /// <returns>A request with the values of its constructor and of the kind's columns. The others are added to it.</returns>
    protected abstract TRequest ReadRow(SqliteDataReader row);

    /// <summary>The active request that someone who requests the same joins.</summary>
    protected abstract TRequest? FindActive(SqliteConnection connection, TRequest request);

    /// <summary>
    /// Saves a new request. If there is an active one for the same already, its requester joins that one instead. A request over
    /// its requester's limit waits for approval, until someone joins who could have made it.
    /// </summary>
    /// <param name="request">Has one requester.</param>
    /// <param name="limit">Of that requester; null means unlimited.</param>
    protected TRequest CreateOrJoin(SqliteConnection connection, TRequest request, RequestLimit? limit)
    {
        var requester = request.Requesters.Single();
        var existing = FindActive(connection, request);
        if (existing is not null && existing.IsRequestedBy(requester.UserId)) return existing;

        var now = request.CreatedAt;
        var isWithinLimit = limit is null || CountRecent(connection, requester.UserId, limit, now) < limit.Count;
        if (existing is not null)
        {
            var starts = existing.Status == RequestStatus.WaitingForApproval && isWithinLimit;
            if (starts) Save(connection, (TRequest)existing.Start(now));
            AddRequester(connection, existing.Id, requester, countedAt: starts ? now : null);
            return Get(connection, existing.Id);
        }

        if (!isWithinLimit)
        {
            request = request with { Status = RequestStatus.WaitingForApproval, NextStepAt = null };
            AlertStore.Add(connection, request.Id, [request.Status], alertText.WaitingForApproval(request));
        }
        Insert(connection, request);
        return request;
    }

    /// <param name="isCounted">Whether it is taken from its requester's limit.</param>
    protected void Insert(SqliteConnection connection, TRequest request, bool isCounted = true)
    {
        (string Column, object? Value)[] columns =
        [
            ("id", request.Id), ("version", request.Version), ("created_at", request.CreatedAt), .. FixedColumns(request), .. AllChanging(request),
        ];
        connection.Execute(
            $"INSERT INTO {table} ({string.Join(", ", columns.Select(c => c.Column))}) VALUES ({string.Join(", ", columns.Select(c => $"${c.Column}"))})",
            Parameters(columns));
        AddRequester(connection, request.Id, request.Requesters.Single(), countedAt: isCounted ? request.CreatedAt : null);
    }

    private void AddRequester(SqliteConnection connection, Guid requestId, Requester requester, DateTimeOffset? countedAt) => connection.Execute(
        $"INSERT INTO {requesters} VALUES ($request, $user, $name, $counted)",
        ("$request", requestId), ("$user", requester.UserId), ("$name", requester.UserName), ("$counted", countedAt));

    /// <summary>How many of a user's requests count towards this limit now.</summary>
    public int CountRecent(Guid userId, RequestLimit limit, DateTimeOffset now)
    {
        using var connection = Database.Open();
        return CountRecent(connection, userId, limit, now);
    }

    private int CountRecent(SqliteConnection connection, Guid userId, RequestLimit limit, DateTimeOffset now) => connection.Query(
        $"""
        SELECT count(*) FROM {requesters} JOIN {table} ON {table}.id = request_id
        WHERE user_id = $user AND counted_at > $since AND status <> 'Denied'
        """,
        r => r.GetInt32(0),
        ("$user", userId), ("$since", now.AddDays(-limit.Days))).Single();

    public TRequest? Find(Guid id) => Read("WHERE id = $id", ("$id", id)).SingleOrDefault();

    protected TRequest Get(SqliteConnection connection, Guid id) => Read(connection, "WHERE id = $id", ("$id", id)).Single();

    public IReadOnlyList<TRequest> GetActive() => Read($"WHERE {Active}");

    public IReadOnlyList<TRequest> GetByUser(Guid userId) =>
        Read($"WHERE id IN (SELECT request_id FROM {requesters} WHERE user_id = $user) ORDER BY {newestFirst}", ("$user", userId));

    /// <summary>All requests that are active or were denied after this time, and the newest of the others. Newest first.</summary>
    /// <param name="finished">How many of the others.</param>
    /// <returns>Also whether there are more of them.</returns>
    public (IReadOnlyList<TRequest> Requests, bool HasMore) GetNewest(DateTimeOffset deniedAfter, int finished)
    {
        const string Open = $"({Active} OR (denied_at IS NOT NULL AND denied_at > $deniedAfter))";
        using var connection = Database.Open();
        var shown = Read(
            connection,
            $"WHERE {Open} OR id IN (SELECT id FROM {table} WHERE NOT {Open} ORDER BY {newestFirst} LIMIT $finished) ORDER BY {newestFirst}",
            ("$deniedAfter", deniedAfter), ("$finished", finished));
        var others = connection.Query($"SELECT count(*) FROM {table} WHERE NOT {Open}", r => r.GetInt32(0), ("$deniedAfter", deniedAfter)).Single();
        return (shown, others > finished);
    }

    /// <summary>Saves the progress of a request, together with the alert it causes.</summary>
    /// <returns>False when someone else changed the request since it was read; nothing is saved then.</returns>
    public bool TrySave(TRequest request, RequestAlert? alert = null) => Database.InTransaction(connection =>
    {
        var saved = Save(connection, request);
        if (saved && alert is not null) AlertStore.Add(connection, request.Id, alert.HoldsWhile, alert.Text, alert.Episodes);
        return saved;
    });

    /// <summary>For files of the library that were moved. A step that is being taken for one of the requests is dropped and taken again.</summary>
    /// <param name="moves">New paths by the old ones.</param>
    public void MovePaths(IReadOnlyDictionary<string, string> moves) => Database.InTransaction(connection =>
    {
        var changed = Read(connection, "").Select(r => (Old: r, New: WithPaths(r, moves))).Where(r => !ReferenceEquals(r.Old, r.New));
        foreach (var (old, request) in changed) Save(connection, request with { Version = old.Version });
        return true;
    });

    /// <returns>The same object when none of its paths has changed.</returns>
    protected abstract TRequest WithPaths(TRequest request, IReadOnlyDictionary<string, string> moves);

    protected bool Save(SqliteConnection connection, TRequest request)
    {
        var columns = AllChanging(request);
        return connection.Execute(
            $"UPDATE {table} SET version = version + 1, {string.Join(", ", columns.Select(c => $"{c.Column} = ${c.Column}"))} WHERE id = $id AND version = $version",
            [("$id", request.Id), ("$version", request.Version), .. Parameters(columns)]) == 1;
    }

    private (string Column, object? Value)[] AllChanging(TRequest request) =>
    [
        ("status", request.Status), ("next_step_at", request.NextStepAt), ("problems", request.Problems),
        ("library_scan_at", request.LibraryScanAt), ("full_scan_at", request.FullScanAt),
        ("failure", request.Failure), ("import_failure", request.ImportFailure), ("failure_detail", request.FailureDetail),
        ("denial_reason", request.DenialReason), ("denied_at", request.DeniedAt), .. ChangingColumns(request),
    ];

    private static (string, object?)[] Parameters(IEnumerable<(string Column, object? Value)> columns) =>
        columns.Select(c => ($"${c.Column}", c.Value)).ToArray();

    protected List<TRequest> Read(string filter, params (string, object?)[] parameters)
    {
        using var connection = Database.Open();
        return Read(connection, filter, parameters);
    }

    protected List<TRequest> Read(SqliteConnection connection, string filter, params (string, object?)[] parameters) => connection.Query(
        $"""
        SELECT *, (
            SELECT json_group_array(json_object('UserId', user_id, 'UserName', user_name) ORDER BY rowid)
            FROM {requesters} WHERE request_id = {table}.id
        ) AS requesters
        FROM {table} {filter}
        """,
        row => ReadRow(row) with
        {
            Version = row.GetInt32("version"),
            Problems = row.GetInt32("problems"),
            LibraryScanAt = row.Time("library_scan_at"),
            FullScanAt = row.Time("full_scan_at"),
            Failure = row.Name<FailureReason>("failure"),
            ImportFailure = row.Name<ImportFailure>("import_failure"),
            FailureDetail = row.Text("failure_detail"),
            DenialReason = row.Text("denial_reason"),
            DeniedAt = row.Time("denied_at"),
        },
        parameters);
}
