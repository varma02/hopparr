using System.Data;
using System.Text.Json;
using Hopparr.Server.Alerts;
using Hopparr.Server.Shows;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>The requests for seasons.</summary>
public sealed class SeasonStore(Database database, AlertText alertText)
    : RequestStore<SeasonRequest>(database, alertText, "season_requests", "season_requesters", "created_at DESC, season DESC")
{
    /// <summary>What can be calculated is not saved.</summary>
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    /// <summary>Does it for several requests of one user, or for none of them.</summary>
    /// <param name="wanted">Of one series, for different seasons. Each has the same single requester.</param>
    /// <returns>For each of them the request that the user has now.</returns>
    /// <inheritdoc cref="RequestStore{TRequest}.CreateOrJoin"/>
    public IReadOnlyList<SeasonRequest> CreateOrJoin(IReadOnlyList<SeasonRequest> wanted, RequestLimit? limit) =>
        Database.InTransaction(connection => wanted.Select(request =>
        {
            // From now on someone waits for the whole season.
            if (FindActive(connection, request) is { IsOneTime: true } fix) Save(connection, fix with { IsOneTime = false, NextStepAt = request.CreatedAt });
            return CreateOrJoin(connection, request, limit);
        }).ToList());

    /// <summary>For a request that was made only because there is something to download for it.</summary>
    /// <returns>False when the season has got an active request in the meantime. Nothing is saved then.</returns>
    public bool TryAdd(SeasonRequest request) => Database.InTransaction(connection =>
    {
        if (FindActive(connection, request) is not null) return false;
        Insert(connection, request, isCounted: false);
        return true;
    });

    /// <summary>Gives a download that an admin chose to the season's active request, or else saves a new one with it.</summary>
    /// <param name="request">A new request of the admin.</param>
    /// <returns>The request that has the download now.</returns>
    public SeasonRequest Assign(SeasonRequest request, SeasonTorrent download) => Database.InTransaction(connection =>
    {
        var now = request.CreatedAt;
        if (FindActive(connection, request) is not { } existing)
        {
            request = request.Choose(download, now);
            Insert(connection, request);
            return request;
        }
        Save(connection, existing.Choose(download, now));
        return Get(connection, existing.Id);
    });

    /// <summary>All requests of a series, oldest first.</summary>
    public IReadOnlyList<SeasonRequest> GetBySeries(int tvdbId) => Read("WHERE tvdb_id = $tvdb ORDER BY rowid", ("$tvdb", tvdbId));

    /// <summary>The requests whose next step is due, longest waiting first.</summary>
    /// <param name="searches">Or whose next search is due.</param>
    public IReadOnlyList<SeasonRequest> GetDue(DateTimeOffset now, bool searches)
    {
        var column = searches ? "next_search_at" : "next_step_at";
        return Read($"WHERE {column} <= $now ORDER BY {column}, season", ("$now", now));
    }

    protected override SeasonRequest? FindActive(SqliteConnection connection, SeasonRequest request) => Read(
        connection, $"WHERE tvdb_id = $tvdb AND season = $season AND {Active}",
        ("$tvdb", request.Series.TvdbId), ("$season", request.Season)).SingleOrDefault();

    protected override SeasonRequest WithPaths(SeasonRequest request, IReadOnlyDictionary<string, string> moves) => request.MoveLinks(moves);

    protected override (string, object?)[] FixedColumns(SeasonRequest request) =>
        [("tvdb_id", request.Series.TvdbId), ("season", request.Season), ("series", JsonSerializer.Serialize(request.Series))];

    protected override (string, object?)[] ChangingColumns(SeasonRequest request) =>
    [
        ("next_search_at", request.NextSearchAt), ("searched_at", request.SearchedAt),
        ("downloads", JsonSerializer.Serialize(request.Downloads, Json)), ("rejected_torrents", JsonSerializer.Serialize(request.RejectedTorrents)),
        ("alerted_episodes", JsonSerializer.Serialize(request.AlertedEpisodes)), ("is_one_time", request.IsOneTime),
    ];

    protected override SeasonRequest ReadRow(SqliteDataReader row) => new(
        row.GetGuid("id"), row.Json<Series>("series"), row.GetInt32("season"), row.Json<Requester[]>("requesters"),
        row.Time("created_at")!.Value, row.Name<RequestStatus>("status")!.Value, row.Time("next_step_at"))
    {
        NextSearchAt = row.Time("next_search_at"),
        SearchedAt = row.Time("searched_at"),
        Downloads = row.Json<SeasonTorrent[]>("downloads"),
        RejectedTorrents = row.Json<string[]>("rejected_torrents"),
        AlertedEpisodes = row.Json<int[]>("alerted_episodes"),
        IsOneTime = row.GetBoolean("is_one_time"),
    };
}
